using System;
using System.Globalization;

namespace PeripheralBattery
{
    public enum DeviceKind
    {
        Keyboard,
        Mouse
    }

    public enum ReadingSource
    {
        Unknown,
        GattLive,
        GattCached,
        PnpCached,
        LogitechHidpp,
        MchoseRealtek,
        MchoseCompxKb,
        CompxNordic,
        RazerHid,
        SteelSeriesHid,
        CorsairHid,
        HyperXHid,
        GloriousHid,
        YjxChip,
        Estimated
    }

    public class DeviceReading
    {
        public string Id;
        public string RawName;
        public string DisplayName;
        public DeviceKind Kind;
        public string Transport;      // 蓝牙 / 2.4G / 有线
        public int? Percent;          // 0..100, null = 未上报
        public bool Charging;
        public bool Connected;
        public ReadingSource Source;
        public DateTime? UpdatedAt;   // local time

        // 估算电量的附加信息（仅 Source == Estimated 时有效）
        public DateTime? EstimateFullAt;
        public double EstimateUsedSeconds;
        public int EstimateFullHours;

        public bool HasBattery
        {
            get { return Percent.HasValue; }
        }

        public bool IsEstimated
        {
            get { return Source == ReadingSource.Estimated; }
        }

        public bool IsLive
        {
            get
            {
                return Source != ReadingSource.Unknown
                    && Source != ReadingSource.GattCached
                    && Source != ReadingSource.PnpCached
                    && Source != ReadingSource.Estimated;
            }
        }

        public string SourceLabel
        {
            get
            {
                switch (Source)
                {
                    case ReadingSource.GattLive: return "蓝牙标准电量";
                    case ReadingSource.GattCached: return "蓝牙缓存电量";
                    case ReadingSource.PnpCached: return "系统缓存电量";
                    case ReadingSource.LogitechHidpp: return "罗技 HID++";
                    case ReadingSource.MchoseRealtek: return "迈从 / Realtek";
                    case ReadingSource.MchoseCompxKb: return "迈从 / Compx 键盘";
                    case ReadingSource.CompxNordic: return "Compx / Nordic";
                    case ReadingSource.RazerHid: return "雷蛇 HID";
                    case ReadingSource.SteelSeriesHid: return "赛睿 HID";
                    case ReadingSource.CorsairHid: return "海盗船 Bragi";
                    case ReadingSource.HyperXHid: return "HyperX HID";
                    case ReadingSource.GloriousHid: return "Glorious HID";
                    case ReadingSource.YjxChip: return "狼途 / YJX 2.4G";
                    case ReadingSource.Estimated: return "按使用时长估算";
                    default: return "未上报";
                }
            }
        }

        public int SourcePriority
        {
            get
            {
                if (IsLive) return 100;
                if (Source == ReadingSource.GattCached) return 50;
                if (Source == ReadingSource.PnpCached) return 40;
                if (Source == ReadingSource.Estimated) return 5;
                return 10;
            }
        }
    }

    public static class Branding
    {
        public static string GetDisplayName(string rawName, DeviceKind kind)
        {
            string n = (rawName ?? "").Trim();
            if (n.Length == 0)
                return kind == DeviceKind.Keyboard ? "无线键盘" : "无线鼠标";

            string lower = n.ToLowerInvariant();
            // 本机常见设备名更友好地展示品牌
            if (lower.StartsWith("k980"))
            {
                string rest = n.Substring(4).Trim();
                if (rest.Length > 0 && IsVersionSuffix(rest))
                    return "迈从 K980 " + rest;
                return "迈从 K980";
            }
            if (lower.StartsWith("lt m8"))
                return "狼途 M8";

            return n;
        }

        public static string GetShortName(DeviceReading d)
        {
            string n = d.DisplayName;
            if (n.Length > 15)
                n = n.Substring(0, 14) + "…";
            return n;
        }

        private static bool IsVersionSuffix(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (!(char.IsDigit(c) || c == '.' || c == ' ' || c == 'V' || c == 'v'))
                    return false;
            }
            return true;
        }

