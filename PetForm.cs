using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace MilkFrog
{
    internal sealed class PetForm : Form
    {
        private const int MouseDragThresholdPixels = 5;
        private const int TouchDragThresholdPixels = 24;
        private const int LongPressDelayMs = 1000;
        private const int MaxFloatingTexts = 16;

        private struct FloatingText
        {
            public bool Active;
            public float X;
            public float Y;
            public float VelX;
            public float VelY;
            public float Age;
            public float Duration;
        }

        private readonly PetAppContext _context;
        private readonly JellySpring _spring = new JellySpring();
        private readonly FloatingText[] _floatingTexts = new FloatingText[MaxFloatingTexts];
        private readonly Random _rng = new Random();
        private readonly ColorMatrix _fadeMatrix = new ColorMatrix();
        private readonly ImageAttributes _fadeAttrs = new ImageAttributes();
        private readonly Stopwatch _clock = new Stopwatch();
        private readonly Timer _animTimer;
        private readonly Timer _longPressTimer;

        private readonly int _pianoNoteIndex; // -1 for normal pet, 0..7 for piano group
        private readonly string _labelText;

        private GifAnimation _laughAnim; // Lazy-loaded on first long-press to keep extra pets near-0 MB
        private Bitmap _cachedSprite;    // Pre-scaled Format32bppPArgb
        private Bitmap _meritSprite;     // Pre-rendered "功德 +1" sprite (zero per-frame text layout)
        private Bitmap _labelSprite;     // Pre-rendered static note label (e.g. "Do", "Re") for piano mode
        private Bitmap _frameBuffer;     // Reused per-frame canvas
        private Graphics _frameGraphics;

        private int _petSize = 180;
        private int _presetIndex = 1;
        private int _activeFloatingCount;
        private int _nextFloatingSlot;
        private bool _isTopMost = true;
        private bool _isLaughing;
        private int _laughChannel = -1;
        private bool _mouseDown;
        private int _activeTouchPointerId = -1;
        private bool _isDragging;
        private int _activeDragThreshold = MouseDragThresholdPixels;
        private Point _dragStartMouse;
        private Point _dragStartForm;
        private long _lastTicks;

        public int PetSize { get { return _petSize; } }
        public int PresetIndex { get { return _presetIndex; } }
        public bool IsPianoPet { get { return _pianoNoteIndex >= 0; } }

        public PetForm(PetAppContext context, int initialSize, int presetIndex, int pianoNoteIndex, string labelText)
        {
            _context = context;
            _petSize = initialSize;
            _presetIndex = (presetIndex >= 0 && presetIndex < JellyPreset.All.Length) ? presetIndex : 1;
            _pianoNoteIndex = pianoNoteIndex;
            _labelText = labelText;
            _isTopMost = context.IsTopMost;
            _spring.ApplyPreset(JellyPreset.All[_presetIndex]);

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;

            // Animation timer stays STOPPED when settled => 0% idle CPU
            _animTimer = new Timer { Interval = 15 };
            _animTimer.Tick += OnAnimationTick;

            _longPressTimer = new Timer { Interval = LongPressDelayMs };
            _longPressTimer.Tick += OnLongPressTick;

            RebuildBuffers(_petSize);
        }

        public void SetPetSize(int newSize)
        {
            if (_petSize != newSize)
            {
                RebuildBuffers(newSize);
            }
        }

        public void SetFeelPreset(int presetIndex)
        {
            _presetIndex = presetIndex;
            _spring.ApplyPreset(JellyPreset.All[presetIndex]);
            if (!_isLaughing)
            {
                _spring.TriggerSquash(0.25f);
                StartAnimationLoop();
                RenderFrame();
            }
        }

        public void PlaySpawnBounce()
        {
            _spring.TriggerDropBounce();
            StartAnimationLoop();
            RenderFrame();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_LAYERED
                            | NativeMethods.WS_EX_TOOLWINDOW
                            | NativeMethods.WS_EX_NOACTIVATE
                            | NativeMethods.WS_EX_TOPMOST;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            NativeMethods.SetProp(
                Handle,
                NativeMethods.TabletPropertyName,
                new IntPtr(NativeMethods.TABLET_DISABLE_ALL_HOLD_GESTURES));
            RenderFrame();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            NativeMethods.RemoveProp(Handle, NativeMethods.TabletPropertyName);
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_TABLET_QUERYSYSTEMGESTURESTATUS)
            {
                m.Result = new IntPtr(NativeMethods.TABLET_DISABLE_ALL_HOLD_GESTURES);
                return;
            }

            // Native WM_POINTER handling for touch/pen: fires IMMEDIATELY on finger down
            // (unlike synthesized WM_LBUTTONDOWN which Windows often delays until finger up)
            if (m.Msg == NativeMethods.WM_POINTERDOWN)
            {
                int pointerId = unchecked((int)(m.WParam.ToInt64() & 0xFFFF));
                if (_activeTouchPointerId == -1)
                {
                    Point screenPt = ExtractScreenPoint(m.LParam);
                    _activeTouchPointerId = pointerId;
                    HandlePrimaryPress(screenPt, true);
                }
                m.Result = IntPtr.Zero;
                return;
            }

            if (m.Msg == NativeMethods.WM_POINTERUPDATE)
            {
                int pointerId = unchecked((int)(m.WParam.ToInt64() & 0xFFFF));
                if (pointerId == _activeTouchPointerId)
                {
                    Point screenPt = ExtractScreenPoint(m.LParam);
                    HandlePrimaryMove(screenPt);
                }
                m.Result = IntPtr.Zero;
                return;
            }

            if (m.Msg == NativeMethods.WM_POINTERUP || m.Msg == NativeMethods.WM_POINTERCAPTURECHANGED)
            {
                int pointerId = unchecked((int)(m.WParam.ToInt64() & 0xFFFF));
                if (pointerId == _activeTouchPointerId)
                {
                    _activeTouchPointerId = -1;
                    HandlePrimaryRelease();
                }
                m.Result = IntPtr.Zero;
                return;
            }

            // Block touch-synthesized context menu so press-and-hold never pops up a right-click menu
            if (m.Msg == NativeMethods.WM_CONTEXTMENU && NativeMethods.IsTouchOrPenMessage())
            {
                return;
            }

            base.WndProc(ref m);
        }

        private static Point ExtractScreenPoint(IntPtr lParam)
        {
            long raw = lParam.ToInt64();
            int x = unchecked((short)(raw & 0xFFFF));
            int y = unchecked((short)((raw >> 16) & 0xFFFF));
            return new Point(x, y);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            // Ignore touch-synthesized mouse events (handled directly via WM_POINTER*)
            if (NativeMethods.IsTouchOrPenMessage())
            {
                return;
            }

            if (e.Button == MouseButtons.Right)
            {
                _context.ShowPetCloseMenu(this, Cursor.Position);
                return;
            }

            if (e.Button == MouseButtons.Left)
            {
                _mouseDown = true;
                HandlePrimaryPress(Cursor.Position, false);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (!_mouseDown || NativeMethods.IsTouchOrPenMessage())
            {
                return;
            }

            HandlePrimaryMove(Cursor.Position);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            if (NativeMethods.IsTouchOrPenMessage())
            {
                return;
            }

            if (e.Button == MouseButtons.Left && _mouseDown)
            {
                _mouseDown = false;
                HandlePrimaryRelease();
            }
        }

        private void HandlePrimaryPress(Point screenPos, bool isTouch)
        {
            _isDragging = false;
            _activeDragThreshold = isTouch ? TouchDragThresholdPixels : MouseDragThresholdPixels;
            _dragStartMouse = screenPos;
            _dragStartForm = Location;

            // While laughing, do not interrupt playback until it finishes (dragging still works)
            if (_isLaughing)
            {
                return;
            }

            // Arm long-press detector immediately on press down (disabled in Piano Mode)
            _longPressTimer.Stop();
            if (!IsPianoPet)
            {
                _longPressTimer.Start();
            }

            // Instant interruptible squash + sound on click/tap!
            int localX = screenPos.X - Left;
            float centerX = Width * 0.5f;
            float hitOffsetX = (localX - centerX) / (_petSize * 0.5f);
            _spring.TriggerSquash(hitOffsetX);

            if (IsPianoPet)
            {
                _context.Sound.PlayPianoNote(_pianoNoteIndex);
            }
            else
            {
                _context.Sound.Play();
                if (_context.Sound.Mode == SoundMode.Mokugyo)
                {
                    SpawnMeritText();
                }
            }

            StartAnimationLoop();
            RenderFrame();
        }

        private void SpawnMeritText()
        {
            if (_frameBuffer == null || _meritSprite == null)
            {
                return;
            }

            // Reuse an inactive slot, or overwrite the oldest ring slot under frantic clicking
            int slot = -1;
            for (int i = 0; i < MaxFloatingTexts; i++)
            {
                if (!_floatingTexts[i].Active)
                {
                    slot = i;
                    break;
                }
            }
            if (slot < 0)
            {
                slot = _nextFloatingSlot;
                _nextFloatingSlot = (_nextFloatingSlot + 1) % MaxFloatingTexts;
            }
            else
            {
                _activeFloatingCount++;
            }

            float pivotX = _frameBuffer.Width * 0.5f;
            float pivotY = _frameBuffer.Height * 0.80f;
            float jitterX = ((float)_rng.NextDouble() * 2f - 1f) * (_petSize * 0.14f);

            _floatingTexts[slot].Active = true;
            _floatingTexts[slot].X = pivotX + jitterX;
            _floatingTexts[slot].Y = pivotY - _petSize * 0.78f;
            _floatingTexts[slot].VelX = jitterX * 0.35f;
            _floatingTexts[slot].VelY = -_petSize * 0.48f;
            _floatingTexts[slot].Age = 0f;
            _floatingTexts[slot].Duration = 0.78f;
        }

        private void HandlePrimaryMove(Point screenPos)
        {
            int dx = screenPos.X - _dragStartMouse.X;
            int dy = screenPos.Y - _dragStartMouse.Y;

            if (!_isDragging && (Math.Abs(dx) >= _activeDragThreshold || Math.Abs(dy) >= _activeDragThreshold))
            {
                _isDragging = true;
                _longPressTimer.Stop();
            }

            if (_isDragging)
            {
                Location = new Point(_dragStartForm.X + dx, _dragStartForm.Y + dy);
            }
        }

        private void HandlePrimaryRelease()
        {
            bool wasDragging = _isDragging;
            _isDragging = false;
            _longPressTimer.Stop();

            if (wasDragging && !_isLaughing)
            {
                _spring.TriggerDropBounce();
                StartAnimationLoop();
            }
        }

        private void OnLongPressTick(object sender, EventArgs e)
        {
            _longPressTimer.Stop();
            if ((!_mouseDown && _activeTouchPointerId == -1) || _isDragging)
            {
                return;
            }

            StartLaugh();
        }

        private void StartLaugh()
        {
            if (_laughAnim == null)
            {
                _laughAnim = new GifAnimation(ResourceLoader.OpenStream("laugh.gif"));
            }

            if (!_laughAnim.IsLoaded)
            {
                return;
            }

            _isLaughing = true;
            _laughAnim.Reset();
            _laughChannel = _context.Sound.PlayLaugh();

            StartAnimationLoop();
            RenderFrame();
        }

        private void StopLaugh()
        {
            if (!_isLaughing)
            {
                return;
            }

            _isLaughing = false;
            if (_laughChannel >= 0)
            {
                _context.Sound.StopLaugh(_laughChannel);
                _laughChannel = -1;
            }
            RenderFrame();
        }

        private void StartAnimationLoop()
        {
            if (!_animTimer.Enabled)
            {
                _clock.Restart();
                _lastTicks = 0;
                _animTimer.Start();
            }
        }

        private void OnAnimationTick(object sender, EventArgs e)
        {
            long now = _clock.ElapsedTicks;
            float dt = (float)(now - _lastTicks) / Stopwatch.Frequency;
            _lastTicks = now;

            if (dt <= 0f)
            {
                return;
            }

            bool needRender = false;

            if (!_spring.IsSettled)
            {
                _spring.Step(dt);
                needRender = true;
            }

            if (_activeFloatingCount > 0)
            {
                float clampedDt = Math.Min(dt, 0.05f);
                int alive = 0;
                for (int i = 0; i < MaxFloatingTexts; i++)
                {
                    if (!_floatingTexts[i].Active)
                    {
                        continue;
                    }

                    _floatingTexts[i].Age += clampedDt;
                    if (_floatingTexts[i].Age >= _floatingTexts[i].Duration)
                    {
                        _floatingTexts[i].Active = false;
                        continue;
                    }

                    _floatingTexts[i].X += _floatingTexts[i].VelX * clampedDt;
                    _floatingTexts[i].Y += _floatingTexts[i].VelY * clampedDt;
                    // Gentle upward deceleration
                    _floatingTexts[i].VelY *= (1f - 0.9f * clampedDt);
                    alive++;
                }

                _activeFloatingCount = alive;
                needRender = true;
            }

            if (_isLaughing)
            {
                if (_laughAnim.Advance(dt * 1000f))
                {
                    needRender = true;
                }

                if (_laughAnim.IsFinished)
                {
                    StopLaugh();
                    needRender = false; // StopLaugh already rendered the resting sprite
                }
            }

            if (needRender)
            {
                RenderFrame();
            }

            if (!_isLaughing && _spring.IsSettled && _activeFloatingCount == 0)
            {
                _animTimer.Stop();
                _clock.Stop();
            }
        }

        private void RenderFrame()
        {
            if (!IsHandleCreated || _frameBuffer == null || _cachedSprite == null)
            {
                return;
            }

            _frameGraphics.Clear(Color.Transparent);

            // Pivot at bottom-center of the frog so squash/stretch stays planted on the ground
            float pivotX = _frameBuffer.Width * 0.5f;
            float pivotY = _frameBuffer.Height * 0.80f;

            var state = _frameGraphics.Save();

            if (_isLaughing && _laughAnim != null && _laughAnim.IsLoaded)
            {
                // Fit trimmed GIF bounding box to match the pet's visual size without clipping
                Rectangle crop = _laughAnim.CropRect;
                float aspect = (float)crop.Width / Math.Max(1, crop.Height);

                float targetW = _petSize * 1.05f;
                float targetH = targetW / aspect;

                // Ensure tall animations fit cleanly inside the canvas above pivotY
                float maxH = pivotY * 0.94f;
                if (targetH > maxH)
                {
                    targetH = maxH;
                    targetW = targetH * aspect;
                }

                // Align bottom of trimmed GIF with the frog's feet
                float footY = pivotY - _petSize * 0.08f;
                RectangleF dest = new RectangleF(pivotX - targetW * 0.5f, footY - targetH, targetW, targetH);
                _laughAnim.DrawCurrentFrame(_frameGraphics, dest);
            }
            else
            {
                _frameGraphics.TranslateTransform(pivotX, pivotY);
                if (Math.Abs(_spring.TiltDegrees) > 0.01f)
                {
                    _frameGraphics.RotateTransform(_spring.TiltDegrees);
                }
                _frameGraphics.ScaleTransform(_spring.ScaleX, _spring.ScaleY);

                float drawW = _cachedSprite.Width;
                float drawH = _cachedSprite.Height;
                _frameGraphics.DrawImage(_cachedSprite, -drawW * 0.5f, -drawH, drawW, drawH);
            }

            _frameGraphics.Restore(state);

            if (_labelSprite != null)
            {
                // Draw static note label cleanly above the piano frog's head
                float labelY = pivotY - _petSize * _spring.ScaleY - _labelSprite.Height - 4f;
                if (labelY < 2f) labelY = 2f;
                float labelX = pivotX - _labelSprite.Width * 0.5f;
                _frameGraphics.DrawImage(_labelSprite, labelX, labelY, _labelSprite.Width, _labelSprite.Height);
            }

            if (_activeFloatingCount > 0 && _meritSprite != null)
            {
                DrawFloatingMeritTexts(_frameGraphics);
            }

            PresentLayeredBitmap(_frameBuffer);
        }

        private void DrawFloatingMeritTexts(Graphics g)
        {
            int srcW = _meritSprite.Width;
            int srcH = _meritSprite.Height;

            for (int i = 0; i < MaxFloatingTexts; i++)
            {
                if (!_floatingTexts[i].Active)
                {
                    continue;
                }

                float t = _floatingTexts[i].Age / _floatingTexts[i].Duration;
                // Quick pop-in scale, smooth fade-out in the last 45%
                float scale = t < 0.14f ? (0.82f + (t / 0.14f) * 0.22f) : 1.0f;
                float alpha = t < 0.55f ? 1.0f : Math.Max(0f, 1f - (t - 0.55f) / 0.45f);

                if (alpha <= 0.01f)
                {
                    continue;
                }

                float drawW = srcW * scale;
                float drawH = srcH * scale;
                var dest = new Rectangle(
                    (int)Math.Round(_floatingTexts[i].X - drawW * 0.5f),
                    (int)Math.Round(_floatingTexts[i].Y - drawH * 0.5f),
                    (int)Math.Round(drawW),
                    (int)Math.Round(drawH));

                if (alpha >= 0.99f)
                {
                    g.DrawImage(_meritSprite, dest);
                }
                else
                {
                    _fadeMatrix.Matrix33 = alpha;
                    _fadeAttrs.SetColorMatrix(_fadeMatrix, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                    g.DrawImage(_meritSprite, dest, 0, 0, srcW, srcH, GraphicsUnit.Pixel, _fadeAttrs);
                }
            }
        }

        private void PresentLayeredBitmap(Bitmap bitmap)
        {
            IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
            IntPtr memDc = NativeMethods.CreateCompatibleDC(screenDc);
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr oldBitmap = IntPtr.Zero;

            try
            {
                hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
                oldBitmap = NativeMethods.SelectObject(memDc, hBitmap);

                Size size = new Size(bitmap.Width, bitmap.Height);
                Point srcPos = new Point(0, 0);
                Point dstPos = new Point(Left, Top);

                var blend = new NativeMethods.BLENDFUNCTION
                {
                    BlendOp = NativeMethods.AC_SRC_OVER,
                    BlendFlags = 0,
                    SourceConstantAlpha = 255,
                    AlphaFormat = NativeMethods.AC_SRC_ALPHA
                };

                NativeMethods.UpdateLayeredWindow(
                    Handle,
                    screenDc,
                    ref dstPos,
                    ref size,
                    memDc,
                    ref srcPos,
                    0,
                    ref blend,
                    NativeMethods.ULW_ALPHA);
            }
            finally
            {
                if (oldBitmap != IntPtr.Zero)
                {
                    NativeMethods.SelectObject(memDc, oldBitmap);
                }
                if (hBitmap != IntPtr.Zero)
                {
                    NativeMethods.DeleteObject(hBitmap);
                }
                NativeMethods.DeleteDC(memDc);
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private void RebuildBuffers(int newPetSize)
        {
            Point oldCenter = new Point(Left + Width / 2, Top + Height / 2);
            bool hadSize = Width > 0 && Height > 0;

            _petSize = newPetSize;
            int canvasSize = (int)Math.Ceiling(_petSize * 1.95f);

            if (_cachedSprite != null)
            {
                _cachedSprite.Dispose();
            }
            _cachedSprite = PetAppContext.ConvertToPArgb(_context.SourceOriginal, _petSize, _petSize);

            if (_meritSprite != null)
            {
                _meritSprite.Dispose();
                _meritSprite = null;
            }
            if (!IsPianoPet)
            {
                _meritSprite = CreateOutlinedTextSprite("功德 +1", _petSize, 0.115f, Color.FromArgb(255, 255, 224, 102));
            }

            if (_labelSprite != null)
            {
                _labelSprite.Dispose();
                _labelSprite = null;
            }
            if (!string.IsNullOrEmpty(_labelText))
            {
                _labelSprite = CreateOutlinedTextSprite(_labelText, _petSize, 0.135f, Color.White);
            }

            if (_frameGraphics != null)
            {
                _frameGraphics.Dispose();
            }
            if (_frameBuffer != null)
            {
                _frameBuffer.Dispose();
            }
            _frameBuffer = new Bitmap(canvasSize, canvasSize, PixelFormat.Format32bppPArgb);
            _frameGraphics = Graphics.FromImage(_frameBuffer);
            _frameGraphics.CompositingMode = CompositingMode.SourceOver;
            _frameGraphics.CompositingQuality = CompositingQuality.HighQuality;
            _frameGraphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            _frameGraphics.SmoothingMode = SmoothingMode.HighQuality;
            _frameGraphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

            Size = new Size(canvasSize, canvasSize);
            if (hadSize)
            {
                Location = new Point(oldCenter.X - canvasSize / 2, oldCenter.Y - canvasSize / 2);
            }

            if (IsHandleCreated)
            {
                RenderFrame();
            }
        }

        public void PlaceNearBottomRight()
        {
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(
                area.Right - Width - 24,
                area.Bottom - Height - 8);
        }

        public void ApplyTopMost(bool topMost)
        {
            _isTopMost = topMost;
            if (!IsHandleCreated)
            {
                return;
            }

            NativeMethods.SetWindowPos(
                Handle,
                _isTopMost ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_NOTOPMOST,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }

        private static Bitmap CreateOutlinedTextSprite(string text, int petSize, float sizeFactor, Color fillColor)
        {
            float fontSize = Math.Max(13f, petSize * sizeFactor);
            int pad = 6;

            using (var fontFamily = new FontFamily("Microsoft YaHei UI"))
            using (var path = new GraphicsPath())
            {
                path.AddString(
                    text,
                    fontFamily,
                    (int)FontStyle.Bold,
                    fontSize * 1.33f,
                    new PointF(pad, pad),
                    StringFormat.GenericTypographic);

                RectangleF bounds = path.GetBounds();
                int w = Math.Max(1, (int)Math.Ceiling(bounds.Right + pad));
                int h = Math.Max(1, (int)Math.Ceiling(bounds.Bottom + pad));

                var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);

                    // Crisp dark outline + vibrant fill for readability on any wallpaper
                    using (var outline = new Pen(Color.FromArgb(225, 32, 24, 16), 3.4f))
                    using (var fill = new SolidBrush(fillColor))
                    {
                        outline.LineJoin = LineJoin.Round;
                        g.DrawPath(outline, path);
                        g.FillPath(fill, path);
                    }
                }
                return bmp;
            }
        }

        private static Bitmap ConvertToPArgb(Bitmap src, int width, int height)
        {
            var dest = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(dest))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, 0, 0, width, height);
            }
            return dest;
        }

        private static Icon CreateTrayIcon(Bitmap src, out IntPtr hIcon)
        {
            using (var small = ConvertToPArgb(src, 32, 32))
            {
                hIcon = small.GetHicon();
                return Icon.FromHandle(hIcon);
            }
        }

        private static string ResolveAssetPath(string baseDir, string fileName)
        {
            string direct = Path.Combine(baseDir, fileName);
            if (File.Exists(direct))
            {
                return direct;
            }

            // Fallback when launched from bin\Debug or bin\Release
            string parent = Path.GetFullPath(Path.Combine(baseDir, "..", "..", fileName));
            return File.Exists(parent) ? parent : direct;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_laughChannel >= 0)
                {
                    _context.Sound.StopLaugh(_laughChannel);
                    _laughChannel = -1;
                }
                if (_longPressTimer != null)
                {
                    _longPressTimer.Stop();
                    _longPressTimer.Dispose();
                }
                if (_animTimer != null)
                {
                    _animTimer.Stop();
                    _animTimer.Dispose();
                }
                if (_laughAnim != null)
                {
                    _laughAnim.Dispose();
                }

                if (_fadeAttrs != null) _fadeAttrs.Dispose();
                if (_frameGraphics != null) _frameGraphics.Dispose();
                if (_frameBuffer != null) _frameBuffer.Dispose();
                if (_labelSprite != null) _labelSprite.Dispose();
                if (_meritSprite != null) _meritSprite.Dispose();
                if (_cachedSprite != null) _cachedSprite.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
