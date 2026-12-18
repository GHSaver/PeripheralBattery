using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace PeripheralBattery
{
    public class EstimateRecord
    {
        public string DeviceId;
        public DateTime FullAtLocal;
        public double UsedSeconds;
    }

    // 每台设备的估算校准记录（充满时间 + 已累计的活跃使用秒数），保存在 %APPDATA%\PeripheralBattery\estimates.ini
    public static class EstimateStore
    {
        public static string FilePath
        {
            get { return Path.Combine(SettingsStore.DataDir, "estimates.ini"); }
        }

        public static Dictionary<string, EstimateRecord> Load()
        {
            Dictionary<string, EstimateRecord> map = new Dictionary<string, EstimateRecord>();
            try
            {
                if (!File.Exists(FilePath)) return map;
                string[] lines = File.ReadAllLines(FilePath, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = (lines[i] ?? "").Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                    string[] parts = line.Split('|');
                    if (parts.Length < 3) continue;
                    string id = parts[0];
                    if (id.Length == 0) continue;
                    long ticks;
                    double used;
                    if (!long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks)) continue;
                    if (!double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out used)) continue;
                    if (ticks <= 0 || ticks > DateTime.MaxValue.Ticks) continue;
                    if (double.IsNaN(used) || double.IsInfinity(used) || used < 0) used = 0;
                    EstimateRecord rec = new EstimateRecord();
                    rec.DeviceId = id;
                    rec.FullAtLocal = new DateTime(ticks, DateTimeKind.Local);
                    rec.UsedSeconds = used;
                    map[id] = rec;
                }
            }
            catch { }
            return map;
        }

        public static void Save(Dictionary<string, EstimateRecord> records)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# 蓝牙估算电量记录（设备ID|校准时间Ticks|已使用秒数）");
                foreach (KeyValuePair<string, EstimateRecord> kv in records)
                {
                    EstimateRecord r = kv.Value;
                    if (r == null) continue;
                    sb.Append(kv.Key).Append('|')
                      .Append(r.FullAtLocal.Ticks.ToString(CultureInfo.InvariantCulture)).Append('|')
                      .AppendLine(r.UsedSeconds.ToString("0.###", CultureInfo.InvariantCulture));
                }
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }
    }

    // 按“鼠标活跃使用时长”为不向系统上报电量的蓝牙键鼠估算剩余电量
    public class EstimateTracker : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT lpPoint);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);

        private readonly object _sync = new object();
        private readonly Dictionary<string, EstimateRecord> _records;
        private Timer _timer;
        private List<DeviceReading> _readings = new List<DeviceReading>();
        private int _lastX, _lastY;
        private bool _hasLastPos;
        private DateTime _lastTickUtc = DateTime.MinValue;
        private DateTime _lastSaveUtc = DateTime.MinValue;
        private bool _dirty;
        private bool _disposed;

        public EstimateTracker()
        {
            _records = EstimateStore.Load();
            _lastSaveUtc = DateTime.UtcNow;
            _timer = new Timer(OnTick, null, 1000, 1000);
        }

        public bool HasRecord(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            lock (_sync) return _records.ContainsKey(id);
        }

        // 用户确认“已充满”：记录归零，重新从 100% 开始估算
        public void SetFull(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            lock (_sync)
            {
                EstimateRecord rec = new EstimateRecord();
                rec.DeviceId = id;
                rec.FullAtLocal = DateTime.Now;
                rec.UsedSeconds = 0;
                _records[id] = rec;
                SaveLocked();
            }
        }

        // 给本轮读数中“蓝牙已连接但未上报电量”的设备挂上估算结果
        public void Apply(List<DeviceReading> readings, int fullHours)
        {
            if (readings == null) return;
            if (fullHours <= 0) fullHours = 100;
            lock (_sync)
            {
                _readings = readings;
                for (int i = 0; i < readings.Count; i++)
                {
                    DeviceReading d = readings[i];
                    if (d == null) continue;
                    if (!d.Connected || d.Transport != "蓝牙") continue;
                    if (d.Source != ReadingSource.Unknown && d.Source != ReadingSource.Estimated) continue;
                    EstimateRecord rec;
                    if (!_records.TryGetValue(d.Id, out rec)) continue;
                    d.Source = ReadingSource.Estimated;
                    d.Percent = ComputePercent(rec.UsedSeconds, fullHours);
                    d.Charging = false;
                    d.UpdatedAt = DateTime.Now;
                    d.EstimateFullAt = rec.FullAtLocal;
                    d.EstimateUsedSeconds = rec.UsedSeconds;
                    d.EstimateFullHours = fullHours;
                }
            }
        }

        public static int ComputePercent(double usedSeconds, int fullHours)
        {
            if (fullHours <= 0) fullHours = 100;
            double total = fullHours * 3600.0;
            if (total <= 0) return 0;
            double remain = 100.0 * (1.0 - usedSeconds / total);
            if (remain < 0) remain = 0;
            if (remain > 100) remain = 100;
            return (int)Math.Round(remain, MidpointRounding.AwayFromZero);
        }

        private static bool IsMouseButtonDown(int vKey)
        {
            return (GetAsyncKeyState(vKey) & 0x8000) != 0;
        }

        private void OnTick(object state)
        {
            lock (_sync)
            {
                if (_disposed) return;
                DateTime now = DateTime.UtcNow;
                double dt = _lastTickUtc == DateTime.MinValue ? 0 : (now - _lastTickUtc).TotalSeconds;
                _lastTickUtc = now;
                if (dt <= 0) return;
                if (dt > 10) dt = 1.0;

                POINT p;
                bool moved = false;
                if (GetCursorPos(out p))
                {
                    if (_hasLastPos && (p.X != _lastX || p.Y != _lastY)) moved = true;
                    _lastX = p.X;
                    _lastY = p.Y;
                    _hasLastPos = true;
                }
                bool buttonDown = IsMouseButtonDown(0x01) || IsMouseButtonDown(0x02) || IsMouseButtonDown(0x04)
                    || IsMouseButtonDown(0x05) || IsMouseButtonDown(0x06);
                bool active = moved || buttonDown;

                if (active && _readings != null && _readings.Count > 0)
                {
                    for (int i = 0; i < _readings.Count; i++)
                    {
                        DeviceReading d = _readings[i];
                        if (d == null) continue;
                        if (!d.Connected || d.Transport != "蓝牙") continue;
                        if (d.Source != ReadingSource.Unknown && d.Source != ReadingSource.Estimated) continue;
                        EstimateRecord rec;
                        if (!_records.TryGetValue(d.Id, out rec)) continue;
                        rec.UsedSeconds += dt;
                        _dirty = true;
                    }
                }
                if (_dirty && (now - _lastSaveUtc).TotalSeconds >= 60) SaveLocked();
            }
        }

        private void SaveLocked()
        {
            try
            {
                EstimateStore.Save(_records);
                _dirty = false;
                _lastSaveUtc = DateTime.UtcNow;
            }
            catch { }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed) return;
                _disposed = true;
                try { if (_timer != null) { _timer.Dispose(); _timer = null; } } catch { }
                if (_dirty) SaveLocked();
            }
        }
    }
}
