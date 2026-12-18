using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PeripheralBattery
{
    public static class AppLog
    {
        public static void Write(string message)
        {
            try
            {
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine;
                System.IO.File.AppendAllText(SettingsStore.LogPath, line, Encoding.UTF8);
            }
            catch { }
        }
    }

    public class DeviceMonitor : IDisposable
    {
        public List<DeviceReading> Current = new List<DeviceReading>();
        public DateTime LastRefreshAt = DateTime.MinValue;
        public TimeSpan LastDuration = TimeSpan.Zero;

        public event Action<List<DeviceReading>, DateTime> Updated;

        private readonly object _sync = new object();
        private Timer _timer;
        private int _busy;
        private volatile bool _isRefreshing;
        private int _intervalSeconds = 15;
        private bool _disposed;

        public bool IsRefreshing
        {
            get { return _isRefreshing; }
        }

        public void Start(int seconds)
        {
            lock (_sync) { _intervalSeconds = SettingsStore.NormalizeRefresh(seconds); }
            _timer = new Timer(OnTimer, null, 350, Timeout.Infinite);
        }

        public void SetInterval(int seconds)
        {
            lock (_sync)
            {
                _intervalSeconds = SettingsStore.NormalizeRefresh(seconds);
                if (_timer != null && !_disposed)
                    _timer.Change(_intervalSeconds * 1000, Timeout.Infinite);
            }
        }

        private void OnTimer(object state)
        {
            RefreshAsync();
        }

        public bool RefreshAsync()
        {
            if (_disposed) return false;
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return false;
            _isRefreshing = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    DateTime started = DateTime.Now;
                    List<DeviceReading> readings = CollectAll();
                    DateTime finished = DateTime.Now;
                    Current = readings;
                    LastRefreshAt = finished;
                    LastDuration = finished - started;
                    _isRefreshing = false;
                    lock (_sync)
                    {
                        if (_timer != null && !_disposed)
                            _timer.Change(_intervalSeconds * 1000, Timeout.Infinite);
                    }
                    Action<List<DeviceReading>, DateTime> handler = Updated;
                    if (handler != null)
                    {
                        try { handler(readings, finished); } catch (Exception ex) { AppLog.Write("Updated handler: " + ex); }
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Write("Refresh failed: " + ex);
                }
                finally
                {
                    _isRefreshing = false;
                    Interlocked.Exchange(ref _busy, 0);
                }
            });
            return true;
        }

        private static List<DeviceReading> CollectAll()
        {
            Task<List<DeviceReading>> btTask = null;
            Task<List<DeviceReading>> hidTask = null;
            try { btTask = BluetoothProvider.CollectAsync(); } catch (Exception ex) { AppLog.Write("BT start: " + ex.Message); }
            try { hidTask = Task.Run(delegate { return VendorHidCollector.Collect(); }); } catch (Exception ex) { AppLog.Write("HID start: " + ex.Message); }

            List<Task> waits = new List<Task>();
            if (btTask != null) waits.Add(btTask);
            if (hidTask != null) waits.Add(hidTask);
            if (waits.Count > 0)
            {
                try { Task.WaitAll(waits.ToArray(), 16000); } catch { }
            }

            List<DeviceReading> bt = new List<DeviceReading>();
            List<DeviceReading> hid = new List<DeviceReading>();
            try
            {
                if (btTask != null && btTask.Status == TaskStatus.RanToCompletion && btTask.Result != null)
                    bt = btTask.Result;
            }
            catch (Exception ex) { AppLog.Write("BT result: " + ex.Message); }
            try
            {
                if (hidTask != null && hidTask.Status == TaskStatus.RanToCompletion && hidTask.Result != null)
                    hid = hidTask.Result;
            }
            catch (Exception ex) { AppLog.Write("HID result: " + ex.Message); }

            return Merge(bt, hid);
        }

        private static bool IsCachedBtDuplicate(DeviceReading bt, List<DeviceReading> hid)
        {
            if (bt.IsLive || !bt.HasBattery) return false;
            string[] tokens = ExtractTokens(bt.RawName + " " + bt.DisplayName);
            for (int i = 0; i < hid.Count; i++)
            {
                DeviceReading h = hid[i];
                if (h.Kind != bt.Kind || !h.IsLive) continue;
                string hay = (h.RawName + " " + h.DisplayName).ToLowerInvariant();
                for (int t = 0; t < tokens.Length; t++)
                {
                    string tok = tokens[t];
                    if (tok.Length < 3) continue;
                    if (IsGenericToken(tok)) continue;
                    if (hay.IndexOf(tok, StringComparison.Ordinal) >= 0) return true;
                }
            }
            return false;
        }

        private static bool IsGenericToken(string t)
        {
            switch (t)
            {
                case "wireless":
                case "keyboard":
                case "mouse":
                case "gaming":
                case "receiver":
                case "logitech":
                case "mchose":
                case "razer":
                case "dongle":
                case "bluetooth":
                case "2.4g":
                    return true;
            }
            return false;
        }

        private static string[] ExtractTokens(string s)
        {
            List<string> list = new List<string>();
            StringBuilder cur = new StringBuilder();
            string low = (s ?? "").ToLowerInvariant();
            for (int i = 0; i < low.Length; i++)
            {
                char c = low[i];
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || (c >= 0x4e00 && c <= 0x9fff))
                {
                    cur.Append(c);
                }
                else
                {
                    if (cur.Length > 0) { list.Add(cur.ToString()); cur.Length = 0; }
                }
            }
            if (cur.Length > 0) list.Add(cur.ToString());
            return list.ToArray();
        }

        private static string NormalizeKey(string s)
        {
            StringBuilder sb = new StringBuilder();
            string low = (s ?? "").ToLowerInvariant();
            for (int i = 0; i < low.Length; i++)
            {
                char c = low[i];
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || (c >= 0x4e00 && c <= 0x9fff))
                    sb.Append(c);
            }
            return sb.ToString();
        }

        private static List<DeviceReading> Merge(List<DeviceReading> bt, List<DeviceReading> hid)
        {
            List<DeviceReading> all = new List<DeviceReading>();
            for (int i = 0; i < bt.Count; i++)
            {
                if (!IsCachedBtDuplicate(bt[i], hid)) all.Add(bt[i]);
            }
            for (int i = 0; i < hid.Count; i++) all.Add(hid[i]);

            Dictionary<string, DeviceReading> byKey = new Dictionary<string, DeviceReading>();
            for (int i = 0; i < all.Count; i++)
            {
                DeviceReading d = all[i];
                string key = ((int)d.Kind) + ":" + NormalizeKey(d.RawName);
                DeviceReading existing;
                if (!byKey.TryGetValue(key, out existing))
                {
                    byKey[key] = d;
                }
                else if (d.SourcePriority > existing.SourcePriority)
                {
                    byKey[key] = d;
                }
            }

            List<DeviceReading> merged = new List<DeviceReading>(byKey.Values);
            merged.Sort(delegate(DeviceReading a, DeviceReading b)
            {
                int c = ((int)a.Kind).CompareTo((int)b.Kind);
                if (c != 0) return c;
                c = b.IsLive.CompareTo(a.IsLive);
                if (c != 0) return c;
                c = b.HasBattery.CompareTo(a.HasBattery);
                if (c != 0) return c;
                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCulture);
            });
            return merged;
        }

        public void Dispose()
        {
            _disposed = true;
            lock (_sync)
            {
                if (_timer != null) { _timer.Dispose(); _timer = null; }
            }
        }
    }
}
