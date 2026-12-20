using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PeripheralBattery
{
    // 桌宠模式控制器：只保留桌面皮卡丘，不再显示电量面板与托盘图标
    public class AppController : IDisposable
    {
        private class AlertState
        {
            public bool LowNotified;
            public bool CriticalNotified;
        }

        public readonly AppSettings Settings;
        public readonly DeviceMonitor Monitor;
        public PetForm Pet;
        public DashboardForm Dashboard;
        public ContextMenuStrip TrayMenu { get { return _menu; } }
        public bool IsDashboardOpen
        {
            get { return Dashboard != null && !Dashboard.IsDisposed && Dashboard.Visible; }
        }

        private readonly EstimateTracker _estimates;
        private List<DeviceReading> _latestReadings = new List<DeviceReading>();
        private DateTime _latestFinished = DateTime.MinValue;
        private ContextMenuStrip _menu;
        private ToolStripMenuItem _miReport;
        private ToolStripMenuItem _miRefresh;
        private ToolStripMenuItem _miTopMost;
        private ToolStripMenuItem _miLockPosition;
        private ToolStripMenuItem _miEdgeHide;
        private ToolStripMenuItem _miFullscreenHide;
        private ToolStripMenuItem _miAutoStart;
        private ToolStripMenuItem _miNotify;
        private ToolStripMenuItem _miRefreshInterval;
        private ToolStripMenuItem _miLowThreshold;
        private ToolStripMenuItem _miEstimateCalibrate;
        private ToolStripMenuItem _miEstimateFull;
        private readonly ToolStripMenuItem[] _refreshItems = new ToolStripMenuItem[4];
        private readonly ToolStripMenuItem[] _lowItems = new ToolStripMenuItem[2];
        private readonly ToolStripMenuItem[] _fullHourItems = new ToolStripMenuItem[3];
        private readonly int[] _refreshValues = new int[] { 10, 15, 30, 60 };
        private readonly int[] _lowValues = new int[] { 20, 30 };
        private readonly int[] _fullHourValues = new int[] { 60, 100, 150 };
        private readonly Dictionary<string, AlertState> _alerts = new Dictionary<string, AlertState>();
        private readonly EventWaitHandle _showEvent;
        private RegisteredWaitHandle _showRegistration;
        private bool _exiting;
        private bool _disposed;

        public AppController(AppSettings settings, EventWaitHandle showEvent)
        {
            Settings = settings;
            _showEvent = showEvent;
            Monitor = new DeviceMonitor();
            Monitor.Updated += OnMonitorUpdated;
            _estimates = new EstimateTracker();

            BuildMenu();

            Pet = new PetForm(this);
            Pet.TopMost = Settings.TopMost;

            SyncMenu();
            ApplyAutoStart();

            Monitor.Start(Settings.RefreshSeconds);
            try { Pet.Show(); } catch { }
            RequestRefresh();

            if (_showEvent != null)
            {
                _showRegistration = ThreadPool.RegisterWaitForSingleObject(_showEvent,
                    delegate
                    {
                        try
                        {
                            if (_exiting) return;
                            if (Pet != null && !Pet.IsDisposed && Pet.IsHandleCreated)
                                Pet.BeginInvoke((MethodInvoker)ShowDashboard);
                        }
                        catch { }
                    }, null, Timeout.Infinite, false);
            }
        }

        // ------------------------------------------------------------------
        // 桌宠入口
        // ------------------------------------------------------------------
        public void ShowPetReport()
        {
            if (_exiting) return;
            if (Pet != null && !Pet.IsDisposed)
            {
                Pet.TopMost = Settings.TopMost;
                try { Pet.BringToFront(); } catch { }
                Pet.ReactAndReport();
            }
            SyncMenu();
        }

        // 双击桌宠 / 右键“电量仪表盘”打开仪表盘
        public void ShowDashboard()
        {
            if (_exiting) return;
            if (Dashboard == null || Dashboard.IsDisposed)
                Dashboard = new DashboardForm(this);
            Dashboard.SetData(_latestReadings, _latestFinished);
            Dashboard.SetRefreshing(Monitor.IsRefreshing);
            Dashboard.TopMost = Settings.TopMost;
            Dashboard.ShowCentered();
            SyncMenu();
        }

        // 兼容旧面板调用
        public void ShowPanel() { ShowPetReport(); }
        public void HidePanel() { }
        public void TogglePanel() { ShowDashboard(); }
        public void HideToTrayWithHint() { }

        // 仪表盘里的刷新按钮调用
        public void RefreshFromDashboard()
        {
            RequestRefresh();
        }

        public void RequestRefresh()
        {
            if (_exiting) return;
            if (Monitor.IsRefreshing) return;
            if (Monitor.RefreshAsync())
            {
                if (Dashboard != null && !Dashboard.IsDisposed)
                    Dashboard.SetRefreshing(true);
            }
        }

        public void ApplySettings(bool save)
        {
            if (save) SettingsStore.Save(Settings);
            _alerts.Clear();
            if (Pet != null && !Pet.IsDisposed)
            {
                Pet.RefreshFromSettings();
                Pet.UpdateReadings(_latestReadings);
            }
            if (Dashboard != null && !Dashboard.IsDisposed)
                Dashboard.RefreshSettings();
            Monitor.SetInterval(Settings.RefreshSeconds);
            ApplyAutoStart();
            SyncMenu();
            if (_latestReadings != null && _latestReadings.Count > 0)
                HandleUpdated(_latestReadings, _latestFinished);
        }

        public void CalibrateEstimate(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId)) return;
            _estimates.SetFull(deviceId);
            if (_latestReadings != null && _latestReadings.Count > 0)
                HandleUpdated(_latestReadings, _latestFinished);
        }

        public void SaveWindowPosition(int x, int y)
        {
            Settings.WindowX = x;
            Settings.WindowY = y;
            SettingsStore.Save(Settings);
        }

        public void SavePetPosition(int x, int y)
        {
            Settings.PetX = x;
            Settings.PetY = y;
            SettingsStore.Save(Settings);
        }

        public void ExitApp()
        {
            if (_exiting) return;
            _exiting = true;
            Dispose();
            try { Application.ExitThread(); } catch { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { if (_showRegistration != null) _showRegistration.Unregister(null); } catch { }
            _showRegistration = null;
            try
            {
                if (Dashboard != null)
                {
                    Dashboard.PrepareExit();
                    Dashboard.Close();
                    Dashboard.Dispose();
                    Dashboard = null;
                }
            }
            catch { }
            try
            {
                if (Pet != null)
                {
                    Pet.PrepareExit();
                    Pet.Close();
                    Pet.Dispose();
                    Pet = null;
                }
            }
            catch { }
            try { Monitor.Dispose(); } catch { }
            try { _estimates.Dispose(); } catch { }
            try { if (_menu != null) { _menu.Dispose(); _menu = null; } } catch { }
        }

        // ------------------------------------------------------------------
        // 桌宠右键菜单
        // ------------------------------------------------------------------
        private void BuildMenu()
        {
            _menu = new ContextMenuStrip();
            _menu.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular);
            _menu.BackColor = Color.FromArgb(255, 253, 244);
            _menu.ForeColor = Color.FromArgb(43, 33, 24);
            _menu.ShowCheckMargin = true;
            _menu.ShowImageMargin = false;
            _menu.Renderer = new DarkMenuRenderer();
            _menu.Opening += delegate { SyncMenu(); };

            _miReport = NewItem("电量仪表盘", delegate { ShowDashboard(); });
            _miRefresh = NewItem("立即刷新", delegate { RequestRefresh(); });
            _menu.Items.Add(new ToolStripSeparator());
            _miTopMost = NewItem("始终置顶", delegate { ToggleSetting("topmost"); });
            _miLockPosition = NewItem("锁定位置（原地不动）", delegate { ToggleSetting("lockpos"); });
            _miEdgeHide = NewItem("贴边隐藏（点击展开）", delegate { ToggleSetting("edgehide"); });
            _miFullscreenHide = NewItem("全屏时自动隐藏", delegate { ToggleSetting("fshide"); });
            _miAutoStart = NewItem("开机自动启动", delegate { ToggleSetting("autostart"); });
            _miNotify = NewItem("低电量提醒", delegate { ToggleSetting("notify"); });

            _miRefreshInterval = new ToolStripMenuItem("刷新间隔");
            StyleItem(_miRefreshInterval);
            for (int i = 0; i < _refreshValues.Length; i++)
            {
                int sec = _refreshValues[i];
                ToolStripMenuItem it = new ToolStripMenuItem(sec + " 秒");
                StyleItem(it);
                it.Click += delegate { Settings.RefreshSeconds = sec; ApplySettings(true); };
                _refreshItems[i] = it;
                _miRefreshInterval.DropDownItems.Add(it);
            }
            StyleSubMenu(_miRefreshInterval);
            _menu.Items.Add(_miRefreshInterval);

            _miLowThreshold = new ToolStripMenuItem("提醒阈值");
            StyleItem(_miLowThreshold);
            for (int i = 0; i < _lowValues.Length; i++)
            {
                int val = _lowValues[i];
                ToolStripMenuItem it = new ToolStripMenuItem(val + "%");
                StyleItem(it);
                it.Click += delegate { Settings.LowThreshold = val; ApplySettings(true); };
                _lowItems[i] = it;
                _miLowThreshold.DropDownItems.Add(it);
            }
            StyleSubMenu(_miLowThreshold);
            _menu.Items.Add(_miLowThreshold);

            _miEstimateCalibrate = NewItem("充满电了，开始估算", delegate { CalibrateUnreportedDevices(); });

            _miEstimateFull = new ToolStripMenuItem("估算满电续航");
            StyleItem(_miEstimateFull);
            for (int i = 0; i < _fullHourValues.Length; i++)
            {
                int hours = _fullHourValues[i];
                ToolStripMenuItem it = new ToolStripMenuItem(hours + " 小时");
                StyleItem(it);
                it.Click += delegate { Settings.EstimateFullHours = hours; ApplySettings(true); };
                _fullHourItems[i] = it;
                _miEstimateFull.DropDownItems.Add(it);
            }
            StyleSubMenu(_miEstimateFull);
            _menu.Items.Add(_miEstimateFull);

            _menu.Items.Add(new ToolStripSeparator());
            NewItem("退出", delegate { ExitApp(); });
        }

        private ToolStripMenuItem NewItem(string text, EventHandler onClick)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text);
            StyleItem(item);
            item.Click += onClick;
            _menu.Items.Add(item);
            return item;
        }

        private void StyleItem(ToolStripMenuItem item)
        {
            item.ForeColor = Color.FromArgb(43, 33, 24);
            item.Padding = new Padding(2, 3, 10, 3);
        }

        private void StyleSubMenu(ToolStripMenuItem parent)
        {
            ToolStripDropDownMenu dd = parent.DropDown as ToolStripDropDownMenu;
            if (dd == null) return;
            dd.BackColor = Color.FromArgb(255, 253, 244);
            dd.ForeColor = Color.FromArgb(43, 33, 24);
            dd.ShowCheckMargin = true;
            dd.ShowImageMargin = false;
            dd.Renderer = new DarkMenuRenderer();
        }

        private void ToggleSetting(string key)
        {
            if (key == "topmost") Settings.TopMost = !Settings.TopMost;
            else if (key == "lockpos") Settings.LockPosition = !Settings.LockPosition;
            else if (key == "edgehide") Settings.EdgeHide = !Settings.EdgeHide;
            else if (key == "fshide") Settings.FullscreenHide = !Settings.FullscreenHide;
            else if (key == "autostart") Settings.AutoStart = !Settings.AutoStart;
            else if (key == "notify") Settings.Notifications = !Settings.Notifications;
            ApplySettings(true);
        }

        private void SyncMenu()
        {
            if (_menu == null) return;
            if (_miRefresh != null) _miRefresh.Enabled = !Monitor.IsRefreshing;
            if (_miTopMost != null) _miTopMost.Checked = Settings.TopMost;
            if (_miLockPosition != null) _miLockPosition.Checked = Settings.LockPosition;
            if (_miEdgeHide != null) _miEdgeHide.Checked = Settings.EdgeHide;
            if (_miFullscreenHide != null) _miFullscreenHide.Checked = Settings.FullscreenHide;
            if (_miAutoStart != null) _miAutoStart.Checked = Settings.AutoStart;
            if (_miNotify != null) _miNotify.Checked = Settings.Notifications;
            for (int i = 0; i < _refreshItems.Length; i++)
            {
                if (_refreshItems[i] != null) _refreshItems[i].Checked = Settings.RefreshSeconds == _refreshValues[i];
            }
            for (int i = 0; i < _lowItems.Length; i++)
            {
                if (_lowItems[i] != null) _lowItems[i].Checked = Settings.LowThreshold == _lowValues[i];
            }
            bool hasUnreported = false;
            for (int i = 0; i < _latestReadings.Count; i++)
            {
                if (!_latestReadings[i].HasBattery) { hasUnreported = true; break; }
            }
            if (_miEstimateCalibrate != null) _miEstimateCalibrate.Enabled = hasUnreported;
            int curFull = SettingsStore.NormalizeEstimateHours(Settings.EstimateFullHours);
            for (int i = 0; i < _fullHourItems.Length; i++)
            {
                if (_fullHourItems[i] != null) _fullHourItems[i].Checked = curFull == _fullHourValues[i];
            }
        }

        private void CalibrateUnreportedDevices()
        {
            bool any = false;
            for (int i = 0; i < _latestReadings.Count; i++)
            {
                DeviceReading d = _latestReadings[i];
                if (d.HasBattery) continue;
                CalibrateEstimate(d.Id);
                any = true;
            }
            if (!any) return;
            if (Pet != null && !Pet.IsDisposed) Pet.ReactAndReport();
            SyncMenu();
        }

        private void ApplyAutoStart()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key == null) return;
                    if (Settings.AutoStart)
                    {
                        string cmd = "\"" + Application.ExecutablePath + "\" --autostart";
                        key.SetValue("PeripheralBattery", cmd, RegistryValueKind.String);
                    }
                    else
                    {
                        key.DeleteValue("PeripheralBattery", false);
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Write("AutoStart: " + ex.Message);
            }
        }

        // ------------------------------------------------------------------
        // 刷新结果与提醒
        // ------------------------------------------------------------------
        private void OnMonitorUpdated(List<DeviceReading> readings, DateTime finished)
        {
            try
            {
                if (_exiting) return;
                if (Pet == null || Pet.IsDisposed || !Pet.IsHandleCreated) return;
                Pet.BeginInvoke((MethodInvoker)delegate
                {
                    if (_exiting) return;
                    HandleUpdated(readings, finished);
                });
            }
            catch { }
        }

        private void HandleUpdated(List<DeviceReading> readings, DateTime finished)
        {
            _latestReadings = readings ?? new List<DeviceReading>();
            _latestFinished = finished;
            _estimates.Apply(_latestReadings, Settings.EstimateFullHours);
            if (Pet != null && !Pet.IsDisposed) Pet.UpdateReadings(_latestReadings);
            if (Dashboard != null && !Dashboard.IsDisposed)
            {
                Dashboard.SetData(_latestReadings, _latestFinished);
                Dashboard.SetRefreshing(false);
            }
            EvaluateAlerts(_latestReadings);
            SyncMenu();
        }

        private void EvaluateAlerts(List<DeviceReading> readings)
        {
            if (!Settings.Notifications) return;
            int low = Settings.LowThreshold;
            int crit = Settings.CriticalThreshold;
            for (int i = 0; i < readings.Count; i++)
            {
                DeviceReading d = readings[i];
                if (!d.HasBattery) continue;
                AlertState st;
                if (!_alerts.TryGetValue(d.Id, out st))
                {
                    st = new AlertState();
                    _alerts[d.Id] = st;
                }
                int p = d.Percent.Value;
                if (d.Charging)
                {
                    st.LowNotified = false;
                    st.CriticalNotified = false;
                    continue;
                }
                if (!d.IsLive && !d.IsEstimated) continue; // 缓存值不触发提醒，避免误报；估算值允许提醒

                if (p > low + 5) st.LowNotified = false;
                if (p > crit + 5) st.CriticalNotified = false;

                if (p <= crit)
                {
                    if (!st.CriticalNotified)
                    {
                        st.CriticalNotified = true;
                        st.LowNotified = true;
                        if (d.IsEstimated)
                            Notify("估算电量告急！", string.Format("{0} 估算剩余 {1}%（按使用时长推算），请立即充电。", d.DisplayName, p), ToolTipIcon.Error);
                        else
                            Notify("电量告急！", string.Format("{0} 剩余 {1}%，请立即充电！", d.DisplayName, p), ToolTipIcon.Error);
                    }
                }
                else if (p <= low)
                {
                    if (!st.LowNotified)
                    {
                        st.LowNotified = true;
                        if (d.IsEstimated)
                            Notify("估算电量偏低", string.Format("{0} 估算剩余 {1}%（按使用时长推算），建议及时充电。", d.DisplayName, p), ToolTipIcon.Warning);
                        else
                            Notify("电量偏低", string.Format("{0} 剩余 {1}%，建议及时充电。", d.DisplayName, p), ToolTipIcon.Warning);
                    }
                }
            }
        }

        private void Notify(string title, string body, ToolTipIcon icon)
        {
            if (!Settings.Notifications) return;
            if (Pet == null || Pet.IsDisposed) return;
            try { Pet.ShowAlert(title, body); } catch { }
        }

        // ------------------------------------------------------------------
        // 皮卡丘风格菜单绘制
        // ------------------------------------------------------------------
        private class DarkColorTable : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Color.FromArgb(255, 253, 244); } }
            public override Color MenuBorder { get { return Color.FromArgb(43, 33, 24); } }
            public override Color MenuItemBorder { get { return Color.FromArgb(230, 208, 138); } }
            public override Color MenuItemSelected { get { return Color.FromArgb(255, 233, 168); } }
            public override Color MenuItemSelectedGradientBegin { get { return Color.FromArgb(255, 233, 168); } }
            public override Color MenuItemSelectedGradientEnd { get { return Color.FromArgb(255, 233, 168); } }
            public override Color ImageMarginGradientBegin { get { return Color.FromArgb(255, 253, 244); } }
            public override Color ImageMarginGradientMiddle { get { return Color.FromArgb(255, 253, 244); } }
            public override Color ImageMarginGradientEnd { get { return Color.FromArgb(255, 253, 244); } }
            public override Color SeparatorDark { get { return Color.FromArgb(217, 192, 122); } }
            public override Color SeparatorLight { get { return Color.FromArgb(255, 253, 244); } }
        }

        private class DarkMenuRenderer : ToolStripProfessionalRenderer
        {
            public DarkMenuRenderer() : base(new DarkColorTable())
            {
                RoundedEdges = false;
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? Color.FromArgb(43, 33, 24) : Color.FromArgb(184, 164, 122);
                base.OnRenderItemText(e);
            }

            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                Rectangle r = e.ImageRectangle;
                if (r.Width <= 0 || r.Height <= 0) r = new Rectangle(4, e.Item.Height / 2 - 6, 12, 12);
                float cx = r.X + r.Width / 2f;
                float cy = r.Y + r.Height / 2f;
                using (Pen pen = new Pen(Color.FromArgb(198, 40, 40), 2f))
                {
                    pen.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                    pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                    pen.LineJoin = System.Drawing.Drawing2D.LineJoin.Round;
                    e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    e.Graphics.DrawLines(pen, new PointF[]
                    {
                        new PointF(cx - 5f, cy),
                        new PointF(cx - 1.5f, cy + 3.5f),
                        new PointF(cx + 5f, cy - 3.5f)
                    });
                }
            }
        }
    }
}
