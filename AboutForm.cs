using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Windows.Forms;

namespace MilkFrog
{
    /// <summary>
    /// Lightweight X (Twitter)-style personal profile About dialog.
    /// Pure GDI+ rendering with zero external dependencies; disposes all images on close.
    /// </summary>
    internal sealed class AboutForm : Form
    {
        private const int CardWidth = 480;
        private const int BannerHeight = 160;
        private const int AvatarSize = 104;
        private const int AvatarBorder = 4;
        private const int PaddingX = 20;

        private const string TelegramUrl = "https://t.me/l1me0n7op";

        private Bitmap _bgBitmap;
        private Bitmap _avatarBitmap;

        private RectangleF _closeBtnRect;
        private RectangleF _tgLinkRect;

        private bool _hoverClose;
        private bool _hoverTg;

        private bool _dragging;
        private Point _dragStartMouse;
        private Point _dragStartForm;

        public AboutForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            KeyPreview = true;
            BackColor = Color.White;
            ClientSize = new Size(CardWidth, 392);
            Text = "关于 - Lime.";

            using (var raw = ResourceLoader.LoadBitmap("bg.jpg"))
            {
                if (raw != null)
                {
                    _bgBitmap = CreateCoverBitmap(raw, CardWidth, BannerHeight);
                }
            }

            using (var raw = ResourceLoader.LoadBitmap("icon.jpg"))
            {
                if (raw != null)
                {
                    _avatarBitmap = CreateCoverBitmap(raw, AvatarSize, AvatarSize);
                }
            }

            _closeBtnRect = new RectangleF(CardWidth - 40, 12, 28, 28);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                const int CS_DROPSHADOW = 0x00020000;
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= CS_DROPSHADOW;
                return cp;
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                Close();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
            {
                return;
            }

            if (_closeBtnRect.Contains(e.Location))
            {
                Close();
                return;
            }

            if (_tgLinkRect.Contains(e.Location))
            {
                OpenUrl(TelegramUrl);
                return;
            }

            _dragging = true;
            _dragStartMouse = Cursor.Position;
            _dragStartForm = Location;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (_dragging)
            {
                Point cur = Cursor.Position;
                Location = new Point(
                    _dragStartForm.X + (cur.X - _dragStartMouse.X),
                    _dragStartForm.Y + (cur.Y - _dragStartMouse.Y));
                return;
            }

            bool hClose = _closeBtnRect.Contains(e.Location);
            bool hTg = _tgLinkRect.Contains(e.Location);

            if (hClose != _hoverClose || hTg != _hoverTg)
            {
                _hoverClose = hClose;
                _hoverTg = hTg;
                Cursor = (hClose || hTg) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _dragging = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            g.Clear(Color.White);

            // 1. Top Banner
            if (_bgBitmap != null)
            {
                g.DrawImage(_bgBitmap, 0, 0, CardWidth, BannerHeight);
            }
            else
            {
                using (var brush = new SolidBrush(Color.FromArgb(207, 217, 222)))
                {
                    g.FillRectangle(brush, 0, 0, CardWidth, BannerHeight);
                }
            }

            // 2. Close button (top-right on banner)
            using (var closeBg = new SolidBrush(Color.FromArgb(_hoverClose ? 175 : 120, 15, 20, 25)))
            {
                g.FillEllipse(closeBg, _closeBtnRect);
            }
            using (var closePen = new Pen(Color.White, 1.8f))
            {
                closePen.StartCap = LineCap.Round;
                closePen.EndCap = LineCap.Round;
                float cx = _closeBtnRect.X + _closeBtnRect.Width * 0.5f;
                float cy = _closeBtnRect.Y + _closeBtnRect.Height * 0.5f;
                g.DrawLine(closePen, cx - 4.5f, cy - 4.5f, cx + 4.5f, cy + 4.5f);
                g.DrawLine(closePen, cx + 4.5f, cy - 4.5f, cx - 4.5f, cy + 4.5f);
            }

            // 3. Overlapping Circular Avatar with thick white ring
            float avatarX = PaddingX;
            float avatarY = BannerHeight - AvatarSize * 0.5f;
            RectangleF outerRing = new RectangleF(
                avatarX - AvatarBorder,
                avatarY - AvatarBorder,
                AvatarSize + AvatarBorder * 2,
                AvatarSize + AvatarBorder * 2);

            using (var whiteBrush = new SolidBrush(Color.White))
            {
                g.FillEllipse(whiteBrush, outerRing);
            }

            RectangleF avatarRect = new RectangleF(avatarX, avatarY, AvatarSize, AvatarSize);
            if (_avatarBitmap != null)
            {
                GraphicsState state = g.Save();
                using (var clipPath = new GraphicsPath())
                {
                    clipPath.AddEllipse(avatarRect);
                    g.SetClip(clipPath);
                    g.DrawImage(_avatarBitmap, avatarRect);
                }
                g.Restore(state);
            }
            else
            {
                using (var fallback = new SolidBrush(Color.FromArgb(29, 155, 240)))
                {
                    g.FillEllipse(fallback, avatarRect);
                }
            }

            // 4. Name + Verified Badge + @handle
            float curY = avatarY + AvatarSize + 10;
            Color primaryColor = Color.FromArgb(15, 20, 25);
            Color secondaryColor = Color.FromArgb(83, 100, 113);
            Color linkBlue = Color.FromArgb(29, 155, 240);

            using (var nameFont = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold))
            using (var primaryBrush = new SolidBrush(primaryColor))
            {
                string displayName = "Lime.";
                g.DrawString(displayName, nameFont, primaryBrush, PaddingX, curY);
                SizeF nameSize = g.MeasureString(displayName, nameFont);

                // X-style blue verified checkmark badge next to name
                DrawVerifiedBadge(g, PaddingX + nameSize.Width + 2, curY + 5, 18f, linkBlue);
                curY += nameSize.Height - 2;
            }

