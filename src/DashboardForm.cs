using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;

namespace PeripheralBattery
{
    // 双击桌宠打开的电量仪表盘：环形电量表、状态概览、设备卡片、自动刷新
    public class DashboardForm : Form
    {
        private class HitTarget
        {
            public RectangleF Rect;
            public string Id;
        }

        // ---------- 逻辑尺寸（96 DPI） ----------
        private const float W = 640f;
        private const float PadX = 22f;
        private const float HeaderH = 78f;
        private const float SummaryTop = 76f;
        private const float SummaryH = 84f;
        private const float CardsTop = 174f;
        private const float CardH = 146f;
        private const float CardGap = 12f;
        private const float EmptyH = 150f;
        private const float FooterGap = 14f;
        private const float FooterH = 62f;

        // ---------- 配色 ----------
        private static readonly Color CBg1 = Color.FromArgb(255, 247, 204);
        private static readonly Color CBg2 = Color.FromArgb(255, 222, 98);
        private static readonly Color CCream = Color.FromArgb(255, 254, 248);
        private static readonly Color CCream2 = Color.FromArgb(255, 250, 231);
        private static readonly Color COutline = Color.FromArgb(43, 33, 24);
        private static readonly Color CText = Color.FromArgb(43, 33, 24);
        private static readonly Color CText2 = Color.FromArgb(107, 85, 53);
        private static readonly Color CText3 = Color.FromArgb(138, 111, 72);
        private static readonly Color CAccent = Color.FromArgb(198, 40, 40);
        private static readonly Color CLine = Color.FromArgb(230, 208, 138);
        private static readonly Color CRingBg = Color.FromArgb(242, 227, 186);
        private static readonly Color CGreen = Color.FromArgb(31, 143, 84);
        private static readonly Color CAmber = Color.FromArgb(180, 110, 0);
        private static readonly Color COrange = Color.FromArgb(217, 119, 6);
        private static readonly Color CRed = Color.FromArgb(220, 38, 38);
        private static readonly Color CTeal = Color.FromArgb(23, 133, 155);
        private static readonly Color CPurple = Color.FromArgb(124, 92, 191);

        private readonly AppController _app;
        private AppSettings S { get { return _app.Settings; } }

        private List<DeviceReading> _readings = new List<DeviceReading>();
        private DateTime _updatedAt = DateTime.MinValue;
        private bool _refreshing;
        private int _spinAngle;
        private Timer _spinTimer;
        private readonly List<HitTarget> _hits = new List<HitTarget>();
        private string _hoverId;

        private bool _dragging;
        private bool _dragMoved;
        private Point _dragStartScreen;
        private Point _dragStartForm;
        private bool _closingForExit;

        private float _totalH = 512f;
        private float _cardsBottom = 476f;
        private float _footerTop = 490f;

        private Font _fTitle, _fSub, _fPill, _fClose, _fTileTitle, _fTileValue, _fTileValueSm, _fTileSub,
            _fRing, _fRingLabel, _fRingUnknown, _fCardName, _fChip, _fLabel, _fValue, _fNote,
            _fButton, _fSmall, _fSmallBold, _fEmptyTitle, _fEmptyDesc, _fFooter, _fFooterSub;

        public DashboardForm(AppController app)
        {
            _app = app;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            KeyPreview = true;
            Text = "皮卡丘电量仪表盘";
            BackColor = CBg2;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = app != null && app.Settings != null && app.Settings.TopMost;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            InitFonts();
            _spinTimer = new Timer();
            _spinTimer.Interval = 45;
            _spinTimer.Tick += delegate
            {
                if (!_refreshing) { _spinTimer.Stop(); return; }
                _spinAngle = (_spinAngle + 26) % 360;
                Invalidate();
            };

            RecalcLayout(false);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
                return cp;
            }
        }

        private float K
        {
            get
            {
                float dpi = 96f;
                try { dpi = DeviceDpi; } catch { }
                if (dpi < 72f) dpi = 96f;
                return dpi / 96f;
            }
        }

        private float Px(float v) { return v * K; }
        private int Pxi(float v) { return (int)Math.Round(v * K); }

