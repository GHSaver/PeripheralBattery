using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace PeripheralBattery
{
    public class MainForm : Form
    {
        private enum UiPage { Main, Settings, Help }

        private class HitTarget
        {
            public RectangleF Rect;
            public string Id;
            public int Arg;
        }

        private class HelpSection
        {
            public string Title;
            public string Body;
            public float TitleH;
            public float BodyH;
        }

        // ---------- 逻辑尺寸（96 DPI 基准） ----------
        private const float W = 408f;
        private const float EarH = 26f; // 顶部皮卡丘耳朵区域高度
        private const float HeaderH = 62f;
        private const float BodyTop = 72f;
        private const float CardX = 16f;
        private const float CardW = W - 32f;
        private const float CardH = 110f;
        private const float CardAltH = 140f; // 未上报电量的校准卡片 / 估算电量卡片
        private const float CardGap = 10f;
        private const float EmptyH = 160f;
        private const float HelpW = W - 40f;

        // ---------- 皮卡丘配色 ----------
        private static readonly Color Bg1 = Color.FromArgb(255, 230, 92);
        private static readonly Color Bg2 = Color.FromArgb(255, 199, 35);
        private static readonly Color Card1 = Color.FromArgb(255, 253, 244);
        private static readonly Color Card2 = Color.FromArgb(255, 247, 219);
        private static readonly Color CardBorder = Color.FromArgb(43, 33, 24);
        private static readonly Color CardBorderHover = Color.FromArgb(198, 40, 40);
        private static readonly Color TextPrimary = Color.FromArgb(43, 33, 24);
        private static readonly Color TextSecondary = Color.FromArgb(107, 85, 53);
        private static readonly Color TextMuted = Color.FromArgb(126, 100, 62);
        private static readonly Color Accent = Color.FromArgb(198, 40, 40);
        private static readonly Color AccentLight = Color.FromArgb(179, 38, 30);
        private static readonly Color AccentBlue = Color.FromArgb(37, 99, 235);
        private static readonly Color Success = Color.FromArgb(31, 143, 84);
        private static readonly Color EstimateAccent = Color.FromArgb(180, 83, 9);
        private static readonly Color DividerColor = Color.FromArgb(46, 43, 33, 24);
        private static readonly Color PikaRed = Color.FromArgb(229, 57, 53);
        private static readonly Color PikaRedDark = Color.FromArgb(198, 40, 40);
        private static readonly Color PikaCardHover1 = Color.FromArgb(255, 251, 228);
        private static readonly Color PikaCardHover2 = Color.FromArgb(255, 241, 194);
        private static readonly Color ChargeColor = Color.FromArgb(37, 99, 235);

        private static Color LevelColorForCard(int pct)
        {
            if (pct <= 10) return Color.FromArgb(220, 38, 38);
            if (pct <= 20) return Color.FromArgb(217, 119, 6);
            if (pct <= 50) return Color.FromArgb(180, 110, 0);
            return Color.FromArgb(21, 139, 83);
        }

        private readonly AppController _app;
        private AppSettings S { get { return _app.Settings; } }

        private readonly List<HitTarget> _hits = new List<HitTarget>();
        private HitTarget _hover;
        private HitTarget _pressed;
        private bool _dragging;
        private bool _dragMoved;
        private Point _dragStartScreen;
        private Point _dragStartForm;
        private bool _inRelayout;

        private UiPage _page = UiPage.Main;
        private UiPage _helpReturn = UiPage.Main;
        private List<DeviceReading> _readings = new List<DeviceReading>();
        private DateTime _finishedAt = DateTime.MinValue;
        private bool _refreshing;
        private int _spinAngle;
        private Timer _spinTimer;
        private readonly List<HelpSection> _helpSections = new List<HelpSection>();

        private Font _fTitle, _fSubtitle, _fCardName, _fPercent, _fSub, _fSmall, _fBadge;
        private Font _fHelpTitle, _fHelpBody, _fItemTitle, _fItemDesc, _fButton, _fFooter;
        private Font _fLink, _fSeg, _fSegBold, _fEmptyTitle, _fEmptyDesc;

        private static readonly string[,] HelpContent = new string[,]
        {
            {
                "已支持的设备",
                "蓝牙低功耗键鼠（Windows 标准电量服务），以及罗技 HID++、雷蛇、赛睿、海盗船、HyperX、Glorious、狼途（YJX 芯片）和迈从、ATK/VXE/VGN、达尔优、狼蛛等常见 2.4G 接收器协议。"
            },
            {
                "为什么显示“未上报”",
                "少数设备只在特定连接方式下上报电量。例如狼途 M8 的蓝牙模式没有向 Windows 提供标准电量服务，也没有公开的电量查询通道；切换到 2.4G 接收器模式后即可直接读取。软件不会把猜测当成实测数据，所以先如实显示“未上报”。"
            },
            {
                "蓝牙设备：按使用时长估算",
                "对未上报电量的蓝牙键鼠，充满电后点击卡片上的“充满电了，开始估算”，软件会记录校准时间，并按鼠标活跃使用时长扣减电量，在卡片上以“估算”标注。它只是参考值，实际耗电受回报率、灯光和休眠影响；每次充满电后重新点“重新校准”即可恢复 100%。"
            },
            {
                "可以怎么做",
                "如果设备支持 2.4G 接收器，切换到 2.4G 模式后点击刷新，软件会直接读取真实电量与充电状态；蓝牙模式则使用上面的估算功能。迈从 K980 在蓝牙模式下可直接读取。"
            },
            {
                "读数说明",
                "实时：本次直接从设备读取。缓存：设备离线或休眠时显示系统记录的上次电量，可能已经变化。估算：按活跃使用时长推算，不是设备读数。低电量提醒对实时读数和估算读数生效。"
            }
        };

        public MainForm(AppController app)
        {
            _app = app;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            KeyPreview = true;
            Text = "外设电量";
            BackColor = Bg1;
            AutoScaleMode = AutoScaleMode.None;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            InitFonts();
            BuildHelpSections();

            _spinTimer = new Timer();
            _spinTimer.Interval = 35;
            _spinTimer.Tick += delegate
            {
                if (!_refreshing) { _spinTimer.Stop(); return; }
                _spinAngle = (_spinAngle + 24) % 360;
                Invalidate();
            };

            Relayout();
            PlaceInitialWindow();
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

        private static bool DebugLog
        {
            get
            {
                if (Environment.GetEnvironmentVariable("PB_DEBUG") == "1") return true;
                try { return System.IO.File.Exists(System.IO.Path.Combine(Application.StartupPath, "debug.flag")); }
                catch { return false; }
            }
        }
        private void Dbg(string msg) { if (DebugLog) AppLog.Write("[dbg] " + msg); }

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
            _fTitle = new Font(fam, 13.5f, FontStyle.Bold, GraphicsUnit.Point);
            _fSubtitle = new Font(fam, 8.4f, FontStyle.Regular, GraphicsUnit.Point);
            _fCardName = new Font(fam, 11.8f, FontStyle.Bold, GraphicsUnit.Point);
            _fPercent = new Font(fam, 21f, FontStyle.Bold, GraphicsUnit.Point);
            _fSub = new Font(fam, 8.3f, FontStyle.Regular, GraphicsUnit.Point);
            _fSmall = new Font(fam, 8.2f, FontStyle.Regular, GraphicsUnit.Point);
            _fBadge = new Font(fam, 9f, FontStyle.Bold, GraphicsUnit.Point);
            _fHelpTitle = new Font(fam, 10.2f, FontStyle.Bold, GraphicsUnit.Point);
            _fHelpBody = new Font(fam, 9.1f, FontStyle.Regular, GraphicsUnit.Point);
            _fItemTitle = new Font(fam, 10.2f, FontStyle.Regular, GraphicsUnit.Point);
            _fItemDesc = new Font(fam, 8.1f, FontStyle.Regular, GraphicsUnit.Point);
            _fButton = new Font(fam, 10.2f, FontStyle.Bold, GraphicsUnit.Point);
            _fFooter = new Font(fam, 8.1f, FontStyle.Regular, GraphicsUnit.Point);
            _fLink = new Font(fam, 9.2f, FontStyle.Bold, GraphicsUnit.Point);
            _fSeg = new Font(fam, 8.7f, FontStyle.Regular, GraphicsUnit.Point);
            _fSegBold = new Font(fam, 8.7f, FontStyle.Bold, GraphicsUnit.Point);
            _fEmptyTitle = new Font(fam, 11.8f, FontStyle.Bold, GraphicsUnit.Point);
            _fEmptyDesc = new Font(fam, 8.7f, FontStyle.Regular, GraphicsUnit.Point);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_spinTimer != null) { _spinTimer.Stop(); _spinTimer.Dispose(); _spinTimer = null; }
                Font[] fonts = new Font[] { _fTitle, _fSubtitle, _fCardName, _fPercent, _fSub, _fSmall, _fBadge,
                    _fHelpTitle, _fHelpBody, _fItemTitle, _fItemDesc, _fButton, _fFooter, _fLink, _fSeg, _fSegBold,
                    _fEmptyTitle, _fEmptyDesc };
                for (int i = 0; i < fonts.Length; i++) { try { if (fonts[i] != null) fonts[i].Dispose(); } catch { } }
            }
            base.Dispose(disposing);
        }

        // ==================================================================
        // 对外接口
        // ==================================================================
        public void SetRefreshing(bool refreshing)
        {
            if (_refreshing == refreshing) return;
            _refreshing = refreshing;
            if (_refreshing)
            {
                _spinAngle = 0;
                if (_spinTimer != null) _spinTimer.Start();
            }
            else
            {
                if (_spinTimer != null) _spinTimer.Stop();
            }
            Invalidate();
        }

        public void SetReadings(List<DeviceReading> readings, DateTime finishedAt)
        {
            _readings = readings ?? new List<DeviceReading>();
            _finishedAt = finishedAt;
            _refreshing = false;
            _spinAngle = 0;
            if (_spinTimer != null) _spinTimer.Stop();
            _hover = null;
            Cursor = Cursors.Default;
            Relayout();
            Invalidate();
        }

        public void NotifyExternalSettingsChanged()
        {
            Relayout();
            Invalidate();
        }

        public void ShowHelpPage()
        {
            if (_page == UiPage.Help)
            {
                if (_helpReturn == UiPage.Main) return;
            }
            else
            {
                _helpReturn = _page;
            }
            _page = UiPage.Help;
            _hover = null;
            _pressed = null;
            Relayout();
            Invalidate();
        }

        // ==================================================================
        // 布局与窗口位置
        // ==================================================================
        private void PlaceInitialWindow()
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Dbg("PlaceInitial before: wa=" + wa + " W=" + Width + " H=" + Height + " Loc=" + Location + " Dpi=" + DeviceDpi + " K=" + K + " bounds=" + Bounds + " client=" + ClientSize);
            int margin = Pxi(14);
            int x, y;
            if (S.WindowX == int.MinValue || S.WindowY == int.MinValue)
            {
                x = wa.Right - Width - margin;
                y = wa.Bottom - Height - margin;
            }
            else
            {
                x = S.WindowX;
                y = S.WindowY;
            }
            Location = ClampLocation(x, y);
            Dbg("PlaceInitial after: x=" + x + " y=" + y + " Loc=" + Location + " Bounds=" + Bounds + " W=" + Width + " H=" + Height);
        }

        private Point ClampLocation(int x, int y)
        {
            Rectangle wa = Screen.FromPoint(new Point(x + Width / 2, y + Height / 2)).WorkingArea;
            int margin = Pxi(12f);
            int maxX = wa.Right - Width - margin;
            int maxY = wa.Bottom - Height - margin;
            if (maxX < wa.Left) maxX = wa.Left;
            if (maxY < wa.Top) maxY = wa.Top;
            if (x < wa.Left + margin) x = wa.Left + margin;
            if (x > maxX) x = maxX;
            if (y < wa.Top + margin) y = wa.Top + margin;
            if (y > maxY) y = maxY;
            return new Point(x, y);
        }

        private void ClampToScreen()
        {
            if (Width <= 0 || Height <= 0) return;
            Point p = ClampLocation(Left, Top);
            if (p != Location) Location = p;
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) ClampToScreen();
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            Relayout();
        }

        private PointF[] EarPoints(bool left)
        {
            if (left)
            {
                return new PointF[]
                {
                    new PointF(Px(30f), Px(EarH + 4f)),
                    new PointF(Px(48f), Px(2.5f)),
                    new PointF(Px(88f), Px(EarH + 4f))
                };
            }
            return new PointF[]
            {
                new PointF(Px(W - 88f), Px(EarH + 4f)),
                new PointF(Px(W - 48f), Px(2.5f)),
                new PointF(Px(W - 30f), Px(EarH + 4f))
            };
        }

        private void UpdateRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            float earPx = Px(EarH);
            using (GraphicsPath body = TrayIconFactory.RoundRect(new RectangleF(0, earPx, Width, Height - earPx), Px(18f)))
            {
                Region reg = new Region(body);
                using (GraphicsPath eL = new GraphicsPath())
                using (GraphicsPath eR = new GraphicsPath())
                {
                    eL.AddPolygon(EarPoints(true));
                    eR.AddPolygon(EarPoints(false));
                    reg.Union(eL);
                    reg.Union(eR);
                }
                Region old = Region;
                Region = reg;
                if (old != null) old.Dispose();
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateRegion();
        }

        private void Relayout()
        {
            if (_inRelayout) return;
            _inRelayout = true;
            try
            {
                float logicalH;
                if (_page == UiPage.Main) logicalH = ComputeMainHeight();
                else if (_page == UiPage.Settings) logicalH = ComputeSettingsHeight();
                else logicalH = ComputeHelpHeight();

                int w = Pxi(W);
                int h = Math.Max(1, Pxi(logicalH));
                Dbg("Relayout page=" + _page + " logicalH=" + logicalH + " target=" + w + "x" + h + " curClient=" + ClientSize + " bounds=" + Bounds + " dpi=" + DeviceDpi + " K=" + K + " wa=" + Screen.PrimaryScreen.WorkingArea);
                if (ClientSize.Width != w || ClientSize.Height != h)
                {
                    int oldRight = Right;
                    int oldBottom = Bottom;
                    bool wasVisible = Visible;
                    ClientSize = new Size(w, h);
                    if (wasVisible)
                    {
                        // 高度变化时保持右下角锚定，避免在设置页/主面板之间切换时窗口漂移
                        Location = new Point(oldRight - Width, oldBottom - Height);
                    }
                    UpdateRegion();
                    ClampToScreen();
                    Dbg("Relayout resized: client=" + ClientSize + " bounds=" + Bounds + " loc=" + Location);
                }
            }
            finally
            {
                _inRelayout = false;
            }
            Invalidate();
        }

        private float ComputeMainHeight()
        {
            float y = BodyTop;
            if (_readings.Count == 0) y += EmptyH;
            else
            {
                for (int i = 0; i < _readings.Count; i++)
                    y += CardHeightFor(_readings[i]) + CardGap;
                y -= CardGap;
            }
            return EarH + y + 10f + 20f + 10f;
        }

        private static float CardHeightFor(DeviceReading d)
        {
            if (d != null && d.HasBattery && !d.IsEstimated) return CardH;
            return CardAltH;
        }

        private float ComputeSettingsHeight()
        {
            // 耳朵 26 + 72 + 6*52 + 42 + 40 + 16 = 508
            return EarH + BodyTop + 6f * 52f + 42f + 40f + 16f;
        }

        private void BuildHelpSections()
        {
            _helpSections.Clear();
            using (Bitmap bmp = new Bitmap(8, 8))
            using (Graphics g = Graphics.FromImage(bmp))
            using (StringFormat sf = new StringFormat())
            {
                sf.Trimming = StringTrimming.None;
                for (int i = 0; i < HelpContent.GetLength(0); i++)
                {
                    HelpSection sec = new HelpSection();
                    sec.Title = HelpContent[i, 0];
                    sec.Body = HelpContent[i, 1];
                    sec.TitleH = g.MeasureString(sec.Title, _fHelpTitle, new SizeF(HelpW, 3000f), sf).Height + 1f;
                    sec.BodyH = g.MeasureString(sec.Body, _fHelpBody, new SizeF(HelpW, 3000f), sf).Height + 3f;
                    _helpSections.Add(sec);
                }
            }
        }

        private float ComputeHelpHeight()
        {
            float y = BodyTop;
            for (int i = 0; i < _helpSections.Count; i++)
            {
                HelpSection s = _helpSections[i];
                y += s.TitleH + 2f + s.BodyH + 12f;
            }
            y += 2f;
            y += 40f + 16f;
            return EarH + y;
        }

        // ==================================================================
        // 绘制入口
        // ==================================================================
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            using (LinearGradientBrush bg = new LinearGradientBrush(
                new PointF(0, 0), new PointF(Width, Height), Bg1, Bg2))
            {
                g.FillRectangle(bg, 0, 0, Width, Height);
            }

            // 内容整体下移 EarH，让顶部留出皮卡丘耳朵
            GraphicsState state = g.Save();
            g.TranslateTransform(0, Px(EarH));
            PaintGlow(g);

            _hits.Clear();
            PaintHeader(g);

            if (_page == UiPage.Main) PaintMain(g);
            else if (_page == UiPage.Settings) PaintSettings(g);
            else PaintHelp(g);
            g.Restore(state);

            // 身体轮廓
            using (GraphicsPath border = TrayIconFactory.RoundRect(
                new RectangleF(Px(1.4f), Px(EarH + 1.4f), Width - Px(2.8f), Height - Px(EarH + 2.8f)), Px(18f)))
            using (Pen pen = new Pen(CardBorder, Px(2.2f)))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawPath(pen, border);
            }

            // 顶部耳朵（覆盖身体描边连接处，融入背景渐变）
            DrawPikachuEars(g);
        }

        private void DrawPikachuEars(Graphics g)
        {
            using (LinearGradientBrush bg = new LinearGradientBrush(new PointF(0, 0), new PointF(Width, Height), Bg1, Bg2))
            using (SolidBrush black = new SolidBrush(CardBorder))
            using (Pen outline = new Pen(CardBorder, Px(2.2f)))
            {
                outline.LineJoin = LineJoin.Round;
                outline.StartCap = LineCap.Round;
                outline.EndCap = LineCap.Round;
                for (int side = 0; side < 2; side++)
                {
                    PointF[] pts = EarPoints(side == 0);
                    PointF baseL = pts[0], tip = pts[1], baseR = pts[2];
                    g.FillPolygon(bg, pts);
                    // 黑色耳尖
                    PointF t1 = new PointF(tip.X + (baseL.X - tip.X) * 0.34f, tip.Y + (baseL.Y - tip.Y) * 0.34f);
                    PointF t2 = new PointF(tip.X + (baseR.X - tip.X) * 0.34f, tip.Y + (baseR.Y - tip.Y) * 0.34f);
                    g.FillPolygon(black, new PointF[] { tip, t1, t2 });
                    // 只描耳侧与耳尖，不描底边，使耳朵与身体连成一体
                    using (GraphicsPath ep = new GraphicsPath())
                    {
                        ep.AddLines(new PointF[] { baseL, tip, baseR });
                        g.DrawPath(outline, ep);
                    }
                }
            }
        }

        private void PaintGlow(Graphics g)
        {
            // 右上角奶白柔光
            RectangleF r = new RectangleF(Px(W - 240f), -Px(120f), Px(320f), Px(240f));
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddEllipse(r);
                using (PathGradientBrush pgb = new PathGradientBrush(gp))
                {
                    pgb.CenterPoint = new PointF(Px(W - 84f), Px(6f));
                    pgb.CenterColor = Color.FromArgb(86, 255, 252, 230);
                    pgb.SurroundColors = new Color[] { Color.FromArgb(0, 255, 252, 230) };
                    g.FillPath(pgb, gp);
                }
            }
            // 左下角淡红晕（脸颊感）
            RectangleF r2 = new RectangleF(-Px(60f), Px(Height - Px(110f)), Px(190f), Px(180f));
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddEllipse(r2);
                using (PathGradientBrush pgb = new PathGradientBrush(gp))
                {
                    pgb.CenterPoint = new PointF(0f, Px(Height - 12f));
                    pgb.CenterColor = Color.FromArgb(34, 229, 57, 53);
                    pgb.SurroundColors = new Color[] { Color.FromArgb(0, 229, 57, 53) };
                    g.FillPath(pgb, gp);
                }
            }
            // 背景里的淡色闪电尾巴
            DrawBolt(g, Px(238f), Px(27f), Px(19f), Color.FromArgb(120, 255, 250, 210), Color.FromArgb(120, 138, 100, 24));
        }

        // 皮卡丘闪电尾巴造型（细长折线闪电）
        private static void DrawBolt(Graphics g, float cx, float cy, float s, Color fill, Color outline)
        {
            PointF[] pts = new PointF[]
            {
                new PointF(cx + s * 0.05f, cy - s * 0.95f),
                new PointF(cx - s * 0.45f, cy + s * 0.05f),
                new PointF(cx - s * 0.05f, cy + s * 0.05f),
                new PointF(cx - s * 0.28f, cy + s * 0.95f),
                new PointF(cx + s * 0.48f, cy - s * 0.18f),
                new PointF(cx + s * 0.08f, cy - s * 0.18f)
            };
            using (SolidBrush b = new SolidBrush(fill))
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddPolygon(pts);
                g.FillPath(b, p);
                if (outline.A > 0)
                {
                    using (Pen pen = new Pen(outline, Math.Max(1f, s * 0.09f)))
                    {
                        pen.LineJoin = LineJoin.Round;
                        g.DrawPath(pen, p);
                    }
                }
            }
        }

        // 皮卡丘头像 logo：红色圆角底 + 黄色耳朵/脸 + 红脸颊
        private void DrawPikachuLogo(Graphics g, float x, float y, float s, float h)
        {
            float u = s / 38f; // 随 DPI 缩放
            RectangleF tile = new RectangleF(x, y, s, h);
            FillRoundGradient(g, tile, 12f, Color.FromArgb(255, 107, 102), Color.FromArgb(211, 47, 47), 90f);
            StrokeRound(g, tile, 12f, CardBorder, 1.6f);

            float cx = x + s * 0.5f;
            float headCy = y + h * 0.57f;

            // 左耳
            PointF[] earL = new PointF[]
            {
                new PointF(cx - 9.5f * u, headCy - 3.5f * u),
                new PointF(cx - 12.5f * u, y + 3.5f * u),
                new PointF(cx - 2.0f * u, headCy - 8.5f * u)
            };
            PointF[] tipL = new PointF[]
            {
                new PointF(cx - 12.5f * u, y + 3.5f * u),
                new PointF(cx - 11.0f * u, y + 8.2f * u),
                new PointF(cx - 7.6f * u, y + 6.8f * u)
            };
            // 右耳
            PointF[] earR = new PointF[]
            {
                new PointF(cx + 9.5f * u, headCy - 3.5f * u),
                new PointF(cx + 12.5f * u, y + 3.5f * u),
                new PointF(cx + 2.0f * u, headCy - 8.5f * u)
            };
            PointF[] tipR = new PointF[]
            {
                new PointF(cx + 12.5f * u, y + 3.5f * u),
                new PointF(cx + 11.0f * u, y + 8.2f * u),
                new PointF(cx + 7.6f * u, y + 6.8f * u)
            };
            using (SolidBrush yellow = new SolidBrush(Color.FromArgb(255, 224, 74)))
            using (SolidBrush black = new SolidBrush(Color.FromArgb(43, 33, 24)))
            using (Pen outline = new Pen(CardBorder, 1.5f * u))
            {
                outline.LineJoin = LineJoin.Round;
                g.FillPolygon(yellow, earL); g.DrawPolygon(outline, earL); g.FillPolygon(black, tipL);
                g.FillPolygon(yellow, earR); g.DrawPolygon(outline, earR); g.FillPolygon(black, tipR);
            }

            // 脸
            RectangleF head = new RectangleF(cx - 13f * u, headCy - 10.5f * u, 26f * u, 21.5f * u);
            using (SolidBrush yellow = new SolidBrush(Color.FromArgb(255, 224, 74)))
            using (Pen outline = new Pen(CardBorder, 1.6f * u))
            {
                g.FillEllipse(yellow, head);
                g.DrawEllipse(outline, head);
            }
            // 眼睛
            using (SolidBrush black = new SolidBrush(Color.FromArgb(43, 33, 24)))
            using (SolidBrush white = new SolidBrush(Color.White))
            {
                g.FillEllipse(black, cx - 6.4f * u, headCy - 3.6f * u, 3.4f * u, 3.4f * u);
                g.FillEllipse(black, cx + 3.0f * u, headCy - 3.6f * u, 3.4f * u, 3.4f * u);
                g.FillEllipse(white, cx - 5.8f * u, headCy - 3.1f * u, 1.2f * u, 1.2f * u);
                g.FillEllipse(white, cx + 3.6f * u, headCy - 3.1f * u, 1.2f * u, 1.2f * u);
            }
            // 红脸颊
            using (SolidBrush cheek = new SolidBrush(Color.FromArgb(229, 57, 53)))
            {
                g.FillEllipse(cheek, cx - 11.2f * u, headCy + 1.6f * u, 5.4f * u, 5.0f * u);
                g.FillEllipse(cheek, cx + 5.8f * u, headCy + 1.6f * u, 5.4f * u, 5.0f * u);
            }
            // 鼻子和嘴巴
            using (SolidBrush dark = new SolidBrush(Color.FromArgb(43, 33, 24)))
            using (Pen mouth = new Pen(Color.FromArgb(43, 33, 24), 1.2f * u))
            {
                mouth.StartCap = LineCap.Round; mouth.EndCap = LineCap.Round;
                g.FillEllipse(dark, cx - 1.0f * u, headCy + 1.3f * u, 2.0f * u, 1.5f * u);
                g.DrawLine(mouth, cx, headCy + 2.6f * u, cx - 2.4f * u, headCy + 4.6f * u);
                g.DrawLine(mouth, cx, headCy + 2.6f * u, cx + 2.4f * u, headCy + 4.6f * u);
            }
        }

        private void PaintHeader(Graphics g)
        {
            // 皮卡丘头像 Logo
            DrawPikachuLogo(g, Px(16f), Px(12f), Px(38f), Px(38f));

            string title = _page == UiPage.Main ? "外设电量" : (_page == UiPage.Settings ? "设置" : "兼容说明");
            string subtitle = _page == UiPage.Main ? (_refreshing ? "正在刷新…" : "实时监控中")
                : (_page == UiPage.Settings ? "调整显示、刷新与提醒" : "支持范围与读数说明");

            DrawText(g, title, _fTitle, TextPrimary, 62f, 9f, 170f, 26f, StringAlignment.Near, StringAlignment.Center, false);

            if (_page == UiPage.Main)
            {
                Color dot = _refreshing ? PikaRed : Success;
                using (SolidBrush b = new SolidBrush(dot))
                {
                    float d = Px(6.5f);
                    g.FillEllipse(b, Px(64f), Px(44.5f), d, d);
                }
                DrawText(g, subtitle, _fSubtitle, _refreshing ? PikaRedDark : TextSecondary,
                    74f, 34f, 160f, 22f, StringAlignment.Near, StringAlignment.Center, false);
            }
            else
            {
                DrawText(g, subtitle, _fSubtitle, TextSecondary, 62f, 34f, 220f, 22f, StringAlignment.Near, StringAlignment.Center, false);
            }

            // 右侧按钮
            if (_page == UiPage.Main)
            {
                DrawIconButton(g, "minimize", 364f, 16f, false, false);
                DrawIconButton(g, "settings", 332f, 16f, false, false);
                DrawIconButton(g, "pin", 300f, 16f, S.TopMost, false);
                DrawIconButton(g, "refresh", 268f, 16f, false, _refreshing);
            }
            else
            {
                DrawIconButton(g, "minimize", 364f, 16f, false, false);
            }

            using (Pen pen = new Pen(DividerColor, 1f))
                g.DrawLine(pen, Px(18f), Px(HeaderH), Px(W - 18f), Px(HeaderH));
        }

        private void DrawIconButton(Graphics g, string id, float x, float y, bool active, bool disabled)
        {
            float size = 28f;
            AddHit(x, y, size, size, id, 0);
            bool hover = _hover != null && _hover.Id == id && !disabled;
            float cx = x + size / 2f, cy = y + size / 2f;

            if (hover || active)
            {
                Color bg = active ? Color.FromArgb(52, 198, 40, 40) : Color.FromArgb(62, 255, 255, 255);
                FillRound(g, new RectangleF(Px(x), Px(y), Px(size), Px(size)), 9f, bg);
                if (active)
                    StrokeRound(g, new RectangleF(Px(x), Px(y), Px(size), Px(size)), 9f, Color.FromArgb(180, 43, 33, 24), 1.1f);
            }
            Color color = disabled ? Color.FromArgb(176, 150, 86)
                : (active ? PikaRedDark : (hover ? TextPrimary : Color.FromArgb(132, 98, 48)));
            float pcx = Px(cx), pcy = Px(cy);
            if (id == "minimize")
            {
                using (Pen pen = new Pen(color, Px(1.9f)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, pcx - Px(5.5f), pcy, pcx + Px(5.5f), pcy);
                }
            }
            else if (id == "refresh")
            {
                DrawRefreshIcon(g, pcx, pcy, color, _refreshing ? _spinAngle : 0f);
            }
            else if (id == "pin")
            {
                DrawPinIcon(g, pcx, pcy, color, active);
            }
            else if (id == "settings")
            {
                DrawSlidersIcon(g, pcx, pcy, color);
            }
        }

        private void DrawRefreshIcon(Graphics g, float cx, float cy, Color color, float rotation)
        {
            float radius = Px(6.3f);
            RectangleF arcRect = new RectangleF(cx - radius, cy - radius, radius * 2f, radius * 2f);
            float start = -55f + rotation;
            float sweep = 280f;
            using (Pen pen = new Pen(color, Px(1.9f)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawArc(pen, arcRect, start, sweep);
            }
            double endRad = (start + sweep) * Math.PI / 180.0;
            float ex = cx + radius * (float)Math.Cos(endRad);
            float ey = cy + radius * (float)Math.Sin(endRad);
            // 顺时针切向
            float dx = -(float)Math.Sin(endRad);
            float dy = (float)Math.Cos(endRad);
            float nx = (float)Math.Cos(endRad);
            float ny = (float)Math.Sin(endRad);
            float tip = Px(2.8f), back = Px(2.6f), wing = Px(2.7f);
            PointF p1 = new PointF(ex + dx * tip, ey + dy * tip);
            PointF p2 = new PointF(ex - dx * back + nx * wing, ey - dy * back + ny * wing);
            PointF p3 = new PointF(ex - dx * back - nx * wing, ey - dy * back - ny * wing);
            using (SolidBrush b = new SolidBrush(color))
                g.FillPolygon(b, new PointF[] { p1, p2, p3 });
        }

        private void DrawPinIcon(Graphics g, float cx, float cy, Color color, bool active)
        {
            // 地图图钉形状：圆形头部 + 下方尖角，置顶时实心高亮
            float r = Px(5.5f);
            float topY = cy - Px(2.2f);
            float tipY = cy + Px(8.6f);
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddArc(cx - r, topY - r, r * 2f, r * 2f, 30f, -240f);
                p.AddLine(cx - Px(4.76f), topY + Px(2.75f), cx, tipY);
                p.AddLine(cx, tipY, cx + Px(4.76f), topY + Px(2.75f));
                p.CloseFigure();
                if (active)
                {
                    using (SolidBrush b = new SolidBrush(color)) g.FillPath(b, p);
                    float ir = Px(2.1f);
                    using (SolidBrush hole = new SolidBrush(Bg1)) g.FillEllipse(hole, cx - ir, topY - ir, ir * 2f, ir * 2f);
                }
                else
                {
                    using (Pen pen = new Pen(color, Px(1.8f)))
                    {
                        pen.LineJoin = LineJoin.Round;
                        g.DrawPath(pen, p);
                    }
                    float ir = Px(1.9f);
                    using (SolidBrush b = new SolidBrush(color)) g.FillEllipse(b, cx - ir, topY - ir, ir * 2f, ir * 2f);
                }
            }
        }

        private void DrawSlidersIcon(Graphics g, float cx, float cy, Color color)
        {
            float[] ys = new float[] { -5f, 0f, 5f };
            float[] ks = new float[] { 2.8f, -2.8f, 1.0f };
            float bg = Bg1.R, bgG = Bg1.G, bgB = Bg1.B;
            for (int i = 0; i < 3; i++)
            {
                float y = cy + Px(ys[i]);
                using (Pen pen = new Pen(color, Px(1.6f)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, cx - Px(7f), y, cx + Px(7f), y);
                }
                float kx = cx + Px(ks[i]);
                float r = Px(2.5f);
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(255, (int)bg, (int)bgG, (int)bgB)))
                    g.FillEllipse(fill, kx - r, y - r, r * 2f, r * 2f);
                using (Pen kp = new Pen(color, Px(1.7f)))
                    g.DrawEllipse(kp, kx - r, y - r, r * 2f, r * 2f);
            }
        }

        private void DrawBatteryGlyph(Graphics g, float cx, float cy, float s, Color color)
        {
            float bw = 16f * s, bh = 10.5f * s;
            float x = cx - bw / 2f - 1.2f * s, y = cy - bh / 2f;
            using (SolidBrush b = new SolidBrush(color))
            {
                using (GraphicsPath cap = TrayIconFactory.RoundRect(new RectangleF(x + bw + 0.8f * s, cy - 2.7f * s, 2.3f * s, 5.4f * s), 1f * s))
                    g.FillPath(b, cap);
                using (GraphicsPath fill = TrayIconFactory.RoundRect(new RectangleF(x + 3.3f * s, y + 3.1f * s, bw * 0.46f, bh - 6.2f * s), 1.2f * s))
                    g.FillPath(b, fill);
            }
            using (Pen pen = new Pen(color, 1.9f * s))
            {
                pen.LineJoin = LineJoin.Round;
                using (GraphicsPath body = TrayIconFactory.RoundRect(new RectangleF(x, y, bw, bh), 3.2f * s))
                    g.DrawPath(pen, body);
            }
        }

        // ==================================================================
        // 主界面
        // ==================================================================
        private void PaintMain(Graphics g)
        {
            float y = BodyTop;
            if (_readings.Count == 0)
            {
                PaintEmpty(g, y);
                y += EmptyH;
            }
            else
            {
                for (int i = 0; i < _readings.Count; i++)
                {
                    DeviceReading d = _readings[i];
                    float h = CardHeightFor(d);
                    PaintCard(g, i, CardX, y, CardW, h, d);
                    y += h + CardGap;
                }
                y -= CardGap;
            }

            float footerY = y + 10f;
            string left = "每 " + S.RefreshSeconds + " 秒刷新";
            if (_finishedAt != DateTime.MinValue)
                left += " · " + _finishedAt.ToString("HH:mm:ss") + " 更新";
            DrawText(g, left, _fFooter, TextMuted, 20f, footerY, 230f, 20f, StringAlignment.Near, StringAlignment.Center, false);
            bool hasEstimate = false;
            for (int i = 0; i < _readings.Count; i++)
            {
                if (_readings[i].IsEstimated) { hasEstimate = true; break; }
            }
            string right = _refreshing ? "正在刷新…" : (hasEstimate ? "含估算值" : "设备直读");
            DrawText(g, right, _fFooter, _refreshing ? Accent : TextMuted, W - 20f - 90f, footerY, 90f, 20f, StringAlignment.Far, StringAlignment.Center, false);
        }

        private void PaintEmpty(Graphics g, float y)
        {
            FillRound(g, new RectangleF(Px(CardX), Px(y + 4f), Px(CardW), Px(EmptyH)), 16f, Color.FromArgb(46, 86, 56, 8));
            FillRoundGradient(g, new RectangleF(Px(CardX), Px(y), Px(CardW), Px(EmptyH)), 16f, Card1, Card2, 90f);
            StrokeRound(g, new RectangleF(Px(CardX), Px(y), Px(CardW), Px(EmptyH)), 16f, CardBorder, 1.6f);

            float cx = W / 2f;
            RectangleF tile = new RectangleF(Px(cx - 24f), Px(y + 18f), Px(48f), Px(48f));
            FillRound(g, tile, 14f, Color.FromArgb(255, 243, 196));
            StrokeRound(g, tile, 14f, Color.FromArgb(214, 184, 110), 1.2f);
            DrawBatteryGlyph(g, Px(cx), Px(y + 42f), K * 1.15f, PikaRedDark);

            DrawText(g, "暂未发现无线键鼠", _fEmptyTitle, TextPrimary, 20f, y + 72f, W - 40f, 24f, StringAlignment.Center, StringAlignment.Center, false);
            DrawText(g, "请确认键盘或鼠标已通过蓝牙或 2.4G 接收器连接电脑", _fEmptyDesc, TextSecondary, 20f, y + 96f, W - 40f, 20f, StringAlignment.Center, StringAlignment.Center, false);

            RectangleF btn = new RectangleF(Px(cx - 48f), Px(y + 120f), Px(96f), Px(28f));
            bool hover = _hover != null && _hover.Id == "rescan";
            AddHit(cx - 48f, y + 120f, 96f, 28f, "rescan", 0);
            FillRound(g, btn, 9f, hover ? Color.FromArgb(255, 107, 102) : PikaRed);
            StrokeRound(g, btn, 9f, CardBorder, 1.3f);
            DrawText(g, "重新扫描", _fSmall, Color.White, cx - 48f, y + 120f, 96f, 28f, StringAlignment.Center, StringAlignment.Center, false);
        }

        private string BuildSubtitle(DeviceReading d)
        {
            string kind = Branding.KindLabel(d.Kind);
            string state = d.Connected ? "已连接" : "离线";
            return kind + " · " + d.Transport + " · " + state;
        }

        private static string FormatEstimateHours(double seconds)
        {
            double h = Math.Max(0.0, seconds) / 3600.0;
            if (h < 100.0) return h.ToString("0.0", CultureInfo.InvariantCulture);
            return Math.Floor(h).ToString("0", CultureInfo.InvariantCulture);
        }

        private void PaintCard(Graphics g, int index, float x, float y, float w, float h, DeviceReading d)
        {
            bool unknown = !d.HasBattery;
            bool estimated = d.IsEstimated;
            bool helpHover = _hover != null && _hover.Id == "cardhelp" && _hover.Arg == index;
            bool calibHover = _hover != null && _hover.Id == "est:calibrate" && _hover.Arg == index;
            bool hovered = (unknown && helpHover) || (estimated && calibHover);
            Color accent;
            if (estimated) accent = EstimateAccent;
            else if (d.Charging) accent = ChargeColor;
            else if (d.HasBattery) accent = LevelColorForCard(d.Percent.Value);
            else accent = Color.FromArgb(120, 96, 64);
            Color cardShadow = Color.FromArgb(42, 86, 56, 8);

            // 阴影 + 卡片（奶油色卡通描边）
            FillRound(g, new RectangleF(Px(x), Px(y + 4f), Px(w), Px(h)), 16f, cardShadow);
            FillRoundGradient(g, new RectangleF(Px(x), Px(y), Px(w), Px(h)), 16f,
                hovered ? PikaCardHover1 : Card1, hovered ? PikaCardHover2 : Card2, 90f);
            StrokeRound(g, new RectangleF(Px(x), Px(y), Px(w), Px(h)), 16f,
                hovered ? CardBorderHover : CardBorder, 1.6f);

            // 图标磁贴
            RectangleF tile = new RectangleF(Px(x + 14f), Px(y + 14f), Px(44f), Px(44f));
            FillRound(g, tile, 12f, Color.FromArgb(255, 243, 196));
            StrokeRound(g, tile, 12f, Color.FromArgb(214, 184, 110), 1.2f);
            if (d.Kind == DeviceKind.Keyboard)
                DrawKeyboardGlyph(g, Px(x + 14f + 22f), Px(y + 14f + 22f), accent, K);
            else
                DrawMouseGlyph(g, Px(x + 14f + 22f), Px(y + 14f + 22f), accent, K);

            float contentX = x + 70f;
            float rightEdge = x + w - 14f;
            float nameMaxW = w - 70f - 14f - 110f;
            DrawText(g, d.DisplayName, _fCardName, TextPrimary, contentX, y + 10f, nameMaxW, 24f, StringAlignment.Near, StringAlignment.Center, true);
            DrawText(g, BuildSubtitle(d), _fSub, TextSecondary, contentX, y + 35f, w - 70f - 14f - 100f, 18f, StringAlignment.Near, StringAlignment.Center, true);

            if (!unknown)
            {
                int pct = Math.Max(0, Math.Min(100, d.Percent.Value));
                DrawText(g, pct + "%", _fPercent, accent, rightEdge - 110f, y + 5f, 110f, 38f, StringAlignment.Far, StringAlignment.Center, false);

                if (estimated)
                {
                    string stText = "估算 · 非实测";
                    Color stColor = Color.FromArgb(146, 64, 14);
                    float tw = g.MeasureString(stText, _fSmall).Width;
                    float tx = Px(rightEdge) - tw + Px(2f);
                    float ty = Px(y + 44f);
                    using (SolidBrush db = new SolidBrush(EstimateAccent))
                    {
                        float dd = Px(5.5f);
                        g.FillEllipse(db, tx - Px(8.5f), ty + Px(8f) - dd / 2f, dd, dd);
                    }
                    using (SolidBrush tb = new SolidBrush(stColor))
                        g.DrawString(stText, _fSmall, tb, tx, ty - Px(1f));
                }
                else if (d.IsLive)
                {
                    string stText = d.Charging ? "充电中" : "实时";
                    Color stColor = d.Charging ? Color.FromArgb(29, 78, 216) : Color.FromArgb(21, 128, 61);
                    float tw = g.MeasureString(stText, _fSmall).Width;
                    float tx = Px(rightEdge) - tw + Px(2f);
                    float ty = Px(y + 44f);
                    Color dotColor = d.Charging ? ChargeColor : Success;
                    using (SolidBrush db = new SolidBrush(dotColor))
                    {
                        float dd = Px(5.5f);
                        g.FillEllipse(db, tx - Px(8.5f), ty + Px(8f) - dd / 2f, dd, dd);
                    }
                    using (SolidBrush tb = new SolidBrush(stColor))
                        g.DrawString(stText, _fSmall, tb, tx, ty - Px(1f));
                }
                else
                {
                    string cached = "缓存读数";
                    if (d.UpdatedAt.HasValue)
                    {
                        DateTime t = d.UpdatedAt.Value;
                        cached = "上次 " + (t.Date == DateTime.Today ? t.ToString("HH:mm") : t.ToString("M/d HH:mm"));
                    }
                    DrawText(g, cached, _fSmall, TextSecondary, rightEdge - 106f, y + 44f, 106f, 18f, StringAlignment.Far, StringAlignment.Center, false);
                }

                // 皮卡丘尾巴形电量条
                PaintTailBar(g, contentX, y + 74f, rightEdge - contentX, 18f, pct, accent, d.IsLive, estimated);

                if (estimated)
                {
                    // 估算信息行 + 重新校准按钮
                    float rowY = y + 98f;
                    float btnW = 104f, btnH = 26f;
                    float btnX = rightEdge - btnW;
                    int fullH = d.EstimateFullHours > 0 ? d.EstimateFullHours : S.EstimateFullHours;
                    string usedText = "活跃使用 " + FormatEstimateHours(d.EstimateUsedSeconds) + "h / 满电 " + fullH + "h";
                    DrawText(g, usedText, _fSmall, TextSecondary, contentX, rowY, btnX - contentX - 6f, btnH, StringAlignment.Near, StringAlignment.Center, false);
                    RectangleF rr = new RectangleF(Px(btnX), Px(rowY), Px(btnW), Px(btnH));
                    FillRound(g, rr, 8f, calibHover ? Color.FromArgb(255, 232, 150) : Color.FromArgb(255, 243, 196));
                    StrokeRound(g, rr, 8f, calibHover ? Color.FromArgb(180, 83, 9) : Color.FromArgb(214, 184, 110), 1.1f);
                    DrawText(g, "充满后重新校准", _fSmall, Color.FromArgb(146, 64, 14),
                        btnX, rowY - 0.5f, btnW, btnH, StringAlignment.Center, StringAlignment.Center, false);
                    AddHit(btnX, rowY, btnW, btnH, "est:calibrate", index);
                }
            }
            else
            {
                // 未上报徽标（皮卡丘红）
                float pillW = 58f, pillH = 24f;
                float pillX = rightEdge - pillW, pillY = y + 12f;
                FillRound(g, new RectangleF(Px(pillX), Px(pillY), Px(pillW), Px(pillH)), 12f, PikaRed);
                StrokeRound(g, new RectangleF(Px(pillX), Px(pillY), Px(pillW), Px(pillH)), 12f, CardBorder, 1.2f);
                DrawText(g, "未上报", _fBadge, Color.White, pillX, pillY - 0.5f, pillW, pillH, StringAlignment.Center, StringAlignment.Center, false);

                // 估算说明框
                float boxX = contentX, boxY = y + 60f, boxW = rightEdge - contentX, boxH = 30f;
                FillRound(g, new RectangleF(Px(boxX), Px(boxY), Px(boxW), Px(boxH)), 10f, Color.FromArgb(255, 243, 196));
                StrokeRound(g, new RectangleF(Px(boxX), Px(boxY), Px(boxW), Px(boxH)), 10f, Color.FromArgb(226, 196, 108), 1f);
                DrawText(g, "设备未上报电量，可按使用时长估算", _fSmall, TextSecondary, boxX + 12f, boxY, boxW - 24f, boxH, StringAlignment.Near, StringAlignment.Center, false);

                // 校准按钮 + 查看原因链接
                float rowY = y + 98f, rowH = 28f;
                float cbtnW = 168f;
                RectangleF cbtn = new RectangleF(Px(contentX), Px(rowY), Px(cbtnW), Px(rowH));
                if (calibHover)
                    FillRoundGradient(g, cbtn, 9f, Color.FromArgb(255, 107, 102), Color.FromArgb(229, 57, 53), 0f);
                else
                    FillRoundGradient(g, cbtn, 9f, Color.FromArgb(240, 82, 78), Color.FromArgb(211, 47, 47), 0f);
                StrokeRound(g, cbtn, 9f, CardBorder, 1.2f);
                DrawText(g, "充满电了，开始估算", _fBadge, Color.White,
                    contentX, rowY, cbtnW, rowH, StringAlignment.Center, StringAlignment.Center, false);
                AddHit(contentX, rowY, cbtnW, rowH, "est:calibrate", index);

                float hx = rightEdge - 92f;
                DrawText(g, "查看原因 ›", _fSmall, helpHover ? Color.FromArgb(127, 29, 29) : AccentLight,
                    hx, rowY, 92f, rowH, StringAlignment.Far, StringAlignment.Center, false);
                AddHit(hx, rowY, 92f, rowH, "cardhelp", index);
            }
        }

        // 皮卡丘尾巴形电量条：左侧粗尾巴根部，向右折线收尖；按百分比从左向右填充
        private void PaintTailBar(Graphics g, float x, float y, float w, float h, int pct, Color accent, bool live, bool estimated)
        {
            float px = Px(x), py = Px(y), pw = Px(w), ph = Px(h);
            float[] nx = new float[] { 1.00f, 0.50f, 0.50f, 0.00f, 0.00f, 0.68f, 0.68f };
            float[] ny = new float[] { 0.52f, 0.00f, 0.34f, 0.22f, 0.58f, 1.00f, 0.62f };
            PointF[] pts = new PointF[nx.Length];
            for (int i = 0; i < nx.Length; i++)
                pts[i] = new PointF(px + nx[i] * pw, py + ny[i] * ph);

            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddPolygon(pts);
                using (SolidBrush empty = new SolidBrush(Color.FromArgb(243, 228, 176)))
                    g.FillPath(empty, path);

                int p = Math.Max(0, Math.Min(100, pct));
                if (p > 0)
                {
                    int alpha = live ? 255 : (estimated ? 245 : 190);
                    int r1 = Math.Max(0, Math.Min(255, (int)(accent.R * 0.78)));
                    int g1 = Math.Max(0, Math.Min(255, (int)(accent.G * 0.78)));
                    int b1 = Math.Max(0, Math.Min(255, (int)(accent.B * 0.78)));
                    float fillW = pw * p / 100f;
                    if (fillW < Px(2f)) fillW = Px(2f);

                    GraphicsState st = g.Save();
                    g.SetClip(path, CombineMode.Intersect);
                    g.SetClip(new RectangleF(px, py, fillW, ph), CombineMode.Intersect);
                    using (LinearGradientBrush fill = new LinearGradientBrush(
                        new PointF(px, py), new PointF(px + Math.Max(fillW, 1f), py + ph),
                        Color.FromArgb(alpha, r1, g1, b1), Color.FromArgb(alpha, accent.R, accent.G, accent.B)))
                    {
                        g.FillRectangle(fill, px, py, fillW + Px(1f), ph);
                    }
                    // 尾巴上的浅色高光
                    using (Pen glint = new Pen(Color.FromArgb(75, 255, 255, 255), Px(1.4f)))
                    {
                        glint.StartCap = LineCap.Round;
                        glint.EndCap = LineCap.Round;
                        g.DrawLine(glint, px + pw * 0.10f, py + ph * 0.50f, px + pw * 0.34f, py + ph * 0.34f);
                    }
                    g.Restore(st);
                }

                using (Pen pen = new Pen(CardBorder, Px(1.6f)))
                {
                    pen.LineJoin = LineJoin.Round;
                    g.DrawPath(pen, path);
                }
            }
        }

        private void DrawKeyboardGlyph(Graphics g, float cx, float cy, Color color, float s)
        {
            using (Pen pen = new Pen(color, 1.7f * s))
            {
                pen.LineJoin = LineJoin.Round;
                using (GraphicsPath body = TrayIconFactory.RoundRect(new RectangleF(cx - 12f * s, cy - 7.5f * s, 24f * s, 15f * s), 3.6f * s))
                    g.DrawPath(pen, body);
            }
            using (SolidBrush b = new SolidBrush(Color.FromArgb(215, color)))
            {
                for (int row = 0; row < 2; row++)
                {
                    for (int col = 0; col < 4; col++)
                    {
                        float kx = cx - 8.3f * s + col * 4.35f * s;
                        float ky = cy - 4.1f * s + row * 3.6f * s;
                        using (GraphicsPath key = TrayIconFactory.RoundRect(new RectangleF(kx, ky, 2.7f * s, 2.3f * s), 0.7f * s))
                            g.FillPath(b, key);
                    }
                }
                using (GraphicsPath space = TrayIconFactory.RoundRect(new RectangleF(cx - 5.2f * s, cy + 3.3f * s, 10.4f * s, 1.9f * s), 0.9f * s))
                    g.FillPath(b, space);
            }
        }

        private void DrawMouseGlyph(Graphics g, float cx, float cy, Color color, float s)
        {
            using (Pen pen = new Pen(color, 1.7f * s))
            {
                pen.LineJoin = LineJoin.Round;
                using (GraphicsPath body = TrayIconFactory.RoundRect(new RectangleF(cx - 6.6f * s, cy - 11f * s, 13.2f * s, 22f * s), 6.6f * s))
                    g.DrawPath(pen, body);
                using (Pen split = new Pen(Color.FromArgb(190, color), 1.4f * s))
                {
                    split.StartCap = LineCap.Round;
                    split.EndCap = LineCap.Round;
                    g.DrawLine(split, cx, cy - 11f * s, cx, cy - 3.2f * s);
                }
            }
            using (SolidBrush b = new SolidBrush(color))
            {
                using (GraphicsPath wheel = TrayIconFactory.RoundRect(new RectangleF(cx - 1.3f * s, cy - 6.4f * s, 2.6f * s, 5.2f * s), 1.3f * s))
                    g.FillPath(b, wheel);
            }
        }

        // ==================================================================
        // 设置页
        // ==================================================================
        private void PaintSettings(Graphics g)
        {
            float y = BodyTop;
            float rowH = 52f;
            // 各行依次为：始终置顶 / 开机自动启动 / 低电量桌面提醒 / 自动刷新间隔 / 低电量提醒阈值 / 估算满电续航

            PaintToggleRow(g, y, "始终置顶", "让面板保持在其他窗口上方", S.TopMost, "set:topmost");
            y += rowH;
            PaintToggleRow(g, y, "开机自动启动", "登录 Windows 后自动运行并显示面板", S.AutoStart, "set:autostart");
            y += rowH;
            PaintToggleRow(g, y, "低电量桌面提醒", "电量低于阈值时通过系统通知提醒", S.Notifications, "set:notify");
            y += rowH;

            int refreshIdx = 1;
            int[] refreshVals = new int[] { 10, 15, 30, 60 };
            for (int i = 0; i < refreshVals.Length; i++) if (refreshVals[i] == S.RefreshSeconds) refreshIdx = i;
            PaintSegRow(g, y, "自动刷新间隔", "读取频率，越小越及时", new string[] { "10 秒", "15 秒", "30 秒", "60 秒" }, refreshIdx, "set:refresh", 46f);
            y += rowH;

            int lowIdx = S.LowThreshold >= 30 ? 1 : 0;
            PaintSegRow(g, y, "低电量提醒阈值", "低于该值时发送提醒", new string[] { "20%", "30%" }, lowIdx, "set:low", 54f);
            y += rowH;

            int estIdx = SettingsStore.NormalizeEstimateHours(S.EstimateFullHours) == 60 ? 0 : (SettingsStore.NormalizeEstimateHours(S.EstimateFullHours) == 100 ? 1 : 2);
            PaintSegRow(g, y, "估算满电续航", "估算电量按此时长扣减", new string[] { "60h", "100h", "150h" }, estIdx, "set:esthours", 46f);
            y += rowH;

            using (Pen pen = new Pen(DividerColor, 1f))
                g.DrawLine(pen, Px(20f), Px(y + 2f), Px(W - 20f), Px(y + 2f));

            bool linkHover = _hover != null && _hover.Id == "openhelp";
            AddHit(14f, y + 4f, W - 28f, 34f, "openhelp", 0);
            DrawText(g, "查看兼容说明与支持设备  ›", _fLink, linkHover ? Color.FromArgb(127, 29, 29) : AccentLight,
                22f, y + 5f, W - 44f, 32f, StringAlignment.Near, StringAlignment.Center, false);
            y += 42f;

            PaintPrimaryButton(g, 16f, y, W - 32f, 40f, "完 成", "done");
        }

        private void PaintToggleRow(Graphics g, float y, string title, string desc, bool on, string id)
        {
            float rowH = 52f;
            bool hover = _hover != null && _hover.Id == id;
            if (hover)
            {
                FillRound(g, new RectangleF(Px(12f), Px(y + 2f), Px(W - 24f), Px(rowH - 4f)), 11f, Color.FromArgb(96, 255, 253, 238));
                StrokeRound(g, new RectangleF(Px(12f), Px(y + 2f), Px(W - 24f), Px(rowH - 4f)), 11f, Color.FromArgb(90, 198, 166, 76), 1f);
            }

            float tx = W - 20f - 44f;
            DrawText(g, title, _fItemTitle, TextPrimary, 22f, y + 6f, tx - 22f - 10f, 21f, StringAlignment.Near, StringAlignment.Center, true);
            DrawText(g, desc, _fItemDesc, TextMuted, 22f, y + 26f, tx - 22f - 10f, 17f, StringAlignment.Near, StringAlignment.Center, true);

            float ty = y + 14f, tw = 44f, th = 24f;
            if (on)
            {
                FillRoundGradient(g, new RectangleF(Px(tx), Px(ty), Px(tw), Px(th)), th / 2f, Color.FromArgb(255, 107, 102), Color.FromArgb(211, 47, 47), 0f);
                StrokeRound(g, new RectangleF(Px(tx), Px(ty), Px(tw), Px(th)), th / 2f, CardBorder, 1.2f);
            }
            else
            {
                FillRound(g, new RectangleF(Px(tx), Px(ty), Px(tw), Px(th)), th / 2f, Color.FromArgb(234, 216, 160));
                StrokeRound(g, new RectangleF(Px(tx), Px(ty), Px(tw), Px(th)), th / 2f, Color.FromArgb(199, 170, 99), 1.1f);
            }
            float kd = 18f;
            float kx = on ? tx + tw - 3f - kd : tx + 3f;
            float ky = ty + 3f;
            FillRound(g, new RectangleF(Px(kx), Px(ky + 1f), Px(kd), Px(kd)), kd / 2f, Color.FromArgb(36, 43, 33, 24));
            FillRound(g, new RectangleF(Px(kx), Px(ky), Px(kd), Px(kd)), kd / 2f, Card1);
            StrokeRound(g, new RectangleF(Px(kx), Px(ky), Px(kd), Px(kd)), kd / 2f, CardBorder, 1.1f);

            AddHit(12f, y + 2f, W - 24f, rowH - 4f, id, 0);
        }

        private void PaintSegRow(Graphics g, float y, string title, string desc, string[] options, int selected, string id, float optW)
        {
            float totalW = options.Length * optW + 6f;
            float x0 = W - 20f - totalW;
            float y0 = y + 12f;
            float ctrlH = 28f;
            DrawText(g, title, _fItemTitle, TextPrimary, 22f, y + 6f, x0 - 22f - 10f, 21f, StringAlignment.Near, StringAlignment.Center, true);
            DrawText(g, desc, _fItemDesc, TextMuted, 22f, y + 26f, x0 - 22f - 10f, 17f, StringAlignment.Near, StringAlignment.Center, true);

            FillRound(g, new RectangleF(Px(x0), Px(y0), Px(totalW), Px(ctrlH)), 9f, Color.FromArgb(243, 228, 176));
            StrokeRound(g, new RectangleF(Px(x0), Px(y0), Px(totalW), Px(ctrlH)), 9f, Color.FromArgb(199, 170, 99), 1.1f);

            for (int i = 0; i < options.Length; i++)
            {
                float ox = x0 + 3f + i * optW;
                float oy = y0 + 3f;
                float oh = ctrlH - 6f;
                bool sel = i == selected;
                bool hover = _hover != null && _hover.Id == id && _hover.Arg == i;
                RectangleF rr = new RectangleF(Px(ox), Px(oy), Px(optW), Px(oh));
                if (sel)
                {
                    FillRoundGradient(g, rr, 6.5f, Color.FromArgb(255, 107, 102), Color.FromArgb(211, 47, 47), 0f);
                    StrokeRound(g, rr, 6.5f, CardBorder, 1.1f);
                }
                else if (hover)
                {
                    FillRound(g, rr, 6.5f, Color.FromArgb(150, 255, 253, 238));
                }
                Color tc = sel ? Color.White : (hover ? TextPrimary : TextSecondary);
                DrawText(g, options[i], sel ? _fSegBold : _fSeg, tc, ox, oy - 0.5f, optW, oh, StringAlignment.Center, StringAlignment.Center, false);
                AddHit(ox, oy, optW, oh, id, i);
            }
        }

        private void PaintPrimaryButton(Graphics g, float x, float y, float w, float h, string label, string id)
        {
            bool hover = _hover != null && _hover.Id == id;
            RectangleF rr = new RectangleF(Px(x), Px(y), Px(w), Px(h));
            FillRound(g, new RectangleF(Px(x), Px(y + 2.5f), Px(w), Px(h)), 12f, Color.FromArgb(40, 86, 56, 8));
            if (hover)
                FillRoundGradient(g, rr, 12f, Color.FromArgb(255, 107, 102), Color.FromArgb(229, 57, 53), 0f);
            else
                FillRoundGradient(g, rr, 12f, Color.FromArgb(240, 82, 78), Color.FromArgb(211, 47, 47), 0f);
            StrokeRound(g, rr, 12f, CardBorder, 1.4f);
            DrawText(g, label, _fButton, Color.White, x, y - 0.5f, w, h, StringAlignment.Center, StringAlignment.Center, false);
            AddHit(x, y, w, h, id, 0);
        }

        // ==================================================================
        // 帮助页
        // ==================================================================
        private void PaintHelp(Graphics g)
        {
            float y = BodyTop;
            for (int i = 0; i < _helpSections.Count; i++)
            {
                HelpSection sec = _helpSections[i];
                DrawText(g, sec.Title, _fHelpTitle, PikaRedDark, 20f, y, HelpW, sec.TitleH, StringAlignment.Near, StringAlignment.Center, false);
                y += sec.TitleH + 2f;
                using (SolidBrush b = new SolidBrush(Color.FromArgb(58, 44, 26)))
                using (StringFormat sf = CreateWrapFormat())
                {
                    g.DrawString(sec.Body, _fHelpBody, b, new RectangleF(Px(20f), Px(y), Px(HelpW), Px(sec.BodyH + 6f)), sf);
                }
                y += sec.BodyH + 12f;
            }
            y += 2f;
            PaintPrimaryButton(g, 16f, y, W - 32f, 40f, "返 回", "back");
        }

        private static StringFormat CreateWrapFormat()
        {
            StringFormat sf = new StringFormat();
            sf.Alignment = StringAlignment.Near;
            sf.LineAlignment = StringAlignment.Near;
            sf.Trimming = StringTrimming.None;
            return sf;
        }

        // ==================================================================
        // 通用绘制辅助
        // ==================================================================
        private void FillRound(Graphics g, RectangleF pxRect, float logicalRadius, Color color)
        {
            using (GraphicsPath path = TrayIconFactory.RoundRect(pxRect, Px(logicalRadius)))
            using (SolidBrush b = new SolidBrush(color))
                g.FillPath(b, path);
        }

        private void FillRoundGradient(Graphics g, RectangleF pxRect, float logicalRadius, Color c1, Color c2, float angle)
        {
            if (pxRect.Width <= 0.5f || pxRect.Height <= 0.5f) return;
            using (GraphicsPath path = TrayIconFactory.RoundRect(pxRect, Px(logicalRadius)))
            using (LinearGradientBrush b = new LinearGradientBrush(pxRect, c1, c2, angle))
                g.FillPath(b, path);
        }

        private void StrokeRound(Graphics g, RectangleF pxRect, float logicalRadius, Color color, float logicalWidth)
        {
            using (GraphicsPath path = TrayIconFactory.RoundRect(pxRect, Px(logicalRadius)))
            using (Pen pen = new Pen(color, Px(logicalWidth)))
                g.DrawPath(pen, path);
        }

        private void DrawText(Graphics g, string text, Font font, Color color, float x, float y, float w, float h,
            StringAlignment hAlign, StringAlignment vAlign, bool ellipsis)
        {
            using (SolidBrush b = new SolidBrush(color))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = hAlign;
                sf.LineAlignment = vAlign;
                sf.Trimming = ellipsis ? StringTrimming.EllipsisCharacter : StringTrimming.None;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                sf.HotkeyPrefix = HotkeyPrefix.None;
                g.DrawString(text, font, b, new RectangleF(Px(x), Px(y), Px(w), Px(h)), sf);
            }
        }

        private HitTarget AddHit(float x, float y, float w, float h, string id, int arg)
        {
            HitTarget t = new HitTarget();
            // 内容区整体下移 EarH（顶部耳朵占位）
            t.Rect = new RectangleF(Px(x), Px(y + EarH), Px(w), Px(h));
            t.Id = id;
            t.Arg = arg;
            _hits.Add(t);
            return t;
        }

        private HitTarget FindHit(Point p)
        {
            for (int i = _hits.Count - 1; i >= 0; i--)
            {
                if (_hits[i].Rect.Contains(p.X, p.Y)) return _hits[i];
            }
            return null;
        }

        // ==================================================================
        // 鼠标与键盘交互
        // ==================================================================
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging && e.Button == MouseButtons.Left)
            {
                Point cur = Cursor.Position;
                int dx = cur.X - _dragStartScreen.X;
                int dy = cur.Y - _dragStartScreen.Y;
                if (!_dragMoved && (Math.Abs(dx) > 2 || Math.Abs(dy) > 2))
                {
                    _dragMoved = true;
                    Dbg("DragStart dx=" + dx + " dy=" + dy + " cur=" + cur + " start=" + _dragStartScreen + " e=" + e.Location);
                }
                if (_dragMoved)
                {
                    Location = new Point(_dragStartForm.X + dx, _dragStartForm.Y + dy);
                    if (_hover != null) { _hover = null; Invalidate(); }
                }
                return;
            }
            HitTarget hit = FindHit(e.Location);
            if (hit != _hover)
            {
                _hover = hit;
                Cursor = _hover != null ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            HitTarget hit = FindHit(e.Location);
            Dbg("MouseDown at " + e.Location + " hit=" + (hit == null ? "null" : hit.Id + ":" + hit.Arg) + " cur=" + Cursor.Position + " loc=" + Location + " hits=" + _hits.Count);
            if (hit != null)
            {
                _pressed = hit;
                _dragging = false;
                return;
            }
            _pressed = null;
            _dragging = true;
            _dragMoved = false;
            _dragStartScreen = Cursor.Position;
            _dragStartForm = Location;
            Capture = true;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            if (_dragging)
            {
                _dragging = false;
                Capture = false;
                bool moved = _dragMoved;
                _dragMoved = false;
                if (moved)
                {
                    ClampToScreen();
                    _app.SaveWindowPosition(Left, Top);
                }
                return;
            }
            if (_pressed != null)
            {
                HitTarget pressed = _pressed;
                _pressed = null;
                HitTarget hit = FindHit(e.Location);
                Dbg("MouseUp at " + e.Location + " pressed=" + pressed.Id + ":" + pressed.Arg + " hit=" + (hit == null ? "null" : hit.Id + ":" + hit.Arg));
                if (hit != null && hit.Id == pressed.Id && hit.Arg == pressed.Arg)
                    HandleHit(hit);
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!_dragging && _hover != null)
            {
                _hover = null;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.F5)
            {
                _app.RequestRefresh();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Escape)
            {
                if (_page == UiPage.Help)
                {
                    _page = _helpReturn;
                    _hover = null;
                    Relayout();
                    Invalidate();
                }
                else if (_page == UiPage.Settings)
                {
                    _page = UiPage.Main;
                    _hover = null;
                    Relayout();
                    Invalidate();
                }
                else
                {
                    _app.HideToTrayWithHint();
                }
                e.Handled = true;
            }
        }

        private void HandleHit(HitTarget hit)
        {
            string id = hit.Id;
            _hover = null;
            if (id == "refresh")
            {
                _app.RequestRefresh();
                return;
            }
            if (id == "pin")
            {
                S.TopMost = !S.TopMost;
                _app.ApplySettings(true);
                return;
            }
            if (id == "settings")
            {
                _page = UiPage.Settings;
                Relayout();
                return;
            }
            if (id == "minimize")
            {
                _app.HideToTrayWithHint();
                return;
            }
            if (id == "done")
            {
                _page = UiPage.Main;
                Relayout();
                return;
            }
            if (id == "back")
            {
                _page = _helpReturn;
                Relayout();
                return;
            }
            if (id == "openhelp" || id == "cardhelp")
            {
                ShowHelpPage();
                return;
            }
            if (id == "rescan")
            {
                _app.RequestRefresh();
                return;
            }
            if (id == "set:topmost")
            {
                S.TopMost = !S.TopMost;
                _app.ApplySettings(true);
                return;
            }
            if (id == "set:autostart")
            {
                S.AutoStart = !S.AutoStart;
                _app.ApplySettings(true);
                return;
            }
            if (id == "set:notify")
            {
                S.Notifications = !S.Notifications;
                _app.ApplySettings(true);
                return;
            }
            if (id == "set:refresh")
            {
                int[] vals = new int[] { 10, 15, 30, 60 };
                if (hit.Arg >= 0 && hit.Arg < vals.Length) S.RefreshSeconds = vals[hit.Arg];
                _app.ApplySettings(true);
                return;
            }
            if (id == "set:low")
            {
                Dbg("HandleHit set:low arg=" + hit.Arg);
                int[] vals = new int[] { 20, 30 };
                if (hit.Arg >= 0 && hit.Arg < vals.Length) S.LowThreshold = vals[hit.Arg];
                S.CriticalThreshold = SettingsStore.NormalizeCritical(S.CriticalThreshold, S.LowThreshold);
                _app.ApplySettings(true);
                return;
            }
            if (id == "set:esthours")
            {
                int[] vals = new int[] { 60, 100, 150 };
                if (hit.Arg >= 0 && hit.Arg < vals.Length) S.EstimateFullHours = vals[hit.Arg];
                _app.ApplySettings(true);
                return;
            }
            if (id == "est:calibrate")
            {
                if (hit.Arg >= 0 && hit.Arg < _readings.Count)
                    _app.CalibrateEstimate(_readings[hit.Arg].Id);
                return;
            }
        }
    }
}
