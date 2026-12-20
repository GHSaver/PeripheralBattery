using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace PeripheralBattery
{
    // 桌面宠物皮卡丘：透明分层窗口、程序化绘制、待机/点击/低电量表情动画，并显示电量气泡
    public class PetForm : Form
    {
        // ---------- 逻辑尺寸与配色 ----------
        private const float PW = 168f;
        private const float PH = 216f;

        private static readonly Color CYellow = Color.FromArgb(255, 224, 74);
        private static readonly Color CYellowLight = Color.FromArgb(255, 246, 150);
        private static readonly Color COutline = Color.FromArgb(43, 33, 24);
        private static readonly Color CRed = Color.FromArgb(229, 57, 53);
        private static readonly Color CBrown = Color.FromArgb(139, 90, 43);
        private static readonly Color CCream = Color.FromArgb(255, 253, 244);
        private static readonly Color CText = Color.FromArgb(43, 33, 24);
        private static readonly Color CTextRed = Color.FromArgb(179, 38, 30);
        private static readonly Color CSweat = Color.FromArgb(125, 211, 252);

        private readonly AppController _app;
        private readonly Random _rng = new Random();
        private readonly Timer _timer;
        private readonly Font _fBubble;
        private readonly Font _fBubbleBold;
        private readonly StringFormat _sf;

        private Bitmap _bmp;
        private float _k = 1f;
        private DateTime _lastTick = DateTime.UtcNow;
        private float _t;
        private DateTime _nextBlink = DateTime.MinValue;
        private DateTime _blinkUntil = DateTime.MinValue;
        private DateTime _nextTwitch = DateTime.MinValue;
        private DateTime _twitchUntil = DateTime.MinValue;
        private bool _twitchLeft = true;
        private DateTime _happyStart = DateTime.MinValue;
        private DateTime _happyUntil = DateTime.MinValue;
        private DateTime _bubbleUntil = DateTime.MinValue;
        private List<string> _alertLines;
        private DateTime _alertUntil = DateTime.MinValue;
        private List<DeviceReading> _readings = new List<DeviceReading>();
        private Bitmap _sprite; // 备用立绘
        private Bitmap _spIdle, _spSit, _spWave, _spHappy, _spRun, _spSleep;
        private bool _runFacesRight;
        private int _idleMode = 0; // 0 站立、1 挥手、2 坐下、3 打盹
        private DateTime _idleModeUntil = DateTime.MinValue;
        private DateTime _nextIdleToy = DateTime.MinValue;
        private Font _fEmote;

        private bool _dragging;
        private bool _dragMoved;
        private Point _dragStartScreen;
        private Point _dragStartForm;
        private bool _moving;
        private int _walkDir = -1;
        private float _facing = -1f; // -1 朝左（原图），+1 朝右（水平镜像）
        private float _walkPhase;
        private float _walkSpeed = 60f;
        private DateTime _nextMoveUtc = DateTime.MinValue;
        private DateTime _moveUntil = DateTime.MinValue;
        private bool _locked;
        private bool _edgeMode;
        private bool _edgeCollapsed;
        private int _edgeSide = 1;
        private DateTime _peekUntil = DateTime.MinValue;
        private bool _hover;
        private bool _fsHidden;
        private DateTime _nextFsCheck = DateTime.MinValue;
        private const float TabW = 34f; // 贴边收起时露出的标签宽度（逻辑像素）
        private static readonly uint SelfPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        private bool _allowClose;
        private DateTime _lastClickUtc = DateTime.MinValue;
        private Point _lastClickPoint;

        // ---------- Win32 分层窗口 ----------
        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }
        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE { public int cx; public int cy; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);

        // ---------- 全屏窗口检测 ----------
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int n);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMon, ref MONITORINFO mi);

        public PetForm(AppController app)
        {
            _app = app;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = app != null && app.Settings != null ? app.Settings.TopMost : true;
            Text = "皮卡丘桌宠";
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);

            _fBubble = new Font("Microsoft YaHei UI", 7.9f, FontStyle.Regular);
            _fBubbleBold = new Font("Microsoft YaHei UI", 8.0f, FontStyle.Bold);
            _fEmote = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
            _sf = new StringFormat();
            _sf.Trimming = StringTrimming.EllipsisCharacter;
            _sf.FormatFlags = StringFormatFlags.NoWrap;
            _sf.Alignment = StringAlignment.Near;
            _sf.LineAlignment = StringAlignment.Center;

            _k = Math.Max(1f, DeviceDpi / 96f);
            LoadSprite();
            CreateSurface();
            PlaceInitial();

            _timer = new Timer();
            _timer.Interval = 33;
            _timer.Tick += OnTick;
            _nextBlink = DateTime.UtcNow.AddSeconds(2.2);
            _nextTwitch = DateTime.UtcNow.AddSeconds(3.5);
            _nextMoveUtc = DateTime.UtcNow.AddSeconds(2.0);
            _nextIdleToy = DateTime.UtcNow.AddSeconds(3.5);
            _locked = app != null && app.Settings != null && app.Settings.LockPosition;
            _edgeMode = app != null && app.Settings != null && app.Settings.EdgeHide;
            if (_edgeMode) _edgeCollapsed = true;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                // WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00080000 | 0x00000080 | 0x08000000;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        private int Pxi(float v) { return (int)Math.Round(v * _k); }

        private void CreateSurface()
        {
            if (_bmp != null) { try { _bmp.Dispose(); } catch { } }
            int w = Math.Max(1, Pxi(PW));
            int h = Math.Max(1, Pxi(PH));
            _bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            ClientSize = new Size(w, h);
        }

        private void PlaceInitial()
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int x, y;
            if (_app != null && _app.Settings != null && _app.Settings.PetX != int.MinValue && _app.Settings.PetY != int.MinValue)
            {
                x = _app.Settings.PetX;
                y = _app.Settings.PetY;
            }
            else
            {
                // 默认站在电量面板左侧靠下
                x = wa.Right - Pxi(408f + 20f) - Width;
                y = wa.Bottom - Height - Pxi(6f);
            }
            x = Math.Max(wa.Left, Math.Min(wa.Right - Width, x));
            y = Math.Max(wa.Top, Math.Min(wa.Bottom - Height, y));
            Location = new Point(x, y);
        }

        public void PrepareExit()
        {
            _allowClose = true;
            try { if (_app != null) _app.SavePetPosition(Left, Top); } catch { }
        }

        public void UpdateReadings(List<DeviceReading> readings)
        {
            _readings = readings ?? new List<DeviceReading>();
        }

        public void RefreshFromSettings()
        {
            TopMost = _app != null && _app.Settings != null && _app.Settings.TopMost;
            DateTime now = DateTime.UtcNow;
            bool locked = _app != null && _app.Settings != null && _app.Settings.LockPosition;
            if (locked)
            {
                _moving = false;
            }
            else if (_locked)
            {
                // 取消位置锁定后稍等片刻再恢复左右走动
                _nextMoveUtc = now.AddMilliseconds(_rng.Next(1500, 3200));
            }
            _locked = locked;

            bool edge = _app != null && _app.Settings != null && _app.Settings.EdgeHide;
            if (edge && !_edgeMode)
            {
                // 开启贴边隐藏：立即收起到最近的左/右边缘
                _edgeMode = true;
                _edgeCollapsed = true;
                _moving = false;
                _idleMode = 0;
                _idleModeUntil = DateTime.MinValue;
                _peekUntil = now;
            }
            else if (!edge && _edgeMode)
            {
                // 关闭贴边隐藏：恢复完整显示并继续原来的左右走动
                _edgeMode = false;
                _edgeCollapsed = false;
                Rectangle wa = Screen.FromControl(this).WorkingArea;
                int x = Math.Max(wa.Left, Math.Min(Math.Max(wa.Left, wa.Right - Width), Left));
                int y = Math.Max(wa.Top, Math.Min(Math.Max(wa.Top, wa.Bottom - Height), Top));
                Location = new Point(x, y);
                _nextMoveUtc = now.AddMilliseconds(_rng.Next(1500, 3200));
                if (_app != null) _app.SavePetPosition(x, y);
            }

            bool fsHide = _app == null || _app.Settings == null || _app.Settings.FullscreenHide;
            if (!fsHide && _fsHidden)
            {
                _fsHidden = false;
                _nextMoveUtc = now.AddSeconds(2.0);
                _nextIdleToy = now.AddSeconds(2.2);
            }
        }

        // 加载多种表情/动作的皮卡丘透明 PNG（与 exe 同目录）
        private Bitmap LoadPose(string fileName)
        {
            try
            {
                string path = Path.Combine(Application.StartupPath, fileName);
                if (!File.Exists(path)) return null;
                using (Bitmap src = new Bitmap(path))
                    return new Bitmap(src);
            }
            catch { return null; }
        }

        private void LoadSprite()
        {
            _spIdle = LoadPose("pet_idle.png");
            _spSit = LoadPose("pet_sit.png");
            _spWave = LoadPose("pet_wave.png");
            _spHappy = LoadPose("pet_happy.png");
            _spRun = LoadPose("pet_run.png");
            _spSleep = LoadPose("pet_sleep.png");
            _runFacesRight = _spRun != null;
            _sprite = LoadPose("pikachu.png");
            if (_spIdle == null) _spIdle = _sprite;
            if (_spRun == null) _spRun = _spIdle;
            if (_spSit == null) _spSit = _spIdle;
            if (_spWave == null) _spWave = _spIdle;
            if (_spHappy == null) _spHappy = _spWave;
            if (_spSleep == null) _spSleep = _spSit;
        }

        // 让皮卡丘跳一下并显示电量气泡
        public void ReactAndReport()
        {
            DateTime now = DateTime.UtcNow;
            _alertUntil = DateTime.MinValue;
            _alertLines = null;
            _happyStart = now;
            _happyUntil = now.AddSeconds(1.35);
            _bubbleUntil = now.AddSeconds(5.2);
            if (_edgeMode)
            {
                _edgeCollapsed = false;
                _peekUntil = now.AddSeconds(6.8);
            }
            _moving = false;
            _idleMode = 0;
            _idleModeUntil = DateTime.MinValue;
            _nextMoveUtc = now.AddSeconds(2.6);
            _nextIdleToy = now.AddSeconds(4.0);
            RenderFrame(now);
        }

        // 低电量提醒：用桌宠气泡显示
        public void ShowAlert(string title, string body)
        {
            List<string> lines = new List<string>();
            lines.Add(string.IsNullOrEmpty(title) ? "皮卡？" : title);
            if (!string.IsNullOrEmpty(body))
            {
                const int perLine = 13;
                string rest = body;
                int guard = 0;
                while (rest.Length > 0 && guard < 3)
                {
                    int take = Math.Min(perLine, rest.Length);
                    lines.Add(rest.Substring(0, take));
                    rest = rest.Substring(take);
                    guard++;
                }
            }
            _alertLines = lines;
            if (_edgeMode)
            {
                _edgeCollapsed = false;
                _peekUntil = DateTime.UtcNow.AddSeconds(9.8);
            }
            _alertUntil = DateTime.UtcNow.AddSeconds(9.0);
            _bubbleUntil = DateTime.MinValue;
            _moving = false;
            _idleMode = 0;
            _idleModeUntil = DateTime.MinValue;
            _nextMoveUtc = DateTime.UtcNow.AddSeconds(9.6);
            RenderFrame(DateTime.UtcNow);
        }

        // ------------------------------------------------------------------
        // 动画循环与分层绘制
        // ------------------------------------------------------------------
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _lastTick = DateTime.UtcNow;
            _timer.Start();
            RenderFrame(DateTime.UtcNow);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible && _timer != null) _timer.Start();
            else if (_timer != null) _timer.Stop();
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            _k = Math.Max(1f, DeviceDpi / 96f);
            int oldRight = Right, oldBottom = Bottom;
            CreateSurface();
            Location = new Point(oldRight - Width, oldBottom - Height);
            RenderFrame(DateTime.UtcNow);
        }

        private void OnTick(object sender, EventArgs e)
        {
            DateTime now = DateTime.UtcNow;
            double dt = (now - _lastTick).TotalSeconds;
            _lastTick = now;
            if (dt > 0 && dt < 0.5) _t += (float)dt;
            if (now >= _nextBlink)
            {
                _blinkUntil = now.AddMilliseconds(135);
                _nextBlink = now.AddMilliseconds(_rng.Next(2600, 5400));
            }
            if (now >= _nextTwitch)
            {
                _twitchUntil = now.AddMilliseconds(430);
                _nextTwitch = now.AddMilliseconds(_rng.Next(4200, 8200));
                _twitchLeft = _rng.Next(2) == 0;
            }
            UpdateMovement(now, dt);
            RenderFrame(now);
        }

        // 桌宠自主活动：走一段 → 停下休息 → 换方向继续走，碰到屏幕边缘自动掉头
        private void UpdateMovement(DateTime now, double dt)
        {
            if (_dragging) return;
            if (dt <= 0 || dt > 0.5) dt = 0.033;
            UpdateFullscreen(now);

            // 贴边隐藏模式：停在最近的屏幕左/右边缘，点击边缘标签滑出
            if (_app != null && _app.Settings != null && _app.Settings.EdgeHide)
            {
                UpdateEdge(now, dt);
                return;
            }
            if (_fsHidden)
            {
                _moving = false;
                return;
            }

            if (_app != null && _app.TrayMenu != null && _app.TrayMenu.Visible)
            {
                if (_moving) _moving = false;
                _nextMoveUtc = now.AddSeconds(2.0);
                return;
            }
            if (_app != null && _app.IsDashboardOpen && _moving)
            {
                _moving = false;
                _nextMoveUtc = now.AddSeconds(2.0);
            }
            if (now < _happyUntil) return;

            // 已锁定位置：停在原地不再自主走动，仅保留待机小动作
            if (_app != null && _app.Settings != null && _app.Settings.LockPosition)
            {
                _moving = false;
                UpdateIdleToy(now);
                return;
            }

            if (_moving && now >= _moveUntil)
            {
                _moving = false;
                _nextMoveUtc = now.AddMilliseconds(_rng.Next(1600, 4200));
                if (_app != null) _app.SavePetPosition(Left, Top);
                return;
            }
            if (!_moving)
            {
                UpdateIdleToy(now);
                if (now >= _nextMoveUtc)
                {
                    if (_idleMode == 3 && now < _idleModeUntil)
                        _nextMoveUtc = _idleModeUntil.AddMilliseconds(700);
                    else
                        StartWalk(now);
                }
            }
            if (!_moving) return;

            Rectangle wa = Screen.FromControl(this).WorkingArea;
            int minX = wa.Left;
            int maxX = Math.Max(minX, wa.Right - Width);
            if (maxX <= minX)
            {
                _moving = false;
                _nextMoveUtc = now.AddSeconds(3.0);
                return;
            }
            float step = _walkSpeed * _k * (float)dt * _walkDir;
            _walkPhase += (float)dt * 11f;
            float nx = Left + step;
            if (nx <= minX || nx >= maxX)
            {
                nx = Math.Max(minX, Math.Min(maxX, nx));
                _walkDir = -_walkDir;
                _facing = _walkDir > 0 ? 1f : -1f;
                _moveUntil = now.AddMilliseconds(_rng.Next(900, 2200));
            }
            int nxi = (int)Math.Round(nx);
            if (nxi != Left) Left = nxi;
        }

        // 全屏应用在前台时自动隐藏（整窗透明、鼠标可穿透），退出全屏后自动恢复
        private void UpdateFullscreen(DateTime now)
        {
            bool enabled = _app == null || _app.Settings == null || _app.Settings.FullscreenHide;
            if (!enabled)
            {
                if (_fsHidden)
                {
                    _fsHidden = false;
                    _nextMoveUtc = now.AddSeconds(2.0);
                    _nextIdleToy = now.AddSeconds(2.2);
                }
                return;
            }
            if (now < _nextFsCheck) return;
            _nextFsCheck = now.AddMilliseconds(400);
            bool fs = IsForegroundFullscreen();
            if (fs == _fsHidden) return;
            _fsHidden = fs;
            if (fs)
            {
                _moving = false;
                _idleMode = 0;
                _idleModeUntil = DateTime.MinValue;
            }
            else
            {
                _nextMoveUtc = now.AddSeconds(2.0);
                _nextIdleToy = now.AddSeconds(2.2);
            }
        }

        // 贴边隐藏：收起时只在屏幕左/右边缘露出标签，点击后滑出并短暂停留
        private void UpdateEdge(DateTime now, double dt)
        {
            if (_fsHidden) return;
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            int maxTop = Math.Max(wa.Top, wa.Bottom - Height);
            if (Top < wa.Top) Top = wa.Top;
            else if (Top > maxTop) Top = maxTop;

            _edgeSide = (Left + Width / 2 <= wa.Left + wa.Width / 2) ? -1 : 1;

            bool hold = _hover || _dragging
                || now < _happyUntil || now < _bubbleUntil || now < _alertUntil
                || (_app != null && _app.TrayMenu != null && _app.TrayMenu.Visible)
                || (_app != null && _app.IsDashboardOpen && !_edgeCollapsed);

            if (_edgeCollapsed)
            {
                _moving = false;
                if (_idleMode != 0)
                {
                    _idleMode = 0;
                    _idleModeUntil = DateTime.MinValue;
                }
            }
            else
            {
                UpdateIdleToy(now);
                if (!hold && now >= _peekUntil)
                {
                    _edgeCollapsed = true;
                    _idleMode = 0;
                    _idleModeUntil = DateTime.MinValue;
                }
            }

            int targetX = EdgeX(wa, _edgeSide, _edgeCollapsed);
            if (Left != targetX)
            {
                float step = 1200f * _k * (float)dt;
                int dx = targetX - Left;
                int nx = Math.Abs(dx) <= step ? targetX : Left + Math.Sign(dx) * (int)Math.Round(step);
                if (nx != Left) Left = nx;
            }
        }

        // 贴边位置：collapsed=true 时仅露出 TabW 宽的边缘标签
        private int EdgeX(Rectangle wa, int side, bool collapsed)
        {
            if (collapsed)
            {
                int tw = Math.Min(Width, Pxi(TabW));
                return side < 0 ? wa.Left - Width + tw : wa.Right - tw;
            }
            return side < 0 ? wa.Left : Math.Max(wa.Left, wa.Right - Width);
        }

        private bool EdgeAtTarget()
        {
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            return Left == EdgeX(wa, _edgeSide, _edgeCollapsed);
        }

        // 判断当前前台窗口是否覆盖整个显示器的全屏应用（排除普通最大化窗口与系统桌面）
        private static bool IsForegroundFullscreen()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            uint pid;
            GetWindowThreadProcessId(fg, out pid);
            if (pid == SelfPid) return false;
            if (!IsWindowVisible(fg) || IsIconic(fg) || IsZoomed(fg)) return false;
            StringBuilder sb = new StringBuilder(128);
            GetClassName(fg, sb, 128);
            string cls = sb.ToString();
            if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd") return false;
            RECT r;
            if (!GetWindowRect(fg, out r)) return false;
            IntPtr mon = MonitorFromWindow(fg, 2); // MONITOR_DEFAULTTONEAREST
            MONITORINFO mi = new MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            if (!GetMonitorInfo(mon, ref mi)) return false;
            RECT m = mi.rcMonitor;
            return r.Left <= m.Left + 1 && r.Top <= m.Top + 1 && r.Right >= m.Right - 1 && r.Bottom >= m.Bottom - 1;
        }

        // 待机小动作：偶尔挥手、坐下休息或打盹
        private void UpdateIdleToy(DateTime now)
        {
            if (now < _idleModeUntil) return;
            if (_idleMode != 0)
            {
                _idleMode = 0;
                _idleModeUntil = DateTime.MinValue;
            }
            if (now < _nextIdleToy) return;
            _nextIdleToy = now.AddMilliseconds(_rng.Next(3600, 7800));
            int r = _rng.Next(100);
            if (r < 30)
            {
                _idleMode = 1; // 挥手打招呼
                _idleModeUntil = now.AddMilliseconds(1500);
            }
            else if (r < 58)
            {
                _idleMode = 2; // 坐下休息
                _idleModeUntil = now.AddMilliseconds(_rng.Next(2400, 4600));
            }
            else if (r < 68)
            {
                _idleMode = 3; // 趴下打盹
                _idleModeUntil = now.AddMilliseconds(_rng.Next(5200, 8200));
            }
        }

        private void StartWalk(DateTime now)
        {
            _idleMode = 0;
            _idleModeUntil = DateTime.MinValue;
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            int minX = wa.Left;
            int maxX = Math.Max(minX, wa.Right - Width);
            bool canLeft = Left > minX + 4;
            bool canRight = Left < maxX - 4;
            if (!canLeft && !canRight)
            {
                _nextMoveUtc = now.AddSeconds(3.0);
                return;
            }
            int dir;
            if (!canLeft) dir = 1;
            else if (!canRight) dir = -1;
            else dir = _rng.Next(2) == 0 ? -1 : 1;
            _walkDir = dir;
            _facing = dir > 0 ? 1f : -1f;
            _walkSpeed = 52f + (float)_rng.NextDouble() * 30f; // 52~82 逻辑像素/秒
            _walkPhase = 0f;
            _moving = true;
            _moveUntil = now.AddMilliseconds(_rng.Next(1300, 3400));
        }

        private void RenderFrame(DateTime now)
        {
            if (_bmp == null || !IsHandleCreated) return;
            try
            {
                using (Graphics g = Graphics.FromImage(_bmp))
                {
                    g.Clear(Color.Transparent);
                    if (!_fsHidden)
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                        g.ScaleTransform(_k, _k);
                        DrawScene(g, now);
                    }
                }
                PushLayered();
            }
            catch { }
        }

        private void PushLayered()
        {
            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr hBmp = _bmp.GetHbitmap(Color.FromArgb(0));
            IntPtr old = SelectObject(memDc, hBmp);
            try
            {
                BLENDFUNCTION blend = new BLENDFUNCTION();
                blend.BlendOp = 0;
                blend.BlendFlags = 0;
                blend.SourceConstantAlpha = 255;
                blend.AlphaFormat = 1;
                POINT src = new POINT();
                POINT dst = new POINT();
                dst.X = Left;
                dst.Y = Top;
                SIZE size = new SIZE();
                size.cx = _bmp.Width;
                size.cy = _bmp.Height;
                UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2);
            }
            finally
            {
                SelectObject(memDc, old);
                DeleteObject(hBmp);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private bool ComputeWorried(out bool critical)
        {
            critical = false;
            int low = int.MaxValue;
            if (_readings != null)
            {
                for (int i = 0; i < _readings.Count; i++)
                {
                    DeviceReading d = _readings[i];
                    if (d == null || !d.HasBattery || d.Charging) continue;
                    if (!d.IsLive && !d.IsEstimated) continue;
                    if (d.Percent.Value < low) low = d.Percent.Value;
                }
            }
            if (low == int.MaxValue) return false;
            int th = _app != null && _app.Settings != null ? _app.Settings.LowThreshold : 20;
            int ct = _app != null && _app.Settings != null ? _app.Settings.CriticalThreshold : 10;
            critical = low <= ct;
            return low <= th;
        }

        private void DrawScene(Graphics g, DateTime now)
        {
            // 贴边收起完成后，只绘制露在屏幕边缘的小标签
            if (_edgeMode && _edgeCollapsed && EdgeAtTarget())
            {
                DrawEdgeTab(g, now);
                return;
            }
            if (_spIdle != null || _sprite != null)
            {
                DrawSpriteScene(g, now);
                return;
            }
            bool happy = now < _happyUntil;
            float happyP = 0f;
            if (happy)
            {
                float elapsed = (float)(now - _happyStart).TotalSeconds;
                happyP = Math.Max(0f, Math.Min(1f, elapsed / 1.05f));
            }
            float hopP = Math.Max(0f, Math.Min(1f, happyP / 0.72f));
            float jump = happy ? (float)Math.Sin(Math.PI * hopP) * 17f : 0f;
            float armRaise = happy ? (float)Math.Sin(Math.PI * Math.Min(1f, happyP / 0.9f)) : 0f;

            float bob = (float)Math.Sin(_t * 2.2) * 1.7f;
            float gy = 204f + bob - jump;
            float cx = 90f;

            bool blink = now < _blinkUntil;
            bool critical = false;
            bool worried = false;
            if (!happy) worried = ComputeWorried(out critical);

            float twitch = 0f;
            if (now < _twitchUntil)
            {
                float tp = 1f - (float)(_twitchUntil - now).TotalMilliseconds / 430f;
                twitch = (float)Math.Sin(tp * Math.PI * 2.0) * 6f;
            }
            float idleEar = (float)Math.Sin(_t * 1.6) * 1.6f;
            float earL = idleEar + (_twitchLeft ? twitch : 0f) - (worried ? 7f : 0f);
            float earR = -idleEar + (_twitchLeft ? 0f : -twitch) + (worried ? 7f : 0f);

            float wag = (float)Math.Sin(_t * 3.0) * 7.5f;
            if (happy) wag += (float)Math.Sin(_t * 16f) * 9f;
            if (worried) wag *= 0.3f;

            // 地面阴影
            float shadowScale = 1f - Math.Min(0.45f, jump / 48f);
            float sw = 80f * shadowScale;
            using (SolidBrush sh = new SolidBrush(Color.FromArgb(52, 43, 33, 24)))
                g.FillEllipse(sh, cx - sw / 2f, gy - 7f, sw, 13f);

            // 尾巴（身体左后方，火焰状闪电尾）
            DrawTail(g, cx, gy, wag);

            // 耳朵（头后方）
            DrawEar(g, cx, gy, true, earL);
            DrawEar(g, cx, gy, false, earR);

            // 头身一体的梨形身体
            DrawBody(g, cx, gy);

            // 双脚
            DrawFoot(g, cx - 25f, gy, -1f);
            DrawFoot(g, cx + 25f, gy, 1f);

            // 手臂（放在肚子两侧）
            DrawArm(g, cx, gy, -1f, armRaise);
            DrawArm(g, cx, gy, 1f, armRaise);

            // 红脸颊（参考图的大圆腮红）
            using (SolidBrush cheek = new SolidBrush(CRed))
            {
                g.FillEllipse(cheek, cx - 45.5f, gy - 92.5f, 19f, 17f);
                g.FillEllipse(cheek, cx + 26.5f, gy - 92.5f, 19f, 17f);
            }

            // 眼睛
            DrawEyes(g, cx, gy, happy, blink, worried);

            // 鼻子与嘴巴
            using (SolidBrush dark = new SolidBrush(COutline))
                g.FillEllipse(dark, cx - 1.8f, gy - 97.2f, 3.6f, 2.5f);
            DrawMouth(g, cx, gy, happy, worried);

            // 低电量汗滴
            if (worried) DrawSweat(g, cx + 47f, gy - 126f, critical ? 1.15f : 1f);

            // 开心时的电火花
            if (happy)
            {
                float sp = (float)Math.Sin(Math.PI * Math.Min(1f, happyP / 0.9f));
                if (sp > 0.15f)
                {
                    DrawSpark(g, cx - 58f, gy - 116f, 7f * sp, -18f);
                    DrawSpark(g, cx + 58f, gy - 80f, 6f * sp, 22f);
                    DrawSpark(g, cx + 52f, gy - 146f, 5.5f * sp, 8f);
                }
            }

            // 电量气泡
            DrawBubble(g, now);
        }

        // 贴边收起时的边缘标签：黄色圆角小耳朵 + 红色闪电，贴在内侧屏幕边缘
        private void DrawEdgeTab(Graphics g, DateTime now)
        {
            bool leftSide = _edgeSide < 0;
            float tw = TabW;
            float th = 78f;
            float y = (PH - th) / 2f;
            // 朝屏幕外侧多画 6 逻辑像素，让圆角被屏幕边缘裁掉，看起来自然贴在边上
            const float over = 6f;
            float rx = leftSide ? PW - tw - over : 0f;
            float rw = tw + over;
            RectangleF rect = new RectangleF(rx, y, rw, th);

            using (GraphicsPath path = TrayIconFactory.RoundRect(rect, 14f))
            {
                using (LinearGradientBrush fill = new LinearGradientBrush(rect, CYellowLight, CYellow, 90f))
                    g.FillPath(fill, path);
                // 顶部高光
                using (GraphicsPath hi = TrayIconFactory.RoundRect(new RectangleF(rect.X + 5f, rect.Y + 4f, rect.Width - 10f, 14f), 7f))
                using (SolidBrush hb = new SolidBrush(Color.FromArgb(95, 255, 255, 255)))
                    g.FillPath(hb, hi);
                using (Pen pen = new Pen(COutline, 2.2f))
                {
                    pen.LineJoin = LineJoin.Round;
                    g.DrawPath(pen, path);
                }
            }

            // 红色闪电图标（随呼吸微微缩放，提示可点击展开）
            float cxT = leftSide ? PW - tw / 2f : tw / 2f;
            float cyT = PH / 2f + 1f;
            float pulse = 0.94f + 0.06f * (float)Math.Sin(_t * 3.6f);
            PointF[] basePts = new PointF[]
            {
                new PointF(3.0f, -22f),
                new PointF(-8.5f, 2f),
                new PointF(-1.5f, 2f),
                new PointF(-4.5f, 22f),
                new PointF(8.5f, -2f),
                new PointF(1.2f, -2f)
            };
            PointF[] bolt = new PointF[basePts.Length];
            for (int i = 0; i < basePts.Length; i++)
                bolt[i] = new PointF(cxT + basePts[i].X * pulse, cyT + basePts[i].Y * pulse);
            using (SolidBrush red = new SolidBrush(CRed))
                g.FillPolygon(red, bolt);
            using (Pen outline = new Pen(COutline, 1.5f))
            {
                outline.LineJoin = LineJoin.Round;
                g.DrawPolygon(outline, bolt);
            }
        }

        // 多姿态皮卡丘桌宠：站立/挥手/坐下/打盹/奔跑/欢呼/担心，配合动作与气泡
        private void DrawSpriteScene(Graphics g, DateTime now)
        {
            bool happy = now < _happyUntil;
            float happyP = 0f;
            if (happy)
            {
                float elapsed = (float)(now - _happyStart).TotalSeconds;
                happyP = Math.Max(0f, Math.Min(1f, elapsed / 1.35f));
            }
            float hopP = Math.Max(0f, Math.Min(1f, happyP / 0.78f));
            float jump = happy ? (float)Math.Sin(Math.PI * hopP) * 18f : 0f;
            bool moving = _moving && !happy;
            float bounce = moving ? Math.Abs((float)Math.Sin(_walkPhase)) : 0f;
            bool critical = false;
            bool worried = false;
            if (!happy) worried = ComputeWorried(out critical);

            Bitmap pose;
            float targetH = 158f;
            bool fitByWidth = false;
            bool mirrorByFacing = false;
            bool sleeping = false;
            bool waving = false;
            if (happy)
            {
                // 欢呼动作两帧切换：挥手 -> 举双手 -> 挥手
                pose = happyP < 0.34f ? _spWave : (happyP < 0.68f ? _spHappy : _spWave);
                if (pose == null) pose = _spHappy ?? _spIdle ?? _sprite;
                targetH = 162f;
            }
            else if (moving)
            {
                pose = _spRun ?? _spIdle ?? _sprite;
                targetH = 150f;
                mirrorByFacing = true;
            }
            else if (worried)
            {
                pose = _spSit ?? _spIdle ?? _sprite;
                targetH = 156f;
            }
            else if (_idleMode == 1)
            {
                pose = _spWave ?? _spIdle ?? _sprite;
                targetH = 160f;
                waving = true;
            }
            else if (_idleMode == 2)
            {
                pose = _spSit ?? _spIdle ?? _sprite;
                targetH = 156f;
            }
            else if (_idleMode == 3)
            {
                pose = _spSleep ?? _spSit ?? _spIdle ?? _sprite;
                fitByWidth = true;
                sleeping = true;
            }
            else
            {
                pose = _spIdle ?? _sprite;
                targetH = 158f;
            }

            float bob;
            float rot;
            float scaleX = 1f, scaleY = 1f;
            if (happy)
            {
                bob = 0f;
                rot = (float)Math.Sin(happyP * Math.PI * 2.0) * 5.5f * (1f - happyP * 0.45f);
                float stretch = (float)Math.Sin(Math.PI * hopP);
                scaleY = 1f + 0.06f * stretch;
                scaleX = 1f - 0.04f * stretch;
            }
            else if (moving)
            {
                bob = -bounce * 4.2f;
                rot = (float)Math.Sin(_walkPhase) * 5.0f;
                scaleY = 1f + 0.04f * bounce;
                scaleX = 1f - 0.02f * bounce;
            }
            else if (sleeping)
            {
                float br = (float)Math.Sin(_t * 1.5f);
                bob = 0f;
                rot = 0f;
                scaleY = 1f + 0.028f * br;
                scaleX = 1f + 0.018f * br;
            }
            else if (waving)
            {
                bob = -(float)Math.Abs(Math.Sin(_t * 4.2f)) * 2.4f;
                rot = (float)Math.Sin(_t * 4.2f) * 2.6f;
            }
            else
            {
                bob = (float)Math.Sin(_t * 2.2f) * 1.6f;
                rot = (float)Math.Sin(_t * 1.3f) * 1.5f - (worried ? 4.0f : 0f);
            }

            // 奔跑图默认朝右，与行走方向不一致时水平镜像
            if (mirrorByFacing)
            {
                bool wantsRight = _facing > 0;
                if (wantsRight != _runFacesRight) scaleX = -scaleX;
            }

            float gy = sleeping ? 205.5f : 204f + bob - jump;
            float cx = PW / 2f;

            // 地面阴影
            float lift = happy ? jump : (moving ? bounce * 4.2f : 0f);
            float shadowScale = 1f - Math.Min(0.45f, lift / 48f);
            float sw = (sleeping ? 116f : 92f) * shadowScale;
            using (SolidBrush sh = new SolidBrush(Color.FromArgb(52, 43, 33, 24)))
                g.FillEllipse(sh, cx - sw / 2f, gy - 8f, sw, 13f);

            float aspect = pose.Width / (float)pose.Height;
            float targetW;
            float th;
            if (fitByWidth)
            {
                targetW = PW - 10f;
                th = targetW / aspect;
            }
            else
            {
                th = targetH;
                targetW = th * aspect;
                if (targetW > PW - 4f)
                {
                    targetW = PW - 4f;
                    th = targetW / aspect;
                }
            }

            GraphicsState st = g.Save();
            g.TranslateTransform(cx, gy + 2f);
            g.RotateTransform(rot);
            g.ScaleTransform(scaleX, scaleY);
            using (ImageAttributes ia = new ImageAttributes())
            {
                ia.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(pose,
                    new PointF[] { new PointF(-targetW / 2f, -th), new PointF(targetW / 2f, -th), new PointF(-targetW / 2f, 0f) },
                    new RectangleF(0, 0, pose.Width, pose.Height), GraphicsUnit.Pixel, ia);
            }
            g.Restore(st);

            // 低电量汗滴
            if (worried) DrawSweat(g, cx + 42f, gy - 124f, critical ? 1.15f : 1f);

            // 挥手时的小闪光
            if (waving)
            {
                float sp = 0.8f + 0.2f * (float)Math.Sin(_t * 8f);
                DrawSpark(g, cx + 52f, gy - 128f, 5.5f * sp, 12f);
                DrawSpark(g, cx - 54f, gy - 96f, 4.5f * sp, -16f);
            }
            // 打盹时飘出的 Zzz
            if (sleeping)
            {
                DrawZzz(g, cx + 34f, gy - 118f, 0f);
                DrawZzz(g, cx + 46f, gy - 134f, 0.35f);
                DrawZzz(g, cx + 57f, gy - 150f, 0.7f);
            }
            // 开心时的电火花
            if (happy)
            {
                float sp = (float)Math.Sin(Math.PI * Math.Min(1f, happyP / 0.92f));
                if (sp > 0.15f)
                {
                    DrawSpark(g, cx - 60f, gy - 120f, 7f * sp, -18f);
                    DrawSpark(g, cx + 58f, gy - 78f, 6f * sp, 22f);
                    DrawSpark(g, cx + 44f, gy - 152f, 5.5f * sp, 8f);
                    DrawSpark(g, cx - 56f, gy - 70f, 5f * sp, 30f);
                }
            }

            DrawBubble(g, now);
        }

        private void DrawZzz(Graphics g, float x, float y, float phase)
        {
            if (_fEmote == null) return;
            float floatY = -((_t * 5.5f + phase * 10f) % 10f);
            int alpha = 215 - (int)(((_t * 0.8f + phase) % 1f) * 85f);
            if (alpha < 85) alpha = 85;
            using (SolidBrush b = new SolidBrush(Color.FromArgb(alpha, 43, 33, 24)))
                g.DrawString("Z", _fEmote, b, x, y + floatY);
        }

        private GraphicsPath CreateBodyPath(float cx, float gy)
        {
            GraphicsPath p = new GraphicsPath();
            // 顶部圆弧头
            p.AddBezier(cx, gy - 150f, cx + 26f, gy - 150f, cx + 56f, gy - 136f, cx + 56f, gy - 112f);
            // 右脸颊到脖颈
            p.AddBezier(cx + 56f, gy - 112f, cx + 56f, gy - 96f, cx + 46f, gy - 88f, cx + 44f, gy - 80f);
            // 脖颈到右腹
            p.AddBezier(cx + 44f, gy - 80f, cx + 49f, gy - 66f, cx + 53f, gy - 48f, cx + 50f, gy - 32f);
            // 右侧到底部
            p.AddBezier(cx + 50f, gy - 32f, cx + 46f, gy - 16f, cx + 32f, gy - 8f, cx, gy - 8f);
            // 底部到左侧
            p.AddBezier(cx, gy - 8f, cx - 32f, gy - 8f, cx - 46f, gy - 16f, cx - 50f, gy - 32f);
            // 左腹到脖颈
            p.AddBezier(cx - 50f, gy - 32f, cx - 53f, gy - 48f, cx - 49f, gy - 66f, cx - 44f, gy - 80f);
            // 左脸颊到头顶
            p.AddBezier(cx - 44f, gy - 80f, cx - 46f, gy - 88f, cx - 56f, gy - 96f, cx - 56f, gy - 112f);
            p.AddBezier(cx - 56f, gy - 112f, cx - 56f, gy - 136f, cx - 26f, gy - 150f, cx, gy - 150f);
            p.CloseFigure();
            return p;
        }

        private void DrawBody(Graphics g, float cx, float gy)
        {
            using (GraphicsPath body = CreateBodyPath(cx, gy))
            {
                using (LinearGradientBrush fill = new LinearGradientBrush(
                    new PointF(cx, gy - 150f), new PointF(cx, gy - 8f),
                    Color.FromArgb(255, 231, 96), Color.FromArgb(246, 184, 8)))
                {
                    g.FillPath(fill, body);
                }
                GraphicsState st = g.Save();
                g.SetClip(body, CombineMode.Intersect);
                // 下半身暖橙阴影
                using (SolidBrush warm = new SolidBrush(Color.FromArgb(52, 232, 140, 0)))
                    g.FillEllipse(warm, cx - 62f, gy - 34f, 124f, 56f);
                // 左上柔和高光
                using (SolidBrush hi = new SolidBrush(Color.FromArgb(62, 255, 250, 200)))
                    g.FillEllipse(hi, cx - 42f, gy - 140f, 36f, 34f);
                g.Restore(st);
                using (Pen pen = new Pen(COutline, 2.3f))
                {
                    pen.LineJoin = LineJoin.Round;
                    g.DrawPath(pen, body);
                }
            }
        }

        private void DrawTail(Graphics g, float cx, float gy, float wagDeg)
        {
            GraphicsState st = g.Save();
            // 参考图：尾巴在身体左后方，根部棕色、整体闪电折线
            g.TranslateTransform(cx - 31f, gy - 32f);
            g.RotateTransform(-31f + wagDeg);
            float w = 48f, h = 70f;
            float[] nx = new float[] { 0.58f, 0.10f, 0.43f, 0.25f, 0.90f, 0.56f };
            float[] ny = new float[] { 0.00f, 0.55f, 0.55f, 1.00f, 0.40f, 0.40f };
            PointF[] pts = new PointF[nx.Length];
            for (int i = 0; i < nx.Length; i++)
                pts[i] = new PointF(-(nx[i] * w - 0.25f * w), ny[i] * h - h);
            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddPolygon(pts);
                using (SolidBrush y = new SolidBrush(Color.FromArgb(255, 216, 48)))
                    g.FillPath(y, path);
                // 尾巴根部棕色
                GraphicsState clipSt = g.Save();
                g.SetClip(path, CombineMode.Intersect);
                using (SolidBrush brown = new SolidBrush(CBrown))
                    g.FillRectangle(brown, -70f, -20f, 110f, 45f);
                g.Restore(clipSt);
                using (Pen pen = new Pen(COutline, 2.3f))
                {
                    pen.LineJoin = LineJoin.Round;
                    g.DrawPath(pen, path);
                }
            }
            g.Restore(st);
        }

        private void DrawFoot(Graphics g, float fx, float gy, float dir)
        {
            RectangleF foot = new RectangleF(fx - 13f, gy - 10.5f, 26f, 12f);
            using (SolidBrush y = new SolidBrush(Color.FromArgb(255, 214, 44)))
                g.FillEllipse(y, foot);
            using (Pen pen = new Pen(COutline, 2.1f))
            {
                g.DrawEllipse(pen, foot);
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.Width = 1.4f;
                // 三个小脚趾
                g.DrawLine(pen, fx + dir * 2.6f, gy - 1.5f, fx + dir * 6.8f, gy - 2.6f);
                g.DrawLine(pen, fx + dir * 4.2f, gy - 1.6f, fx + dir * 8.0f, gy - 0.8f);
                g.DrawLine(pen, fx + dir * 1.0f, gy - 4.4f, fx + dir * 4.4f, gy - 5.2f);
            }
        }

        private void DrawArm(Graphics g, float cx, float gy, float side, float raise)
        {
            float sx = cx + side * 35f;
            float sy = gy - 62f;
            float ex = cx + side * (22f + 12f * raise);
            float ey = gy - 45f - 25f * raise;
            using (Pen outer = new Pen(COutline, 11f))
            using (Pen inner = new Pen(Color.FromArgb(255, 214, 44), 7f))
            {
                outer.StartCap = LineCap.Round; outer.EndCap = LineCap.Round;
                inner.StartCap = LineCap.Round; inner.EndCap = LineCap.Round;
                g.DrawLine(outer, sx, sy, ex, ey);
                g.DrawLine(inner, sx, sy, ex, ey);
            }
            // 小手爪上的指缝线
            using (Pen pen = new Pen(COutline, 1.4f))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                g.DrawLine(pen, ex + side * -1.5f, ey + 1.5f, ex + side * 2.0f, ey + 3.8f);
                g.DrawLine(pen, ex + side * 1.5f, ey - 0.2f, ex + side * 4.2f, ey + 1.8f);
            }
        }

        private static PointF Lerp(PointF a, PointF b, float t)
        {
            return new PointF(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        }

        private void DrawEar(Graphics g, float cx, float gy, bool left, float rotateDeg)
        {
            // 参考图：左耳向左侧横伸、右耳向右上竖起，耳尖黑褐色
            PointF baseIn, baseOut, tip;
            if (left)
            {
                baseIn = new PointF(cx - 18f, gy - 140f);
                baseOut = new PointF(cx - 44f, gy - 121f);
                tip = new PointF(cx - 72f, gy - 131f);
            }
            else
            {
                baseIn = new PointF(cx + 18f, gy - 140f);
                baseOut = new PointF(cx + 43f, gy - 126f);
                tip = new PointF(cx + 55f, gy - 183f);
            }
            PointF pivot = new PointF((baseIn.X + baseOut.X) / 2f, (baseIn.Y + baseOut.Y) / 2f);
            GraphicsState st = g.Save();
            g.TranslateTransform(pivot.X, pivot.Y);
            g.RotateTransform(rotateDeg);
            g.TranslateTransform(-pivot.X, -pivot.Y);

            PointF t1 = Lerp(tip, baseIn, 0.36f);
            PointF t2 = Lerp(tip, baseOut, 0.36f);
            using (SolidBrush y = new SolidBrush(Color.FromArgb(255, 217, 48)))
                g.FillPolygon(y, new PointF[] { baseIn, tip, baseOut });
            using (SolidBrush black = new SolidBrush(COutline))
                g.FillPolygon(black, new PointF[] { tip, t1, t2 });
            using (GraphicsPath ep = new GraphicsPath())
            using (Pen pen = new Pen(COutline, 2.3f))
            {
                pen.LineJoin = LineJoin.Round;
                ep.AddLines(new PointF[] { baseIn, tip, baseOut });
                g.DrawPath(pen, ep);
            }
            g.Restore(st);
        }

        private void DrawEyes(Graphics g, float cx, float gy, bool happy, bool blink, bool worried)
        {
            float ey = gy - 108f;
            float eL = cx - 17f, eR = cx + 17f;
            if (happy)
            {
                using (Pen pen = new Pen(COutline, 2.9f))
                {
                    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                    g.DrawArc(pen, eL - 6.5f, ey - 4f, 13f, 9f, 200, 140);
                    g.DrawArc(pen, eR - 6.5f, ey - 4f, 13f, 9f, 200, 140);
                }
                return;
            }
            if (blink)
            {
                using (Pen pen = new Pen(COutline, 2.4f))
                {
                    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                    g.DrawArc(pen, eL - 6.2f, ey - 1f, 12.4f, 5.5f, 15, 150);
                    g.DrawArc(pen, eR - 6.2f, ey - 1f, 12.4f, 5.5f, 15, 150);
                }
                return;
            }
            // 参考图：大而圆的黑眼睛 + 左上大高光 + 右下小高光
            using (SolidBrush black = new SolidBrush(COutline))
            using (SolidBrush white = new SolidBrush(Color.White))
            {
                g.FillEllipse(black, eL - 6.5f, ey - 8f, 13f, 16f);
                g.FillEllipse(black, eR - 6.5f, ey - 8f, 13f, 16f);
                g.FillEllipse(white, eL - 4.9f, ey - 5.4f, 4.7f, 5.2f);
                g.FillEllipse(white, eR - 4.9f, ey - 5.4f, 4.7f, 5.2f);
                g.FillEllipse(white, eL + 2.3f, ey + 2.0f, 2.1f, 2.1f);
                g.FillEllipse(white, eR + 2.3f, ey + 2.0f, 2.1f, 2.1f);
            }
            if (worried)
            {
                using (Pen pen = new Pen(COutline, 1.8f))
                {
                    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, eL - 7f, ey - 13f, eL + 2f, ey - 10.5f);
                    g.DrawLine(pen, eR + 7f, ey - 13f, eR - 2f, ey - 10.5f);
                }
            }
        }

        private void DrawMouth(Graphics g, float cx, float gy, bool happy, bool worried)
        {
            if (worried && !happy)
            {
                using (Pen pen = new Pen(COutline, 1.9f))
                {
                    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, cx, gy - 88f, cx, gy - 85f);
                    g.DrawArc(pen, cx - 6f, gy - 87f, 12f, 8f, 200, 140);
                }
                return;
            }
            // 参考图：张开的笑嘴 + 粉色舌头
            float mx = happy ? 11.6f : 10.8f;
            float topY = gy - 94.5f;
            float botY = happy ? gy - 72.5f : gy - 75f;
            using (GraphicsPath mp = new GraphicsPath())
            {
                mp.AddBezier(cx - mx, topY, cx - 5f, topY + 2.4f, cx + 5f, topY + 2.4f, cx + mx, topY);
                mp.AddBezier(cx + mx, topY, cx + mx + 1f, topY + 11f, cx + 6f, botY, cx, botY);
                mp.AddBezier(cx, botY, cx - 6f, botY, cx - mx - 1f, topY + 11f, cx - mx, topY);
                mp.CloseFigure();
                using (SolidBrush dark = new SolidBrush(Color.FromArgb(124, 34, 38)))
                    g.FillPath(dark, mp);
                GraphicsState st = g.Save();
                g.SetClip(mp, CombineMode.Intersect);
                using (SolidBrush tongue = new SolidBrush(Color.FromArgb(246, 112, 126)))
                    g.FillEllipse(tongue, cx - 6.3f, botY - 8.4f, 12.6f, 11f);
                using (SolidBrush tongueHi = new SolidBrush(Color.FromArgb(110, 255, 160, 172)))
                    g.FillEllipse(tongueHi, cx - 3.2f, botY - 6.8f, 6.4f, 5.2f);
                g.Restore(st);
                using (Pen pen = new Pen(COutline, 2.0f))
                {
                    pen.LineJoin = LineJoin.Round;
                    g.DrawPath(pen, mp);
                }
            }
        }

        private void DrawSweat(Graphics g, float x, float y, float s)
        {
            using (SolidBrush b = new SolidBrush(CSweat))
            using (Pen p = new Pen(Color.FromArgb(56, 130, 190), 1.2f))
            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddEllipse(x - 3.2f * s, y - 1.0f * s, 6.4f * s, 7.6f * s);
                path.AddPolygon(new PointF[]
                {
                    new PointF(x, y - 6.4f * s),
                    new PointF(x - 2.9f * s, y + 0.6f * s),
                    new PointF(x + 2.9f * s, y + 0.6f * s)
                });
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }
        }

        private void DrawSpark(Graphics g, float x, float y, float r, float angleDeg)
        {
            if (r <= 0.8f) return;
            GraphicsState st = g.Save();
            g.TranslateTransform(x, y);
            g.RotateTransform(angleDeg);
            PointF[] pts = new PointF[8];
            for (int i = 0; i < 8; i++)
            {
                double a = i * Math.PI / 4.0;
                float rr = (i % 2 == 0) ? r : r * 0.36f;
                pts[i] = new PointF((float)Math.Cos(a) * rr, (float)Math.Sin(a) * rr);
            }
            using (SolidBrush b = new SolidBrush(Color.FromArgb(255, 248, 205)))
            using (Pen p = new Pen(COutline, 1.3f))
            {
                p.LineJoin = LineJoin.Round;
                g.FillPolygon(b, pts);
                g.DrawPolygon(p, pts);
            }
            g.Restore(st);
        }

        private static string ShortDeviceName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "设备";
            if (name.StartsWith("迈从 K980", StringComparison.Ordinal)) return "迈从 K980";
            if (name.Length > 9) return name.Substring(0, 8) + "…";
            return name;
        }

        private List<string> BuildBubbleLines()
        {
            List<string> lines = new List<string>();
            lines.Add("皮卡皮卡！电量报告");
            if (_readings == null || _readings.Count == 0)
            {
                lines.Add("暂未发现无线键鼠");
                return lines;
            }
            int added = 0;
            for (int i = 0; i < _readings.Count && added < 2; i++)
            {
                DeviceReading d = _readings[i];
                if (d == null) continue;
                string nm = ShortDeviceName(d.DisplayName);
                string val;
                if (d.IsEstimated)
                {
                    val = d.Percent.Value + "% 估算";
                }
                else if (d.HasBattery)
                {
                    val = d.Percent.Value + "%";
                    if (d.Charging) val += " 充电中";
                    else if (!d.IsLive) val += " 缓存";
                }
                else
                {
                    val = "未上报";
                }
                lines.Add(nm + "：" + val);
                added++;
            }
            return lines;
        }

        private void DrawBubble(Graphics g, DateTime now)
        {
            List<string> lines;
            if (now < _alertUntil && _alertLines != null)
                lines = _alertLines;
            else if (now < _bubbleUntil)
                lines = BuildBubbleLines();
            else
                return;
            float bw = 164f, bx = (PW - bw) / 2f, by = 3f;
            float padX = 8f, padY = 7f, lineH = 15.2f;
            float bh = padY * 2f + lines.Count * lineH;
            float cx = PW / 2f;

            // 小尾巴 + 气泡
            PointF[] tail = new PointF[]
            {
                new PointF(cx - 7f, by + bh - 1f),
                new PointF(cx, by + bh + 9.5f),
                new PointF(cx + 7f, by + bh - 1f)
            };
            using (SolidBrush cream = new SolidBrush(CCream))
            {
                g.FillPolygon(cream, tail);
                using (GraphicsPath bp = TrayIconFactory.RoundRect(new RectangleF(bx, by, bw, bh), 12f))
                    g.FillPath(cream, bp);
            }
            using (Pen pen = new Pen(COutline, 1.9f))
            {
                pen.LineJoin = LineJoin.Round;
                using (GraphicsPath bp = TrayIconFactory.RoundRect(new RectangleF(bx, by, bw, bh), 12f))
                    g.DrawPath(pen, bp);
                using (GraphicsPath tp = new GraphicsPath())
                {
                    tp.AddLines(tail);
                    g.DrawPath(pen, tp);
                }
            }
            for (int i = 0; i < lines.Count; i++)
            {
                Font f = i == 0 ? _fBubbleBold : _fBubble;
                Color c = i == 0 ? CTextRed : CText;
                using (SolidBrush b = new SolidBrush(c))
                {
                    RectangleF r = new RectangleF(bx + padX, by + padY + i * lineH, bw - padX * 2f, lineH);
                    g.DrawString(lines[i], f, b, r, _sf);
                }
            }
        }

        // ------------------------------------------------------------------
        // 鼠标交互
        // ------------------------------------------------------------------
        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                // 贴边收起状态：点击只负责展开，不进入拖动
                if (_edgeMode && _edgeCollapsed) return;
                _dragging = true;
                _dragMoved = false;
                _moving = false;
                _idleMode = 0;
                _idleModeUntil = DateTime.MinValue;
                _nextIdleToy = DateTime.UtcNow.AddSeconds(3.5);
                _dragStartScreen = Cursor.Position;
                _dragStartForm = Location;
                Capture = true;
            }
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
                    Location = new Point(_dragStartForm.X + dx, _dragStartForm.Y + dy);
                }
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Right)
            {
                if (_app != null && _app.TrayMenu != null)
                {
                    try { _app.TrayMenu.Show(this, new Point(e.X, e.Y)); } catch { }
                }
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            if (_dragging)
            {
                _dragging = false;
                Capture = false;
                if (_dragMoved)
                {
                    ClampToWorkingArea();
                    if (_app != null) _app.SavePetPosition(Left, Top);
                    _dragMoved = false;
                    _nextMoveUtc = DateTime.UtcNow.AddMilliseconds(_rng.Next(1500, 3200));
                    if (_edgeMode) _peekUntil = DateTime.UtcNow.AddSeconds(5.5);
                    return;
                }
            }
            DateTime now = DateTime.UtcNow;
            if (_edgeMode && _edgeCollapsed)
            {
                // 点击边缘标签：滑出桌宠并显示电量气泡，稍后自动收回
                _lastClickUtc = DateTime.MinValue;
                _edgeCollapsed = false;
                _peekUntil = now.AddSeconds(6.8);
                ReactAndReport();
                return;
            }
            bool doubleClick = (now - _lastClickUtc).TotalMilliseconds <= SystemInformation.DoubleClickTime
                && Math.Abs(e.X - _lastClickPoint.X) <= SystemInformation.DoubleClickSize.Width
                && Math.Abs(e.Y - _lastClickPoint.Y) <= SystemInformation.DoubleClickSize.Height;
            if (doubleClick)
            {
                _lastClickUtc = DateTime.MinValue;
                if (_edgeMode) _peekUntil = now.AddSeconds(6.5);
                if (_app != null) _app.ShowDashboard();
                return;
            }
            _lastClickUtc = now;
            _lastClickPoint = e.Location;
            ReactAndReport();
        }

        private void ClampToWorkingArea()
        {
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            int x = Math.Max(wa.Left, Math.Min(wa.Right - Width, Left));
            int y = Math.Max(wa.Top, Math.Min(wa.Bottom - Height, Top));
            if (x != Left || y != Top) Location = new Point(x, y);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e) { }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { if (_timer != null) { _timer.Stop(); _timer.Dispose(); } } catch { }
                try { if (_bmp != null) { _bmp.Dispose(); _bmp = null; } } catch { }
                try { if (_sprite != null) { _sprite.Dispose(); _sprite = null; } } catch { }
                try { if (_spIdle != null) { _spIdle.Dispose(); _spIdle = null; } } catch { }
                try { if (_spSit != null) { _spSit.Dispose(); _spSit = null; } } catch { }
                try { if (_spWave != null) { _spWave.Dispose(); _spWave = null; } } catch { }
                try { if (_spHappy != null) { _spHappy.Dispose(); _spHappy = null; } } catch { }
                try { if (_spRun != null) { _spRun.Dispose(); _spRun = null; } } catch { }
                try { if (_spSleep != null) { _spSleep.Dispose(); _spSleep = null; } } catch { }
                try { if (_fBubble != null) _fBubble.Dispose(); } catch { }
                try { if (_fBubbleBold != null) _fBubbleBold.Dispose(); } catch { }
                try { if (_fEmote != null) _fEmote.Dispose(); } catch { }
                try { if (_sf != null) _sf.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }
    }
}