        private void InitFonts()
        {
            string fam = "Microsoft YaHei UI";
            _fTitle = new Font(fam, 15f, FontStyle.Bold);
            _fSub = new Font(fam, 8.6f, FontStyle.Regular);
            _fPill = new Font(fam, 8f, FontStyle.Bold);
            _fClose = new Font(fam, 11f, FontStyle.Bold);
            _fTileTitle = new Font(fam, 8.4f, FontStyle.Regular);
            _fTileValue = new Font(fam, 17f, FontStyle.Bold);
            _fTileValueSm = new Font(fam, 12.2f, FontStyle.Bold);
            _fTileSub = new Font(fam, 7.7f, FontStyle.Regular);
            _fRing = new Font(fam, 15.5f, FontStyle.Bold);
            _fRingLabel = new Font(fam, 7.2f, FontStyle.Bold);
            _fRingUnknown = new Font(fam, 15f, FontStyle.Bold);
            _fCardName = new Font(fam, 12.2f, FontStyle.Bold);
            _fChip = new Font(fam, 7.5f, FontStyle.Bold);
            _fLabel = new Font(fam, 7.5f, FontStyle.Regular);
            _fValue = new Font(fam, 8.5f, FontStyle.Bold);
            _fNote = new Font(fam, 7.8f, FontStyle.Regular);
            _fButton = new Font(fam, 9.2f, FontStyle.Bold);
            _fSmall = new Font(fam, 8f, FontStyle.Regular);
            _fSmallBold = new Font(fam, 8.2f, FontStyle.Bold);
            _fEmptyTitle = new Font(fam, 11.8f, FontStyle.Bold);
            _fEmptyDesc = new Font(fam, 8.6f, FontStyle.Regular);
            _fFooter = new Font(fam, 8.1f, FontStyle.Regular);
            _fFooterSub = new Font(fam, 7.5f, FontStyle.Regular);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_spinTimer != null) { _spinTimer.Stop(); _spinTimer.Dispose(); _spinTimer = null; }
                Font[] fonts = new Font[] { _fTitle, _fSub, _fPill, _fClose, _fTileTitle, _fTileValue,
                    _fTileValueSm, _fTileSub, _fRing, _fRingLabel, _fRingUnknown, _fCardName, _fChip,
                    _fLabel, _fValue, _fNote, _fButton, _fSmall, _fSmallBold, _fEmptyTitle, _fEmptyDesc,
                    _fFooter, _fFooterSub };
                for (int i = 0; i < fonts.Length; i++) { try { if (fonts[i] != null) fonts[i].Dispose(); } catch { } }
            }
            base.Dispose(disposing);
        }

        // ==================================================================
        // 对外接口
        // ==================================================================
        public void PrepareExit() { _closingForExit = true; }

        public void SetData(List<DeviceReading> readings, DateTime updatedAt)
        {
            _readings = readings ?? new List<DeviceReading>();
            _updatedAt = updatedAt;
            RecalcLayout(true);
            if (Visible) Invalidate();
        }

        public void SetRefreshing(bool refreshing)
        {
            if (_refreshing == refreshing)
            {
                if (Visible) Invalidate();
                return;
            }
            _refreshing = refreshing;
            if (_refreshing)
            {
                if (!_spinTimer.Enabled) _spinTimer.Start();
            }
            else
            {
                _spinTimer.Stop();
            }
            if (Visible) Invalidate();
        }

        public void RefreshSettings()
        {
            TopMost = S != null && S.TopMost;
            if (Visible) Invalidate();
        }

        public void ShowCentered()
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            RecalcLayout(false);
            int x = wa.Left + Math.Max(0, (wa.Width - Width) / 2);
            int y = wa.Top + Math.Max(0, (wa.Height - Height) / 2 - Pxi(12f));
            Location = new Point(x, y);
            TopMost = S != null && S.TopMost;
            if (!Visible) Show();
            Activate();
            BringToFront();
            Invalidate();
        }

        private void RecalcLayout(bool keepPosition)
        {
            int visibleCount = Math.Min(_readings.Count, 4);
            float cardsBlockH = visibleCount == 0 ? EmptyH : visibleCount * CardH + (visibleCount - 1) * CardGap;
            _cardsBottom = CardsTop + cardsBlockH;
            _footerTop = _cardsBottom + FooterGap;
            _totalH = _footerTop + FooterH;

            int nw = Math.Max(1, Pxi(W));
            int nh = Math.Max(1, Pxi(_totalH));
            if (Width == nw && Height == nh) return;

            Point center = new Point(Left + Width / 2, Top + Height / 2);
            bool wasVisible = Visible;
            ClientSize = new Size(nw, nh);
            using (GraphicsPath gp = TrayIconFactory.RoundRect(new RectangleF(0, 0, nw, nh), Px(22f)))
                Region = new Region(gp);
            if (keepPosition && wasVisible)
                Location = new Point(center.X - nw / 2, center.Y - nh / 2);
            if (wasVisible) Invalidate();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Invalidate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_closingForExit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) { e.Handled = true; Hide(); }
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            RecalcLayout(false);
        }

        // ==================================================================
        // 工具绘制
        // ==================================================================
        private static string Fmt(string s, params object[] args)
        {
            return string.Format(CultureInfo.InvariantCulture, s, args);
        }

        private string ShortName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "设备";
            if (name.StartsWith("迈从 K980", StringComparison.Ordinal)) return "迈从 K980";
            if (name.Length > 11) return name.Substring(0, 10) + "…";
            return name;
        }

        private static Color LevelColor(int pct)
        {
            if (pct <= 10) return CRed;
            if (pct <= 20) return COrange;
            if (pct <= 50) return CAmber;
            return CGreen;
        }

        private void FillRound(Graphics g, Brush b, RectangleF r, float rad)
        {
            using (GraphicsPath p = TrayIconFactory.RoundRect(r, rad))
                g.FillPath(b, p);
        }

        private void StrokeRound(Graphics g, Pen pen, RectangleF r, float rad)
        {
            using (GraphicsPath p = TrayIconFactory.RoundRect(r, rad))
                g.DrawPath(pen, p);
        }

        private void DrawText(Graphics g, string text, Font f, Color c, RectangleF r, StringAlignment hAlign, StringAlignment vAlign, bool ellipsis)
        {
            using (SolidBrush b = new SolidBrush(c))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = hAlign;
                sf.LineAlignment = vAlign;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                if (ellipsis) sf.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(text ?? "", f, b, r, sf);
            }
        }

        private void DrawHitText(Graphics g, string text, Font f, Color c, float x, float y, float w, float h, StringAlignment align, bool ellipsis)
        {
            DrawText(g, text, f, c, new RectangleF(x, y, w, h), align, StringAlignment.Center, ellipsis);
        }

        private float Measure(Graphics g, string text, Font f)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            return g.MeasureString(text, f).Width;
        }

        private void AddHit(string id, RectangleF rect)
        {
            HitTarget t = new HitTarget();
            t.Id = id;
            t.Rect = rect;
            _hits.Add(t);
        }

        private string FindHit(PointF pt)
        {
            for (int i = _hits.Count - 1; i >= 0; i--)
            {
                if (_hits[i].Rect.Contains(pt)) return _hits[i].Id;
            }
            return null;
        }

        private void DrawSpark(Graphics g, float x, float y, float r, Color fill)
        {
            PointF[] pts = new PointF[8];
            for (int i = 0; i < 8; i++)
            {
                double a = i * Math.PI / 4.0 - Math.PI / 2.0;
                float rr = (i % 2 == 0) ? r : r * 0.34f;
                pts[i] = new PointF(x + (float)Math.Cos(a) * rr, y + (float)Math.Sin(a) * rr);
            }
            using (SolidBrush b = new SolidBrush(fill))
                g.FillPolygon(b, pts);
        }

        private void DrawSpinner(Graphics g, float cx, float cy, float r, Color c)
        {
            using (Pen p = new Pen(c, 2.2f))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                g.DrawArc(p, cx - r, cy - r, r * 2f, r * 2f, _spinAngle, 250);
            }
        }

        // ==================================================================
        // 绘制
        // ==================================================================
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform(K, K);
            _hits.Clear();

            DrawBackground(g);
            DrawHeader(g);
            DrawSummary(g);
            DrawCards(g);
            DrawFooter(g);

            if (!string.IsNullOrEmpty(_hoverId))
            {
                Cursor = Cursors.Hand;
            }
            else
            {
                Cursor = _dragging ? Cursors.SizeAll : Cursors.Default;
            }
        }

        private void DrawBackground(Graphics g)
        {
            RectangleF full = new RectangleF(0, 0, W, _totalH);
            using (LinearGradientBrush bg = new LinearGradientBrush(
                new PointF(0, 0), new PointF(W * 0.75f, _totalH), CBg1, CBg2))
            {
                g.FillRectangle(bg, full);
            }
            // 柔和光晕
            using (SolidBrush glow = new SolidBrush(Color.FromArgb(70, 255, 255, 255)))
                g.FillEllipse(glow, W - 210f, -90f, 320f, 220f);
            using (SolidBrush glow2 = new SolidBrush(Color.FromArgb(40, 255, 245, 190)))
                g.FillEllipse(glow2, -100f, _totalH - 170f, 260f, 220f);
            // 右上淡色闪电水印
            PointF[] bolt = new PointF[]
            {
                new PointF(W - 108f, 6f), new PointF(W - 140f, 54f), new PointF(W - 116f, 54f),
                new PointF(W - 148f, 104f), new PointF(W - 82f, 44f), new PointF(W - 108f, 44f),
                new PointF(W - 74f, 6f)
            };
            using (SolidBrush wm = new SolidBrush(Color.FromArgb(34, 255, 255, 255)))
                g.FillPolygon(wm, bolt);

            // 外框
            using (Pen pen = new Pen(COutline, 2.2f))
                StrokeRound(g, pen, new RectangleF(1.1f, 1.1f, W - 2.2f, _totalH - 2.2f), 21f);
            using (Pen inner = new Pen(Color.FromArgb(90, 255, 252, 235), 1.2f))
                StrokeRound(g, inner, new RectangleF(4f, 4f, W - 8f, _totalH - 8f), 18f);
        }

        private void DrawHeader(Graphics g)
        {
            DrawPikaBadge(g, 48f, 40f, 16.5f);

            DrawText(g, "皮卡丘电量仪表盘", _fTitle, CText, new RectangleF(82f, 18f, 300f, 28f), StringAlignment.Near, StringAlignment.Center, true);
            DrawText(g, "无线键鼠 · 实时电量监控", _fSub, CText2, new RectangleF(83f, 44f, 260f, 18f), StringAlignment.Near, StringAlignment.Center, true);

            // 实时监控胶囊
            RectangleF pill = new RectangleF(W - 198f, 26f, 104f, 26f);
            using (SolidBrush pb = new SolidBrush(Color.FromArgb(175, 255, 253, 244)))
                FillRound(g, pb, pill, 13f);
            using (Pen pp = new Pen(Color.FromArgb(90, 43, 33, 24), 1.1f))
                StrokeRound(g, pp, pill, 13f);
            float pulse = 0.75f + 0.25f * (float)Math.Sin(Environment.TickCount / 420.0);
            using (SolidBrush dot = new SolidBrush(Color.FromArgb(255, (int)(31 + 40 * pulse), (int)(143 + 30 * pulse), 84)))
                g.FillEllipse(dot, pill.X + 11f, pill.Y + 9.5f, 7f, 7f);
            DrawText(g, "实时监控中", _fPill, CText2, new RectangleF(pill.X + 22f, pill.Y, pill.Width - 26f, pill.Height), StringAlignment.Near, StringAlignment.Center, false);

            // 关闭按钮
            RectangleF closeRect = new RectangleF(W - 78f, 23f, 32f, 32f);
            bool closeHover = _hoverId == "close";
            using (SolidBrush cb = new SolidBrush(closeHover ? CAccent : Color.FromArgb(150, 255, 253, 244)))
                g.FillEllipse(cb, closeRect);
            using (Pen cp = new Pen(closeHover ? Color.FromArgb(255, 253, 244) : COutline, 2.1f))
            {
                cp.StartCap = LineCap.Round;
                cp.EndCap = LineCap.Round;
                float mx = closeRect.X + closeRect.Width / 2f;
                float my = closeRect.Y + closeRect.Height / 2f;
                g.DrawLine(cp, mx - 5f, my - 5f, mx + 5f, my + 5f);
                g.DrawLine(cp, mx + 5f, my - 5f, mx - 5f, my + 5f);
            }
            AddHit("close", closeRect);

            // 分隔线
            using (Pen line = new Pen(Color.FromArgb(55, 43, 33, 24), 1f))
                g.DrawLine(line, line_pen_x(), HeaderH - 2f, W - PadX, HeaderH - 2f);
        }

        private float line_pen_x() { return PadX; }

        private void DrawPikaBadge(Graphics g, float cx, float cy, float r)
        {
            // 耳朵
            PointF[] earL = new PointF[] { new PointF(cx - r * 0.72f, cy - r * 0.55f), new PointF(cx - r * 1.15f, cy - r * 1.78f), new PointF(cx - r * 0.20f, cy - r * 0.92f) };
            PointF[] earR = new PointF[] { new PointF(cx + r * 0.72f, cy - r * 0.55f), new PointF(cx + r * 1.15f, cy - r * 1.78f), new PointF(cx + r * 0.20f, cy - r * 0.92f) };
            using (SolidBrush y = new SolidBrush(Color.FromArgb(255, 224, 74)))
            using (Pen p = new Pen(COutline, 1.9f))
            {
                p.LineJoin = LineJoin.Round;
                g.FillPolygon(y, earL); g.DrawPolygon(p, earL);
                g.FillPolygon(y, earR); g.DrawPolygon(p, earR);
            }
            // 耳尖黑色
            using (SolidBrush b = new SolidBrush(COutline))
            {
                g.FillPolygon(b, new PointF[] { earL[1], LerpPt(earL[1], earL[0], 0.32f), LerpPt(earL[1], earL[2], 0.32f) });
                g.FillPolygon(b, new PointF[] { earR[1], LerpPt(earR[1], earR[0], 0.32f), LerpPt(earR[1], earR[2], 0.32f) });
            }
            // 脸
            using (SolidBrush y = new SolidBrush(Color.FromArgb(255, 224, 74)))
                g.FillEllipse(y, cx - r, cy - r * 0.92f, r * 2f, r * 1.84f);
            using (Pen p = new Pen(COutline, 1.9f))
                g.DrawEllipse(p, cx - r, cy - r * 0.92f, r * 2f, r * 1.84f);
            // 腮红
            using (SolidBrush red = new SolidBrush(Color.FromArgb(229, 57, 53)))
            {
                g.FillEllipse(red, cx - r * 0.86f, cy + r * 0.02f, r * 0.42f, r * 0.4f);
                g.FillEllipse(red, cx + r * 0.44f, cy + r * 0.02f, r * 0.42f, r * 0.4f);
            }
            // 眼睛
            using (SolidBrush dark = new SolidBrush(COutline))
            using (SolidBrush white = new SolidBrush(Color.White))
            {
                g.FillEllipse(dark, cx - r * 0.44f, cy - r * 0.36f, r * 0.34f, r * 0.44f);
                g.FillEllipse(dark, cx + r * 0.10f, cy - r * 0.36f, r * 0.34f, r * 0.44f);
                g.FillEllipse(white, cx - r * 0.38f, cy - r * 0.28f, r * 0.13f, r * 0.15f);
                g.FillEllipse(white, cx + r * 0.16f, cy - r * 0.28f, r * 0.13f, r * 0.15f);
            }
            // 嘴巴
            using (Pen p = new Pen(COutline, 1.5f))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                g.DrawArc(p, cx - r * 0.18f, cy + r * 0.06f, r * 0.36f, r * 0.28f, 15, 150);
            }
        }

        private static PointF LerpPt(PointF a, PointF b, float t)
        {
            return new PointF(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        }

        private void DrawSummary(Graphics g)
        {
            float gap = 12f;
            float tw = (W - PadX * 2f - gap * 2f) / 3f;
            float x = PadX;
            float y = SummaryTop;

            int kb = 0, ms = 0, charging = 0, lowCount = 0, unreported = 0, cached = 0;
            DeviceReading lowest = null;
            int lowTh = S != null ? S.LowThreshold : 20;
            int critTh = S != null ? S.CriticalThreshold : 10;
            for (int i = 0; i < _readings.Count; i++)
            {
                DeviceReading d = _readings[i];
                if (d.Kind == DeviceKind.Keyboard) kb++; else ms++;
                if (!d.HasBattery) { unreported++; continue; }
                if (d.Charging) charging++;
                else if (d.IsLive || d.IsEstimated)
                {
                    if (d.Percent.Value <= lowTh) lowCount++;
                }
                if (!d.IsLive && !d.IsEstimated) cached++;
                if (lowest == null || d.Percent.Value < lowest.Percent.Value) lowest = d;
            }

            // Tile 1: 设备
            RectangleF r1 = new RectangleF(x, y, tw, SummaryH);
            DrawTile(g, r1, "已发现设备", _readings.Count + " 台", CText,
                "键盘 " + kb + " · 鼠标 " + ms, 0);

            // Tile 2: 最低电量
            RectangleF r2 = new RectangleF(x + tw + gap, y, tw, SummaryH);
            string lowVal = "--";
            Color lowColor = CText3;
            string lowSub = "暂无电量数据";
            if (lowest != null && lowest.HasBattery)
            {
                int p = lowest.Percent.Value;
                lowVal = p + "%";
                lowColor = lowest.Charging ? CTeal : (lowest.IsEstimated ? CPurple : (lowest.IsLive ? LevelColor(p) : CAmber));
                lowSub = ShortName(lowest.DisplayName) + (lowest.Charging ? " · 充电中" : (lowest.IsEstimated ? " · 估算" : (!lowest.IsLive ? " · 缓存" : "")));
            }
            DrawTile(g, r2, "最低电量", lowVal, lowColor, lowSub, 1);

            // Tile 3: 状态概览
            RectangleF r3 = new RectangleF(x + (tw + gap) * 2f, y, tw, SummaryH);
            string stVal;
            Color stColor;
            if (_readings.Count == 0) { stVal = "等待扫描"; stColor = CText3; }
            else if (charging > 0) { stVal = charging + " 台充电中"; stColor = CTeal; }
            else if (lowCount > 0) { stVal = lowCount + " 台电量偏低"; stColor = COrange; }
            else if (cached > 0) { stVal = cached + " 台显示缓存"; stColor = CAmber; }
            else if (unreported == _readings.Count) { stVal = "暂未读到电量"; stColor = CText2; }
            else { stVal = "状态良好"; stColor = CGreen; }
            string stSub = _updatedAt == DateTime.MinValue ? "尚未刷新" : ("上次更新 " + _updatedAt.ToString("HH:mm:ss"));
            DrawTile(g, r3, "状态概览", stVal, stColor, stSub, 2);
        }

        private void DrawTile(Graphics g, RectangleF r, string title, string value, Color valueColor, string sub, int kind)
        {
            using (SolidBrush sh = new SolidBrush(Color.FromArgb(26, 43, 33, 24)))
                FillRound(g, sh, new RectangleF(r.X, r.Y + 2.2f, r.Width, r.Height), 16f);
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(238, 255, 254, 248)))
                FillRound(g, bg, r, 16f);
            using (Pen bp = new Pen(Color.FromArgb(170, 226, 204, 140), 1.2f))
                StrokeRound(g, bp, r, 16f);

            DrawText(g, title, _fTileTitle, CText2, new RectangleF(r.X + 15f, r.Y + 10f, r.Width - 52f, 16f), StringAlignment.Near, StringAlignment.Center, true);

            // 右上角小图标
            float icx = r.X + r.Width - 24f, icy = r.Y + 22f;
            Color icColor = kind == 0 ? CText2 : (kind == 1 ? valueColor : valueColor);
            using (SolidBrush ib = new SolidBrush(Color.FromArgb(34, icColor)))
                g.FillEllipse(ib, icx - 12f, icy - 12f, 24f, 24f);
            using (Pen ip = new Pen(icColor, 1.6f))
            {
                ip.StartCap = LineCap.Round; ip.EndCap = LineCap.Round;
                if (kind == 0)
                {
                    // 两个小设备
                    g.DrawRoundedRect(ip, icx - 6.5f, icy - 5.5f, 11f, 7f, 2f);
                    g.DrawLine(ip, icx - 3f, icy + 3.5f, icx + 4f, icy + 3.5f);
                }
                else if (kind == 1)
                {
                    // 闪电
                    g.DrawLines(ip, new PointF[] { new PointF(icx + 1.5f, icy - 7f), new PointF(icx - 4.5f, icy + 0.8f), new PointF(icx + 0.5f, icy + 0.8f), new PointF(icx - 2f, icy + 7f) });
                }
                else
                {
                    // 状态脉搏线
                    g.DrawLines(ip, new PointF[]
                    {
                        new PointF(icx - 6.5f, icy),
                        new PointF(icx - 2.5f, icy),
                        new PointF(icx - 0.5f, icy - 4.5f),
                        new PointF(icx + 2f, icy + 4.5f),
                        new PointF(icx + 4f, icy),
                        new PointF(icx + 6.5f, icy)
                    });
                }
            }

            Font vf = (kind == 2) ? _fTileValueSm : _fTileValue;
            float vy = kind == 2 ? r.Y + 24f : r.Y + 24f;
            DrawText(g, value, vf, valueColor, new RectangleF(r.X + 15f, vy, r.Width - 28f, 28f), StringAlignment.Near, StringAlignment.Center, true);
            DrawText(g, sub, _fTileSub, CText2, new RectangleF(r.X + 15f, r.Y + 56f, r.Width - 24f, 18f), StringAlignment.Near, StringAlignment.Center, true);
        }

        private void DrawCards(Graphics g)
        {
            float x = PadX;
            float w = W - PadX * 2f;
            if (_readings.Count == 0)
            {
                RectangleF r = new RectangleF(x, CardsTop, w, EmptyH);
                using (SolidBrush sh = new SolidBrush(Color.FromArgb(24, 43, 33, 24)))
                    FillRound(g, sh, new RectangleF(r.X, r.Y + 2.2f, r.Width, r.Height), 18f);
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(235, 255, 254, 248)))
                    FillRound(g, bg, r, 18f);
                using (Pen bp = new Pen(Color.FromArgb(170, 226, 204, 140), 1.3f))
                    StrokeRound(g, bp, r, 18f);
                DrawPikaBadge(g, x + w / 2f, r.Y + 46f, 15f);
                DrawText(g, "暂未发现无线键鼠设备", _fEmptyTitle, CText, new RectangleF(r.X, r.Y + 72f, w, 24f), StringAlignment.Center, StringAlignment.Center, false);
                DrawText(g, "请确认接收器已插入或蓝牙已连接，然后点击右下角“立即刷新”", _fEmptyDesc, CText2, new RectangleF(r.X, r.Y + 98f, w, 22f), StringAlignment.Center, StringAlignment.Center, true);
                return;
            }
            int count = Math.Min(_readings.Count, 4);
            for (int i = 0; i < count; i++)
            {
                float y = CardsTop + i * (CardH + CardGap);
                DrawDeviceCard(g, _readings[i], new RectangleF(x, y, w, CardH));
            }
        }

        private void DrawDeviceCard(Graphics g, DeviceReading d, RectangleF r)
        {
            using (SolidBrush sh = new SolidBrush(Color.FromArgb(26, 43, 33, 24)))
                FillRound(g, sh, new RectangleF(r.X, r.Y + 2.4f, r.Width, r.Height), 18f);
            using (SolidBrush bg = new SolidBrush(CCream))
                FillRound(g, bg, r, 18f);
            using (Pen bp = new Pen(Color.FromArgb(190, 220, 192, 122), 1.4f))
                StrokeRound(g, bp, r, 18f);

            // 环形电量表
            float rcx = r.X + 68f;
            float rcy = r.Y + CardH / 2f;
            float radius = 38f;
            float thick = 9f;
            using (Pen bgRing = new Pen(CRingBg, thick))
                g.DrawEllipse(bgRing, rcx - radius, rcy - radius, radius * 2f, radius * 2f);

            int? pct = d.HasBattery ? d.Percent : (int?)null;
            Color ringColor = CText3;
            if (pct.HasValue)
            {
                if (d.Charging) ringColor = CTeal;
                else if (d.IsEstimated) ringColor = CPurple;
                else if (!d.IsLive) ringColor = CAmber;
                else ringColor = LevelColor(pct.Value);
                float sweep = 360f * Math.Max(0, Math.Min(100, pct.Value)) / 100f;
                if (sweep > 0.5f)
                {
                    using (Pen arc = new Pen(ringColor, thick))
                    {
                        arc.StartCap = LineCap.Round;
                        arc.EndCap = LineCap.Round;
                        if (d.IsEstimated)
                        {
                            arc.DashStyle = DashStyle.Custom;
                            arc.DashPattern = new float[] { 2.1f, 1.35f };
                            arc.DashCap = DashCap.Round;
                        }
                        g.DrawArc(arc, rcx - radius, rcy - radius, radius * 2f, radius * 2f, -90f, sweep);
                    }
                }
                // 中心百分比
                DrawText(g, pct.Value + "%", _fRing, CText, new RectangleF(rcx - 38f, rcy - 22f, 76f, 24f), StringAlignment.Center, StringAlignment.Center, false);
                string lbl;
                Color lblColor;
                if (d.Charging) { lbl = "充电中"; lblColor = CTeal; }
                else if (d.IsEstimated) { lbl = "估算"; lblColor = CPurple; }
                else if (!d.IsLive) { lbl = "缓存"; lblColor = CAmber; }
                else { lbl = "实时"; lblColor = CGreen; }
                DrawText(g, lbl, _fRingLabel, lblColor, new RectangleF(rcx - 36f, rcy + 5f, 72f, 16f), StringAlignment.Center, StringAlignment.Center, false);
            }
            else
            {
                DrawText(g, "—", _fRingUnknown, CText3, new RectangleF(rcx - 38f, rcy - 22f, 76f, 24f), StringAlignment.Center, StringAlignment.Center, false);
                DrawText(g, "未上报", _fRingLabel, CAmber, new RectangleF(rcx - 36f, rcy + 5f, 72f, 16f), StringAlignment.Center, StringAlignment.Center, false);
            }

            // 设备图标块
            float infoX = r.X + 130f;
            RectangleF iconRect = new RectangleF(infoX, r.Y + 18f, 42f, 42f);
            using (SolidBrush ib = new SolidBrush(Color.FromArgb(255, 244, 206)))
                FillRound(g, ib, iconRect, 13f);
            using (Pen ip = new Pen(Color.FromArgb(190, 232, 209, 154), 1.2f))
                StrokeRound(g, ip, iconRect, 13f);
            DrawDeviceIcon(g, d.Kind, iconRect);

            // 状态胶囊
            string statusText;
            Color statusColor;
            GetStatus(d, out statusText, out statusColor);
            float spW = Math.Max(46f, Measure(g, statusText, _fChip) + 18f);
            RectangleF statusRect = new RectangleF(r.Right - 18f - spW, r.Y + 20f, spW, 22f);
            using (SolidBrush sb = new SolidBrush(Color.FromArgb(38, statusColor)))
                FillRound(g, sb, statusRect, 11f);
            using (Pen sPen = new Pen(Color.FromArgb(95, statusColor), 1f))
                StrokeRound(g, sPen, statusRect, 11f);
            DrawText(g, statusText, _fChip, statusColor, new RectangleF(statusRect.X, statusRect.Y, statusRect.Width, statusRect.Height), StringAlignment.Center, StringAlignment.Center, false);

            // 名称
            float nameX = infoX + 54f;
            float nameW = statusRect.X - nameX - 8f;
            DrawText(g, d.DisplayName, _fCardName, CText, new RectangleF(nameX, r.Y + 14f, Math.Max(40f, nameW), 28f), StringAlignment.Near, StringAlignment.Center, true);

            // 属性胶囊：类型、连接方式、在线状态
            float chipX = nameX;
            float chipY = r.Y + 46f;
            chipX += DrawChip(g, chipX, chipY, d.Kind == DeviceKind.Keyboard ? "键盘" : "鼠标", CText2, Color.FromArgb(60, 107, 85, 53)) + 6f;
            chipX += DrawChip(g, chipX, chipY, string.IsNullOrEmpty(d.Transport) ? "未知连接" : d.Transport, CText2, Color.FromArgb(60, 107, 85, 53)) + 6f;
            if (d.Connected)
                DrawChipWithDot(g, chipX, chipY, "已连接", CGreen, Color.FromArgb(32, CGreen));
            else
                DrawChipWithDot(g, chipX, chipY, "离线", CText3, Color.FromArgb(38, 107, 85, 53));

            // 分隔线
            using (Pen line = new Pen(Color.FromArgb(230, 239, 226, 190), 1f))
                g.DrawLine(line, infoX, r.Y + 76f, r.Right - 18f, r.Y + 76f);

            // 数据来源 / 更新时间
            DrawText(g, "数据来源", _fLabel, CText3, new RectangleF(infoX, r.Y + 81f, 160f, 14f), StringAlignment.Near, StringAlignment.Center, false);
            DrawText(g, d.SourceLabel, _fValue, CText, new RectangleF(infoX, r.Y + 94f, 230f, 17f), StringAlignment.Near, StringAlignment.Center, true);

            float col2 = infoX + 236f;
            DrawText(g, "更新时间", _fLabel, CText3, new RectangleF(col2, r.Y + 81f, 120f, 14f), StringAlignment.Near, StringAlignment.Center, false);
            string timeText = "—";
            if (d.UpdatedAt.HasValue)
            {
                DateTime t = d.UpdatedAt.Value;
                timeText = (t.Date == DateTime.Today) ? t.ToString("HH:mm:ss") : t.ToString("MM-dd HH:mm");
            }
            DrawText(g, timeText, _fValue, CText, new RectangleF(col2, r.Y + 94f, 160f, 17f), StringAlignment.Near, StringAlignment.Center, true);

            // 底部说明行
            string note;
            Color noteColor = CText2;
            if (!d.HasBattery)
            {
                note = "当前连接方式未上报电量；右键桌宠选「充满电了，开始估算」或切到 2.4G";
                noteColor = CAmber;
            }
            else if (d.IsEstimated)
            {
                double usedH = Math.Max(0.0, d.EstimateUsedSeconds / 3600.0);
                int fullH = d.EstimateFullHours > 0 ? d.EstimateFullHours : 100;
                note = Fmt("活跃使用 {0:0.0}h / 满电 {1}h · 按活跃时长扣减，仅供参考", usedH, fullH);
                noteColor = CPurple;
            }
            else if (d.Charging)
            {
                note = "正在充电，电量持续回升中";
                noteColor = CTeal;
            }
            else if (!d.IsLive)
            {
                note = "设备离线或休眠中，显示上次缓存读数";
                noteColor = CAmber;
            }
            else
            {
                note = "本次读数为设备实时上报";
                noteColor = CText2;
            }
            DrawText(g, note, _fNote, noteColor, new RectangleF(infoX, r.Y + 114f, r.Right - 18f - infoX, 18f), StringAlignment.Near, StringAlignment.Center, true);
        }

        private void GetStatus(DeviceReading d, out string text, out Color color)
        {
            int low = S != null ? S.LowThreshold : 20;
            int crit = S != null ? S.CriticalThreshold : 10;
            if (!d.HasBattery) { text = "未上报"; color = CAmber; return; }
            if (d.Charging) { text = "充电中"; color = CTeal; return; }
            if (d.IsEstimated) { text = "估算"; color = CPurple; return; }
            if (!d.IsLive) { text = "缓存"; color = CAmber; return; }
            int p = d.Percent.Value;
            if (p <= crit) { text = "告急"; color = CRed; }
            else if (p <= low) { text = "偏低"; color = COrange; }
            else if (p <= 50) { text = "中等"; color = CAmber; }
            else { text = "充足"; color = CGreen; }
        }

        private float DrawChip(Graphics g, float x, float y, string text, Color textColor, Color bgColor)
        {
            float w = Measure(g, text, _fChip) + 16f;
            RectangleF r = new RectangleF(x, y, w, 20f);
            using (SolidBrush b = new SolidBrush(bgColor))
                FillRound(g, b, r, 10f);
            DrawText(g, text, _fChip, textColor, new RectangleF(x, y, w, 20f), StringAlignment.Center, StringAlignment.Center, false);
            return w;
        }

        private float DrawChipWithDot(Graphics g, float x, float y, string text, Color dotColor, Color bgColor)
        {
            float w = Measure(g, text, _fChip) + 28f;
            RectangleF r = new RectangleF(x, y, w, 20f);
            using (SolidBrush b = new SolidBrush(bgColor))
                FillRound(g, b, r, 10f);
            using (SolidBrush db = new SolidBrush(dotColor))
                g.FillEllipse(db, x + 8f, y + 7f, 6f, 6f);
            DrawText(g, text, _fChip, dotColor == CText3 ? CText2 : dotColor, new RectangleF(x + 17f, y, w - 20f, 20f), StringAlignment.Near, StringAlignment.Center, false);
            return w;
        }

        private void DrawDeviceIcon(Graphics g, DeviceKind kind, RectangleF box)
        {
            float cx = box.X + box.Width / 2f;
            float cy = box.Y + box.Height / 2f;
            using (Pen p = new Pen(COutline, 1.8f))
            {
                p.LineJoin = LineJoin.Round;
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                if (kind == DeviceKind.Keyboard)
                {
                    RectangleF kb = new RectangleF(cx - 13.5f, cy - 8f, 27f, 16f);
                    g.DrawRoundedRect(p, kb.X, kb.Y, kb.Width, kb.Height, 4f);
                    using (SolidBrush d = new SolidBrush(COutline))
                    {
                        for (int row = 0; row < 2; row++)
                        {
                            for (int col = 0; col < 5; col++)
                            {
                                if (row == 1 && (col == 0 || col == 4)) continue;
                                g.FillEllipse(d, kb.X + 4.5f + col * 4.1f, kb.Y + 4.2f + row * 3.8f, 1.9f, 1.9f);
                            }
                        }
                        g.FillRectangle(d, cx - 4.2f, kb.Y + 11.4f, 8.4f, 1.7f);
                    }
                }
                else
                {
                    g.DrawRoundedRect(p, cx - 7f, cy - 11f, 14f, 22f, 6.5f);
                    g.DrawLine(p, cx, cy - 10f, cx, cy - 3.5f);
                    g.DrawLine(p, cx - 2.7f, cy - 0.8f, cx + 2.7f, cy - 0.8f);
                }
            }
        }

        private void DrawFooter(Graphics g)
        {
            float x = PadX;
            float y = _footerTop;

            // 左侧状态文字
            float textX = x;
            if (_refreshing)
            {
                DrawSpinner(g, x + 7f, y + 19f, 6f, CAccent);
                textX = x + 20f;
                DrawText(g, "正在刷新设备电量…", _fFooter, CAccent, new RectangleF(textX, y + 9f, 300f, 20f), StringAlignment.Near, StringAlignment.Center, false);
            }
            else
            {
                string line1 = "每 " + (S != null ? S.RefreshSeconds : 15) + " 秒自动刷新";
                if (_updatedAt != DateTime.MinValue) line1 += " · 上次更新 " + _updatedAt.ToString("HH:mm:ss");
                DrawText(g, line1, _fFooter, CText2, new RectangleF(textX, y + 9f, 360f, 20f), StringAlignment.Near, StringAlignment.Center, false);
            }
            string line2 = "低电量提醒 " + (S != null ? S.LowThreshold : 20) + "% · 告急 " + (S != null ? S.CriticalThreshold : 10) + "% · ESC 关闭";
            DrawText(g, line2, _fFooterSub, CText3, new RectangleF(x, y + 30f, 380f, 18f), StringAlignment.Near, StringAlignment.Center, false);

            // 关闭按钮
            float btnH = 34f;
            float btnY = y + 13f;
            float closeW = 76f;
            RectangleF closeRect = new RectangleF(W - PadX - closeW, btnY, closeW, btnH);
            bool closeHover = _hoverId == "close-btn";
            using (SolidBrush cb = new SolidBrush(closeHover ? Color.FromArgb(255, 236, 220) : Color.FromArgb(120, 255, 254, 248)))
                FillRound(g, cb, closeRect, 12f);
            using (Pen cp = new Pen(Color.FromArgb(closeHover ? 200 : 130, 43, 33, 24), 1.3f))
                StrokeRound(g, cp, closeRect, 12f);
            DrawText(g, "关闭", _fButton, CText2, closeRect, StringAlignment.Center, StringAlignment.Center, false);
            AddHit("close-btn", closeRect);

            // 刷新按钮
            float refreshW = 122f;
            RectangleF refRect = new RectangleF(closeRect.X - 10f - refreshW, btnY, refreshW, btnH);
            bool refHover = _hoverId == "refresh" && !_refreshing;
            if (!_refreshing)
            {
                using (LinearGradientBrush rb = new LinearGradientBrush(
                    new PointF(refRect.X, refRect.Y), new PointF(refRect.X, refRect.Bottom),
                    refHover ? Color.FromArgb(255, 232, 110) : Color.FromArgb(255, 222, 88),
                    refHover ? Color.FromArgb(255, 211, 54) : Color.FromArgb(255, 196, 30)))
                    FillRound(g, rb, refRect, 12f);
                using (Pen rp = new Pen(COutline, 1.8f))
                    StrokeRound(g, rp, refRect, 12f);
                // 刷新图标
                using (Pen ip = new Pen(COutline, 2f))
                {
                    ip.StartCap = LineCap.Round; ip.EndCap = LineCap.Round;
                    float icx = refRect.X + 24f, icy = refRect.Y + refRect.Height / 2f;
                    g.DrawArc(ip, icx - 6f, icy - 6f, 12f, 12f, 30, 270);
                    g.DrawLines(ip, new PointF[] { new PointF(icx + 1f, icy - 8.3f), new PointF(icx + 6.3f, icy - 6.2f), new PointF(icx + 3.2f, icy - 1.2f) });
                }
                DrawText(g, "立即刷新", _fButton, CText, new RectangleF(refRect.X + 36f, refRect.Y, refreshW - 44f, btnH), StringAlignment.Center, StringAlignment.Center, false);
            }
            else
            {
                using (SolidBrush rb = new SolidBrush(Color.FromArgb(200, 240, 226, 190)))
                    FillRound(g, rb, refRect, 12f);
                using (Pen rp = new Pen(Color.FromArgb(140, 160, 138, 96), 1.3f))
                    StrokeRound(g, rp, refRect, 12f);
                DrawSpinner(g, refRect.X + 24f, refRect.Y + btnH / 2f, 6f, CText2);
                DrawText(g, "刷新中…", _fButton, CText2, new RectangleF(refRect.X + 36f, refRect.Y, refreshW - 44f, btnH), StringAlignment.Center, StringAlignment.Center, false);
            }
            AddHit("refresh", refRect);
        }

        // ==================================================================
        // 鼠标交互
        // ==================================================================
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            PointF lp = new PointF(e.X / K, e.Y / K);
            string hit = FindHit(lp);
            if (hit == "close" || hit == "close-btn")
            {
                Hide();
                return;
            }
            if (hit == "refresh")
            {
                if (!_refreshing && _app != null) _app.RefreshFromDashboard();
                return;
            }
            _dragging = true;
            _dragMoved = false;
            _dragStartScreen = Cursor.Position;
            _dragStartForm = Location;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging && e.Button == MouseButtons.Left)
            {
                Point cur = Cursor.Position;
                int dx = cur.X - _dragStartScreen.X;
                int dy = cur.Y - _dragStartScreen.Y;
                if (!_dragMoved && (Math.Abs(dx) > 3 || Math.Abs(dy) > 3)) _dragMoved = true;
                if (_dragMoved)
                {
                    Point np = new Point(_dragStartForm.X + dx, _dragStartForm.Y + dy);
                    Rectangle wa = Screen.FromControl(this).WorkingArea;
                    np.X = Math.Max(wa.Left - 40, Math.Min(wa.Right - Width + 40, np.X));
                    np.Y = Math.Max(wa.Top, Math.Min(wa.Bottom - 40, np.Y));
                    Location = np;
                }
                return;
            }
            PointF lp = new PointF(e.X / K, e.Y / K);
            string hover = FindHit(lp);
            if (hover != _hoverId)
            {
                _hoverId = hover;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left && _dragging)
            {
                _dragging = false;
                _dragMoved = false;
                Capture = false;
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverId != null && !_dragging)
            {
                _hoverId = null;
                Invalidate();
            }
        }
    }

    internal static class GraphicsExt
    {
        public static void DrawRoundedRect(this Graphics g, Pen pen, float x, float y, float w, float h, float radius)
        {
            using (GraphicsPath p = TrayIconFactory.RoundRect(new RectangleF(x, y, w, h), radius))
                g.DrawPath(pen, p);
        }
    }
}
