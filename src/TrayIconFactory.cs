using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PeripheralBattery
{
    public static class TrayIconFactory
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        public static Color LevelColor(int percent)
        {
            if (percent <= 10) return Color.FromArgb(248, 113, 113);   // 红
            if (percent <= 20) return Color.FromArgb(251, 146, 60);    // 橙
            if (percent <= 50) return Color.FromArgb(251, 191, 36);    // 琥珀
            return Color.FromArgb(52, 211, 153);                        // 绿
        }

        public static Color TintColor(int? percent, bool charging, int alpha)
        {
            Color c;
            if (charging) c = Color.FromArgb(56, 189, 248);
            else if (!percent.HasValue) c = Color.FromArgb(148, 163, 184);
            else c = LevelColor(percent.Value);
            return Color.FromArgb(alpha, c.R, c.G, c.B);
        }

        public static Icon CreateTrayIcon(int? percent, bool charging, bool anyKnown)
        {
            Size sz = SystemInformation.SmallIconSize;
            int w = Math.Max(16, sz.Width);
            int h = Math.Max(16, sz.Height);
            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    float s = w / 16f;

                    Color accent;
                    if (charging) accent = Color.FromArgb(56, 189, 248);
                    else if (percent.HasValue) accent = LevelColor(percent.Value);
                    else accent = Color.FromArgb(148, 163, 184);

                    Color outline = Color.FromArgb(235, 241, 245, 249);
                    float bx = 1.2f * s, by = 4.0f * s, bw = 11.4f * s, bh = 8.0f * s, br = 2.0f * s;
                    using (GraphicsPath body = RoundRect(new RectangleF(bx, by, bw, bh), br))
                    using (Pen pen = new Pen(outline, 1.25f * s))
                    {
                        pen.LineJoin = LineJoin.Round;
                        g.DrawPath(pen, body);
                    }
                    // 电池正极
                    float cx = bx + bw + 0.35f * s, cy = by + bh * 0.30f, cw = 1.55f * s, ch = bh * 0.40f;
                    using (GraphicsPath cap = RoundRect(new RectangleF(cx, cy, cw, ch), 0.7f * s))
                    using (SolidBrush capBrush = new SolidBrush(outline))
                        g.FillPath(capBrush, cap);

                    float innerX = bx + 1.9f * s, innerY = by + 1.75f * s;
                    float innerW = bw - 3.8f * s, innerH = bh - 3.5f * s;
                    if (percent.HasValue && anyKnown)
                    {
                        float pct = Math.Max(0, Math.Min(100, percent.Value)) / 100f;
                        float fillW = innerW * pct;
                        if (fillW > 0.1f)
                        {
                            if (fillW < innerH) fillW = Math.Min(innerH, innerW);
                            using (GraphicsPath fill = RoundRect(new RectangleF(innerX, innerY, fillW, innerH), Math.Min(1.4f * s, fillW / 2f)))
                            using (SolidBrush b = new SolidBrush(accent))
                                g.FillPath(b, fill);
                        }
                        else
                        {
                            // 0%：画一条细线表示空电
                            using (Pen p = new Pen(Color.FromArgb(180, accent), 1.2f * s))
                                g.DrawLine(p, innerX + 0.5f * s, innerY + innerH / 2f, innerX + innerW - 0.5f * s, innerY + innerH / 2f);
                        }
                    }
                    else
                    {
                        // 未知：灰色空电池 + 中间小点
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(120, accent)))
                        {
                            float d = 1.6f * s;
                            g.FillEllipse(b, innerX + (innerW - d) / 2f, innerY + (innerH - d) / 2f, d, d);
                        }
                    }
                }
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon tmp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)tmp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = radius * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0.01f)
            {
                p.AddRectangle(r);
                p.CloseFigure();
                return p;
            }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