            using (var handleFont = new Font("Segoe UI", 10f, FontStyle.Regular))
            using (var secondaryBrush = new SolidBrush(secondaryColor))
            {
                g.DrawString("@l1me0n7op", handleFont, secondaryBrush, PaddingX + 1, curY);
                curY += 28;
            }

            // 6. Bio
            using (var bioFont = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Regular))
            using (var primaryBrush = new SolidBrush(primaryColor))
            {
                g.DrawString("聚是火簇，散作繁星。", bioFont, primaryBrush, PaddingX, curY);
                curY += 30;
            }

            // 6. Meta info row: Telegram Link (centered icon)
            using (var linkFont = new Font("Segoe UI", 9.5f, _hoverTg ? FontStyle.Underline : FontStyle.Regular))
            using (var linkBrush = new SolidBrush(linkBlue))
            using (var iconPen = new Pen(secondaryColor, 1.4f))
            {
                iconPen.StartCap = LineCap.Round;
                iconPen.EndCap = LineCap.Round;

                float x = PaddingX + 1;
                string tgText = "t.me/l1me0n7op";
                SizeF tgSize = g.MeasureString(tgText, linkFont);

                // Vertically center the 12x12 link icon with the text line
                float iconCenterY = curY + tgSize.Height * 0.5f + 0.5f;
                DrawLinkIcon(g, iconPen, x + 6f, iconCenterY);

                float textX = x + 18f;
                _tgLinkRect = new RectangleF(x, curY, 18f + tgSize.Width, tgSize.Height);
                g.DrawString(tgText, linkFont, linkBrush, textX, curY);

                curY += 34;
            }

            // 7. Subtle footer divider + app info with comfortable bottom padding
            using (var divPen = new Pen(Color.FromArgb(239, 243, 244), 1f))
            {
                g.DrawLine(divPen, PaddingX, curY, CardWidth - PaddingX, curY);
            }

            using (var footerFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular))
            using (var footerBrush = new SolidBrush(Color.FromArgb(139, 152, 165)))
            {
                g.DrawString("MilkFrog 桌宠  ·  .NET Framework 4.6.2", footerFont, footerBrush, PaddingX, curY + 14);
            }

            // Crisp outer 1px border
            using (var borderPen = new Pen(Color.FromArgb(225, 232, 237), 1f))
            {
                g.DrawRectangle(borderPen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            }
        }

        private static void DrawVerifiedBadge(Graphics g, float x, float y, float size, Color color)
        {
            using (var brush = new SolidBrush(color))
            {
                g.FillEllipse(brush, x, y, size, size);
            }
            using (var pen = new Pen(Color.White, 1.9f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                PointF[] check = new[]
                {
                    new PointF(x + size * 0.27f, y + size * 0.52f),
                    new PointF(x + size * 0.44f, y + size * 0.69f),
                    new PointF(x + size * 0.74f, y + size * 0.34f)
                };
                g.DrawLines(pen, check);
            }
        }

        private static void DrawLinkIcon(Graphics g, Pen pen, float cx, float cy)
        {
            GraphicsState state = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(-45f);

            // Two clean interlocking chain links centered at (0, 0)
            g.DrawArc(pen, -6.5f, -2.6f, 5.2f, 5.2f, 90, 180);
            g.DrawLine(pen, -3.9f, -2.6f, -1.2f, -2.6f);
            g.DrawLine(pen, -3.9f, 2.6f, -1.2f, 2.6f);

            g.DrawArc(pen, 1.3f, -2.6f, 5.2f, 5.2f, 270, 180);
            g.DrawLine(pen, 1.2f, -2.6f, 3.9f, -2.6f);
            g.DrawLine(pen, 1.2f, 2.6f, 3.9f, 2.6f);

            g.DrawLine(pen, -2.5f, 0f, 2.5f, 0f);
            g.Restore(state);
        }

        private static Bitmap CreateCoverBitmap(Bitmap src, int targetW, int targetH)
        {
            float scale = Math.Max((float)targetW / src.Width, (float)targetH / src.Height);
            float drawW = src.Width * scale;
            float drawH = src.Height * scale;
            float offsetX = (targetW - drawW) * 0.5f;
            float offsetY = (targetH - drawH) * 0.5f;

            var dest = new Bitmap(targetW, targetH, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(dest))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.DrawImage(src, offsetX, offsetY, drawW, drawH);
            }
            return dest;
        }

        private static void OpenUrl(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch
            {
                // Ignore if default browser cannot be launched
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_bgBitmap != null)
                {
                    _bgBitmap.Dispose();
                    _bgBitmap = null;
                }
                if (_avatarBitmap != null)
                {
                    _avatarBitmap.Dispose();
                    _avatarBitmap = null;
                }
            }
            base.Dispose(disposing);
        }
    }
}