        public static string KindLabel(DeviceKind kind)
        {
            return kind == DeviceKind.Keyboard ? "键盘" : "鼠标";
        }
    }

    public class AppSettings
    {
        public bool TopMost = true;
        public bool AutoStart = false;
        public bool Notifications = true;
        public int RefreshSeconds = 15;
        public int LowThreshold = 20;
        public int CriticalThreshold = 10;
        public int EstimateFullHours = 100;
        public int WindowX = int.MinValue;
        public int WindowY = int.MinValue;
        public int PetX = int.MinValue;
        public int PetY = int.MinValue;
        public bool LockPosition = false;
        public bool EdgeHide = false;
        public bool FullscreenHide = true;
        public bool TrayHintShown = false;

        public AppSettings Clone()
        {
            return (AppSettings)MemberwiseClone();
        }
    }

    public static class SettingsStore
    {
        public static string DataDir
        {
            get
            {
                string dir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "PeripheralBattery");
                try { System.IO.Directory.CreateDirectory(dir); } catch { }
                return dir;
            }
        }

        public static string SettingsPath
        {
            get { return System.IO.Path.Combine(DataDir, "settings.ini"); }
        }

        public static string LogPath
        {
            get { return System.IO.Path.Combine(DataDir, "error.log"); }
        }

        public static AppSettings Load()
        {
            AppSettings s = new AppSettings();
            try
            {
                if (!System.IO.File.Exists(SettingsPath)) return s;
                string[] lines = System.IO.File.ReadAllLines(SettingsPath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    switch (k)
                    {
                        case "TopMost": s.TopMost = ParseBool(v, s.TopMost); break;
                        case "AutoStart": s.AutoStart = ParseBool(v, s.AutoStart); break;
                        case "Notifications": s.Notifications = ParseBool(v, s.Notifications); break;
                        case "RefreshSeconds": s.RefreshSeconds = NormalizeRefresh(ParseInt(v, s.RefreshSeconds)); break;
                        case "LowThreshold": s.LowThreshold = NormalizeLow(ParseInt(v, s.LowThreshold)); break;
                        case "CriticalThreshold": s.CriticalThreshold = NormalizeCritical(ParseInt(v, s.CriticalThreshold), s.LowThreshold); break;
                        case "EstimateFullHours": s.EstimateFullHours = NormalizeEstimateHours(ParseInt(v, s.EstimateFullHours)); break;
                        case "WindowX": s.WindowX = ParseInt(v, int.MinValue); break;
                        case "WindowY": s.WindowY = ParseInt(v, int.MinValue); break;
                        case "PetX": s.PetX = ParseInt(v, int.MinValue); break;
                        case "PetY": s.PetY = ParseInt(v, int.MinValue); break;
                        case "LockPosition": s.LockPosition = ParseBool(v, s.LockPosition); break;
                        case "EdgeHide": s.EdgeHide = ParseBool(v, s.EdgeHide); break;
                        case "FullscreenHide": s.FullscreenHide = ParseBool(v, s.FullscreenHide); break;
                        case "TrayHintShown": s.TrayHintShown = ParseBool(v, false); break;
                    }
                }
            }
            catch { }
            return s;
        }

        public static void Save(AppSettings s)
        {
            try
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                sb.AppendLine("# 外设电量 配置文件");
                sb.AppendLine("TopMost=" + (s.TopMost ? "1" : "0"));
                sb.AppendLine("AutoStart=" + (s.AutoStart ? "1" : "0"));
                sb.AppendLine("Notifications=" + (s.Notifications ? "1" : "0"));
                sb.AppendLine("RefreshSeconds=" + s.RefreshSeconds.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("LowThreshold=" + s.LowThreshold.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("CriticalThreshold=" + s.CriticalThreshold.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("EstimateFullHours=" + s.EstimateFullHours.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("WindowX=" + s.WindowX.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("WindowY=" + s.WindowY.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("PetX=" + s.PetX.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("PetY=" + s.PetY.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("LockPosition=" + (s.LockPosition ? "1" : "0"));
                sb.AppendLine("EdgeHide=" + (s.EdgeHide ? "1" : "0"));
                sb.AppendLine("FullscreenHide=" + (s.FullscreenHide ? "1" : "0"));
                sb.AppendLine("TrayHintShown=" + (s.TrayHintShown ? "1" : "0"));
                System.IO.File.WriteAllText(SettingsPath, sb.ToString(), System.Text.Encoding.UTF8);
            }
            catch { }
        }

        public static int NormalizeRefresh(int v)
        {
            if (v < 5) return 5;
            if (v > 120) return 120;
            return v;
        }

        public static int NormalizeLow(int v)
        {
            if (v < 5) return 5;
            if (v > 50) return 50;
            return v;
        }

        public static int NormalizeCritical(int v, int low)
        {
            if (v < 5) return 5;
            if (v >= low) return Math.Max(5, low - 5);
            return v;
        }

        public static int NormalizeEstimateHours(int v)
        {
            if (v <= 80) return 60;
            if (v < 125) return 100;
            return 150;
        }

        public static bool ParseBool(string v, bool def)
        {
            if (v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)) return true;
            if (v == "0" || string.Equals(v, "false", StringComparison.OrdinalIgnoreCase)) return false;
            return def;
        }

        public static int ParseInt(string v, int def)
        {
            int x;
            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out x)) return x;
            return def;
        }
    }
}
