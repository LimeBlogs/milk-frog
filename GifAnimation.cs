using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace MilkFrog
{
    /// <summary>
    /// Lightweight streaming GIF player for GDI+.
    /// Does NOT pre-decode all frames into RAM (keeps memory tiny even for 400+ frame GIFs),
    /// and automatically trims excess transparent whitespace via a union opaque bounding box.
    /// </summary>
    internal sealed class GifAnimation : IDisposable
    {
        private Stream _stream;
        private Image _gif;
        private FrameDimension _dimension;
        private int _frameCount;
        private int[] _frameDelaysMs;
        private Rectangle _cropRect;

        private int _currentFrame;
        private int _selectedFrame = -1;
        private float _frameElapsedMs;

        public bool IsLoaded { get { return _gif != null && _frameCount > 0; } }
        public bool IsFinished { get; private set; }
        public Rectangle CropRect { get { return _cropRect; } }

        public GifAnimation(Stream gifStream)
        {
            if (gifStream == null)
            {
                return;
            }

            _stream = gifStream;
            _gif = Image.FromStream(_stream);
            _dimension = new FrameDimension(_gif.FrameDimensionsList[0]);
            _frameCount = _gif.GetFrameCount(_dimension);
            _frameDelaysMs = ReadFrameDelays(_gif, _frameCount);
            _cropRect = ComputeOpaqueBounds(_gif, _dimension, _frameCount);

            _gif.SelectActiveFrame(_dimension, 0);
            _selectedFrame = 0;
        }

        public void Reset()
        {
            _currentFrame = 0;
            _frameElapsedMs = 0f;
            IsFinished = false;
        }

        /// <summary>
        /// Advances animation by deltaMs. Returns true if the displayed frame changed.
        /// </summary>
        public bool Advance(float deltaMs)
        {
            if (!IsLoaded || IsFinished)
            {
                return false;
            }

            _frameElapsedMs += deltaMs;
            int prevFrame = _currentFrame;

            while (_frameElapsedMs >= _frameDelaysMs[_currentFrame])
            {
                _frameElapsedMs -= _frameDelaysMs[_currentFrame];
                _currentFrame++;

                if (_currentFrame >= _frameCount)
                {
                    _currentFrame = _frameCount - 1;
                    IsFinished = true;
                    break;
                }
            }

            return _currentFrame != prevFrame;
        }

        public void DrawCurrentFrame(Graphics g, RectangleF destRect)
        {
            if (!IsLoaded)
            {
                return;
            }

            if (_selectedFrame != _currentFrame)
            {
                _gif.SelectActiveFrame(_dimension, _currentFrame);
                _selectedFrame = _currentFrame;
            }

            g.DrawImage(_gif, destRect, _cropRect, GraphicsUnit.Pixel);
        }

        private static int[] ReadFrameDelays(Image gif, int frameCount)
        {
            int[] delays = new int[frameCount];
            const int PropertyTagFrameDelay = 0x5100;

            try
            {
                PropertyItem prop = gif.GetPropertyItem(PropertyTagFrameDelay);
                byte[] bytes = prop.Value;
                for (int i = 0; i < frameCount; i++)
                {
                    int raw = BitConverter.ToInt32(bytes, i * 4) * 10;
                    delays[i] = raw >= 20 ? raw : 40;
                }
            }
            catch
            {
                for (int i = 0; i < frameCount; i++)
                {
                    delays[i] = 40;
                }
            }

            return delays;
        }

        private static Rectangle ComputeOpaqueBounds(Image gif, FrameDimension dim, int frameCount)
        {
            int w = gif.Width;
            int h = gif.Height;
            int minX = w, minY = h, maxX = -1, maxY = -1;

            // Sample up to ~24 evenly distributed frames + first & last to keep startup fast (<40ms)
            int step = Math.Max(1, frameCount / 24);
            using (var scratch = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(scratch))
            {
                g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                byte[] buffer = null;

                for (int i = 0; i < frameCount; i += step)
                {
                    AccumulateFrameBounds(gif, dim, i, scratch, g, ref buffer, ref minX, ref minY, ref maxX, ref maxY);
                }
                if ((frameCount - 1) % step != 0)
                {
                    AccumulateFrameBounds(gif, dim, frameCount - 1, scratch, g, ref buffer, ref minX, ref minY, ref maxX, ref maxY);
                }
            }

            if (maxX < minX || maxY < minY)
            {
                return new Rectangle(0, 0, w, h);
            }

            // Add tiny 4px safety padding so antialiasing/motion edges never clip
            const int pad = 4;
            minX = Math.Max(0, minX - pad);
            minY = Math.Max(0, minY - pad);
            maxX = Math.Min(w - 1, maxX + pad);
            maxY = Math.Min(h - 1, maxY + pad);

            return Rectangle.FromLTRB(minX, minY, maxX + 1, maxY + 1);
        }

        private static void AccumulateFrameBounds(
            Image gif,
            FrameDimension dim,
            int frameIndex,
            Bitmap scratch,
            Graphics g,
            ref byte[] buffer,
            ref int minX,
            ref int minY,
            ref int maxX,
            ref int maxY)
        {
            gif.SelectActiveFrame(dim, frameIndex);
            g.Clear(Color.Transparent);
            g.DrawImage(gif, 0, 0, scratch.Width, scratch.Height);

            var rect = new Rectangle(0, 0, scratch.Width, scratch.Height);
            BitmapData data = scratch.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int byteCount = data.Stride * scratch.Height;
                if (buffer == null || buffer.Length < byteCount)
                {
                    buffer = new byte[byteCount];
                }
                Marshal.Copy(data.Scan0, buffer, 0, byteCount);

                int stride = data.Stride;
                int w = scratch.Width;
                int h = scratch.Height;
                for (int y = 0; y < h; y++)
                {
                    int row = y * stride;
                    for (int x = 0; x < w; x++)
                    {
                        if (buffer[row + x * 4 + 3] > 12)
                        {
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }
                    }
                }
            }
            finally
            {
                scratch.UnlockBits(data);
            }
        }

        public void Dispose()
        {
            if (_gif != null)
            {
                _gif.Dispose();
                _gif = null;
            }
            if (_stream != null)
            {
                _stream.Dispose();
                _stream = null;
            }
        }
    }
}

