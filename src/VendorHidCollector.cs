using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;

namespace PeripheralBattery
{
    /// <summary>
    /// 2.4G / 有线接收器的厂商 HID 电量协议（纯用户态只读查询）。
    /// 协议参考公开 HID++ 2.0 规范及各厂商常见报文格式整理实现。
    /// </summary>
    public static class VendorHidCollector
    {
        public static List<DeviceReading> Collect()
        {
            List<DeviceReading> list = new List<DeviceReading>();
            List<HidInfo> all = NativeHid.Enumerate();
            if (all.Count == 0) return list;

            try { CollectLogitech(all, list); } catch { }
            try { CollectMchoseRealtek(all, list); } catch { }
            try { CollectMchoseCompxKb(all, list); } catch { }
            try { CollectCompxNordic(all, list); } catch { }
            try { CollectRazer(all, list); } catch { }
            try { CollectSteelSeries(all, list); } catch { }
            try { CollectCorsair(all, list); } catch { }
            try { CollectHyperX(all, list); } catch { }
            try { CollectGlorious(all, list); } catch { }
            try { CollectYjxChip(all, list); } catch { }
            return list;
        }

        // =====================================================================
        // Logitech HID++ 2.0
        // =====================================================================
        private const int LOGITECH_VID = 0x046D;
        private const byte HIDPP_SW_ID = 0x0E;
        private const int FEATURE_ROOT = 0x0000;
        private const int FEATURE_DEVICE_NAME = 0x0005;
        private const int FEATURE_BATTERY_STATUS = 0x1000;
        private const int FEATURE_BATTERY_VOLTAGE = 0x1001;
        private const int FEATURE_UNIFIED_BATTERY = 0x1004;

        private static byte[] BuildHidppShort(byte devIdx, byte featureIdx, byte func, byte p0, byte p1, byte p2)
        {
            byte[] pkt = new byte[7];
            pkt[0] = 0x10;
            pkt[1] = devIdx;
            pkt[2] = featureIdx;
            pkt[3] = (byte)(((func & 0x0F) << 4) | (HIDPP_SW_ID & 0x0F));
            pkt[4] = p0; pkt[5] = p1; pkt[6] = p2;
            return pkt;
        }

        private static byte[] BuildHidppLong(byte devIdx, byte featureIdx, byte func, byte[] prm)
        {
            byte[] pkt = new byte[20];
            pkt[0] = 0x11;
            pkt[1] = devIdx;
            pkt[2] = featureIdx;
            pkt[3] = (byte)(((func & 0x0F) << 4) | (HIDPP_SW_ID & 0x0F));
            if (prm != null)
            {
                int n = Math.Min(16, prm.Length);
                for (int i = 0; i < n; i++) pkt[4 + i] = prm[i];
            }
            return pkt;
        }

        private static bool IsHidppError(byte[] resp)
        {
            return resp != null && resp.Length >= 7 && (resp[2] == 0x8F || resp[2] == 0xFF);
        }

        private static bool MatchesHidppHeader(byte[] resp, byte devIdx, byte featureIdx, byte swId)
        {
            if (resp == null || resp.Length < 7) return false;
            if (resp[0] != 0x10 && resp[0] != 0x11) return false;
            if (IsHidppError(resp)) return false;
            return resp[1] == devIdx && resp[2] == featureIdx && (resp[3] & 0x0F) == (swId & 0x0F);
        }

        private static byte[] SendHidpp(HidInfo info, byte devIdx, byte featureIdx, byte func, byte[] prm, bool preferLong)
        {
            byte[] pkt;
            if (preferLong)
            {
                pkt = BuildHidppLong(devIdx, featureIdx, func, prm);
            }
            else
            {
                byte p0 = (prm != null && prm.Length > 0) ? prm[0] : (byte)0;
                byte p1 = (prm != null && prm.Length > 1) ? prm[1] : (byte)0;
                byte p2 = (prm != null && prm.Length > 2) ? prm[2] : (byte)0;
                pkt = BuildHidppShort(devIdx, featureIdx, func, p0, p1, p2);
            }
            int readLen = Math.Max(info.InputReportLen, 20);
            byte[] resp = info.TransactReport(pkt, readLen, 120, 3, delegate(byte[] r)
            {
                return MatchesHidppHeader(r, devIdx, featureIdx, HIDPP_SW_ID);
            });
            return MatchesHidppHeader(resp, devIdx, featureIdx, HIDPP_SW_ID) ? resp : null;
        }

        private static int QueryHidppFeature(HidInfo info, byte devIdx, int featureId, bool preferLong)
        {
            byte hi = (byte)((featureId >> 8) & 0xFF);
            byte lo = (byte)(featureId & 0xFF);
            byte[] resp = SendHidpp(info, devIdx, 0x00, 0x00, new byte[] { hi, lo, 0 }, preferLong);
            if (resp == null || resp.Length < 5) return 0;
            return resp[4];
        }

        private static string QueryHidppName(HidInfo info, byte devIdx, bool preferLong)
        {
            int feat = QueryHidppFeature(info, devIdx, FEATURE_DEVICE_NAME, preferLong);
            if (feat <= 0) return null;
            byte[] countResp = SendHidpp(info, devIdx, (byte)feat, 0x00, new byte[3], preferLong);
            if (countResp == null || countResp.Length < 5) return null;
            int len = countResp[4];
            if (len <= 0 || len > 64) return null;
            List<byte> raw = new List<byte>();
            while (raw.Count < len)
            {
                byte offset = (byte)raw.Count;
                byte[] chunk = SendHidpp(info, devIdx, (byte)feat, 0x01, new byte[] { offset, 0, 0 }, preferLong);
                if (chunk == null || chunk.Length <= 4) break;
                int take = Math.Min(len - raw.Count, chunk.Length - 4);
                for (int i = 0; i < take; i++) raw.Add(chunk[4 + i]);
            }
            if (raw.Count == 0) return null;
            string name = Encoding.UTF8.GetString(raw.ToArray()).TrimEnd('\0').Trim();
            return name.Length == 0 ? null : name;
        }

        private static bool ParseHidppUnified(byte[] resp, out int percent, out bool charging)
        {
            percent = 0; charging = false;
            if (resp == null || resp.Length < 7 || IsHidppError(resp)) return false;
            int soc = resp[4];
            int levelFlags = resp[5];
            int chg = resp[6];
            charging = chg >= 1 && chg <= 4;
            if (soc >= 1 && soc <= 100) percent = soc;
            else if (soc == 0)
            {
                if ((levelFlags & 0x08) != 0) percent = 95;
                else if ((levelFlags & 0x04) != 0) percent = 60;
                else if ((levelFlags & 0x02) != 0) percent = 20;
                else if ((levelFlags & 0x01) != 0) percent = 5;
                else if (charging) percent = 100;
                else return false;
            }
            else return false;
            if (percent > 100) percent = 100;
            return true;
        }

        private static bool ParseHidppStatus(byte[] resp, out int percent, out bool charging)
        {
            percent = 0; charging = false;
            if (resp == null || resp.Length < 7 || IsHidppError(resp)) return false;
            int level = resp[4];
            int chg = resp[6];
            if (level > 100 || chg > 4) return false;
            percent = level;
            charging = chg >= 1 && chg <= 4;
            return true;
        }

        private static int VoltageToPercent(int mv)
        {
            int[] volts = new int[] { 3500, 3620, 3700, 3760, 3820, 3900, 4000, 4100, 4180 };
            int[] pcts = new int[] { 0, 10, 20, 35, 50, 68, 84, 94, 100 };
            if (mv <= volts[0]) return 0;
            if (mv >= volts[volts.Length - 1]) return 100;
            for (int i = 0; i < volts.Length - 1; i++)
            {
                if (mv >= volts[i] && mv <= volts[i + 1])
                {
                    int spanV = volts[i + 1] - volts[i];
                    int spanP = pcts[i + 1] - pcts[i];
                    return pcts[i] + ((mv - volts[i]) * spanP + spanV / 2) / spanV;
                }
            }
            return 100;
        }

        private static bool ParseHidppVoltage(byte[] resp, out int percent, out bool charging)
        {
            percent = 0; charging = false;
            if (resp == null || resp.Length < 7 || IsHidppError(resp)) return false;
            int mv = (resp[4] << 8) | resp[5];
            if (mv < 2500 || mv > 5000) return false;
            percent = VoltageToPercent(mv);
            charging = (resp[6] & 0x80) != 0;
            return true;
        }

        private static bool InferLogitechKind(string name, out DeviceKind kind)
        {
            string low = (name ?? "").ToLowerInvariant();
            kind = DeviceKind.Mouse;
            if (low.IndexOf("headset", StringComparison.Ordinal) >= 0
                || low.IndexOf("g733", StringComparison.Ordinal) >= 0
                || low.IndexOf("g pro x", StringComparison.Ordinal) >= 0
                || low.IndexOf("astro", StringComparison.Ordinal) >= 0
                || low.IndexOf("zone ", StringComparison.Ordinal) >= 0)
                return false;
            if (low.IndexOf("keyboard", StringComparison.Ordinal) >= 0
                || low.IndexOf("mx keys", StringComparison.Ordinal) >= 0
                || low.IndexOf("keys", StringComparison.Ordinal) >= 0
                || low.IndexOf("k380", StringComparison.Ordinal) >= 0
                || low.IndexOf("k400", StringComparison.Ordinal) >= 0
                || low.IndexOf("k600", StringComparison.Ordinal) >= 0
                || low.IndexOf("k780", StringComparison.Ordinal) >= 0
                || low.IndexOf("k850", StringComparison.Ordinal) >= 0
                || low.IndexOf("k860", StringComparison.Ordinal) >= 0
                || low.IndexOf("g915", StringComparison.Ordinal) >= 0
                || low.IndexOf("g715", StringComparison.Ordinal) >= 0
                || low.IndexOf("g515", StringComparison.Ordinal) >= 0
                || low.IndexOf("craft", StringComparison.Ordinal) >= 0
                || low.IndexOf("pop keys", StringComparison.Ordinal) >= 0)
            {
                kind = DeviceKind.Keyboard;
            }
            return true;
        }

        private static DeviceReading ProbeLogitech(HidInfo info, byte devIdx, bool preferLong)
        {
            int percent = -1;
            bool charging = false;
            bool ok = false;

            int idx = QueryHidppFeature(info, devIdx, FEATURE_UNIFIED_BATTERY, preferLong);
            if (idx > 0)
            {
                byte[] resp = SendHidpp(info, devIdx, (byte)idx, 0x01, new byte[3], preferLong);
                ok = ParseHidppUnified(resp, out percent, out charging);
            }
            if (!ok)
            {
                idx = QueryHidppFeature(info, devIdx, FEATURE_BATTERY_STATUS, preferLong);
                if (idx > 0)
                {
                    byte[] resp = SendHidpp(info, devIdx, (byte)idx, 0x00, new byte[3], preferLong);
                    ok = ParseHidppStatus(resp, out percent, out charging);
                }
            }
            if (!ok)
            {
                idx = QueryHidppFeature(info, devIdx, FEATURE_BATTERY_VOLTAGE, preferLong);
                if (idx > 0)
                {
                    byte[] resp = SendHidpp(info, devIdx, (byte)idx, 0x00, new byte[3], preferLong);
                    ok = ParseHidppVoltage(resp, out percent, out charging);
                }
            }
            if (!ok) return null;

            string name = QueryHidppName(info, devIdx, preferLong);
            if (string.IsNullOrEmpty(name)) name = info.ProductName;
            if (string.IsNullOrEmpty(name)) name = "Logitech 设备 #" + devIdx;
            DeviceKind kind;
            if (!InferLogitechKind(name, out kind)) return null;

            bool isBlePath = info.Path != null && info.Path.IndexOf("bth", StringComparison.OrdinalIgnoreCase) >= 0;
            DeviceReading r = new DeviceReading();
            r.Id = string.Format("hid:logi:{0:X4}:{1}:{2}", info.ProductId, info.StableKey, devIdx);
            r.RawName = name;
            r.DisplayName = Branding.GetDisplayName(name, kind);
            r.Kind = kind;
            r.Transport = (devIdx == 0xFF && isBlePath) ? "蓝牙" : "2.4G";
            r.Percent = Math.Max(0, Math.Min(100, percent));
            r.Charging = charging;
            r.Connected = true;
            r.Source = ReadingSource.LogitechHidpp;
            r.UpdatedAt = DateTime.Now;
            return r;
        }

        private static void CollectLogitech(List<HidInfo> all, List<DeviceReading> output)
        {
            List<HidInfo> candidates = new List<HidInfo>();
            for (int i = 0; i < all.Count; i++)
            {
                HidInfo h = all[i];
                if (h.VendorId == LOGITECH_VID && h.UsagePage == 0xFF00 && h.OutputReportLen >= 7)
                    candidates.Add(h);
            }
            // 优先尝试长报文接口
            candidates.Sort(delegate(HidInfo a, HidInfo b)
            {
                int c = b.OutputReportLen.CompareTo(a.OutputReportLen);
                if (c != 0) return c;
                return string.CompareOrdinal(a.Path, b.Path);
            });

            byte[] indices = new byte[] { 0xFF, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06 };
            HashSet<string> seen = new HashSet<string>();
            for (int i = 0; i < candidates.Count; i++)
            {
                HidInfo info = candidates[i];
                bool preferLong = info.OutputReportLen >= 20;
                for (int k = 0; k < indices.Length; k++)
                {
                    byte devIdx = indices[k];
                    string key = info.StableKey + ":" + devIdx.ToString("X2");
                    if (seen.Contains(key)) continue;
                    DeviceReading r = null;
                    try { r = ProbeLogitech(info, devIdx, preferLong); } catch { }
                    if (r != null)
                    {
                        seen.Add(key);
                        output.Add(r);
                        if (devIdx == 0xFF) break;
                    }
                }
            }
        }

        // =====================================================================
        // MCHOSE / Realtek 反转特征帧 (Report 0x11, cmd 0x06)
        // =====================================================================
        private const int VID_MCHOSE_REALTEK = 0x5253;
        private const int VID_MCHOSE_ALT = 0x3837;

        private static byte[] BuildRealtekRequest(int reportLen)
        {
            int len = Math.Max(21, reportLen);
            byte[] buf = new byte[len];
            for (int i = 0; i < len; i++) buf[i] = 0xFF;
            buf[0] = 0x11;
            buf[1] = (byte)(0x06 ^ 0xFF);
            return buf;
        }

        private static bool ParseRealtekResponse(byte[] raw, out int percent, out bool charging, out int connectMode)
        {
            percent = 0; charging = false; connectMode = 0;
            if (raw == null || raw.Length < 13 || raw[0] != 0x11) return false;
            if (((byte)(raw[1] ^ 0xFF)) != 0x06) return false;
            int payloadLen = Math.Min(19, raw.Length - 2);
            if (payloadLen < 11) return false;
            byte[] p = new byte[payloadLen];
            for (int i = 0; i < payloadLen; i++) p[i] = (byte)(raw[2 + i] ^ 0xFF);
            int vid = p[0] | (p[1] << 8);
            int flags = p[8];
            int pct = p[9];
            int chargeRaw = p[10];
            if (vid == 0 && pct == 0) return false;
            if (pct > 100) return false;
            connectMode = flags & 0x07;
            bool connected = (flags & 0x08) != 0 || connectMode != 1;
            if (!connected) return false;
            percent = pct;
            charging = (chargeRaw == 1 || chargeRaw == 2);
            return true;
        }

        private static void CollectMchoseRealtek(List<HidInfo> all, List<DeviceReading> output)
        {
            HashSet<string> seen = new HashSet<string>();
            for (int i = 0; i < all.Count; i++)
            {
                HidInfo info = all[i];
                if (info.VendorId != VID_MCHOSE_REALTEK && info.VendorId != VID_MCHOSE_ALT) continue;
                if (info.UsagePage != 0xFF01 || info.FeatureReportLen < 21) continue;
                string seenKey = info.VendorId.ToString("X4") + ":" + info.ProductId.ToString("X4");
                if (seen.Contains(seenKey)) continue;
                seen.Add(seenKey);

                byte[] req = BuildRealtekRequest(info.FeatureReportLen);
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    byte[] reply = null;
                    try { reply = info.TransactFeature(req, 0x11, info.FeatureReportLen, 28); } catch { }
                    int percent; bool charging; int connectMode;
                    if (reply != null && ParseRealtekResponse(reply, out percent, out charging, out connectMode))
                    {
                        string name = string.IsNullOrEmpty(info.ProductName) ? string.Format("MCHOSE 无线鼠标 ({0:X4})", info.ProductId) : info.ProductName;
                        DeviceReading r = new DeviceReading();
                        r.Id = string.Format("hid:mchose-rtk:{0:X4}:{1:X4}", info.VendorId, info.ProductId);
                        r.RawName = name;
                        r.DisplayName = Branding.GetDisplayName(name, DeviceKind.Mouse);
                        r.Kind = DeviceKind.Mouse;
                        r.Transport = connectMode == 0 ? "有线" : "2.4G";
                        r.Percent = percent;
                        r.Charging = charging;
                        r.Connected = true;
                        r.Source = ReadingSource.MchoseRealtek;
                        r.UpdatedAt = DateTime.Now;
                        output.Add(r);
                        break;
                    }
                    if (attempt < 5) Thread.Sleep(90);
                }
            }
        }

        // =====================================================================
        // MCHOSE / Compx 20 字节键盘协议 (Report 0x13, cmd 0x4A)
        // =====================================================================
        private const int VID_MCHOSE_COMPX_KB = 0x41E4;
        private const int VID_AULA_COMPX = 0x258A;

        private static byte[] BuildKb13Request()
        {
            byte[] buf = new byte[20];
            buf[0] = 0x13;
            buf[1] = 0x4A;
            int sum = 0;
            for (int i = 0; i < 19; i++) sum = (sum + buf[i]) & 0xFF;
            buf[19] = (byte)sum;
            return buf;
        }

        private static bool ParseKb13Response(byte[] raw, out int percent, out bool charging)
        {
            percent = 0; charging = false;
            if (raw == null || raw.Length < 20 || raw[0] != 0x13 || raw[1] != 0x4A) return false;
            int sum = 0;
            for (int i = 0; i < 19; i++) sum = (sum + raw[i]) & 0xFF;
            if (raw[19] != (byte)sum) return false;
            bool online = raw[2] != 0;
            int pct = raw[5];
            if (!online || pct <= 0 || pct > 100) return false;
            percent = pct;
            charging = raw[3] == 1 || raw[4] == 1 || raw[4] == 3;
            return true;
        }

        private static bool IsKb13Candidate(HidInfo dev)
        {
            if (dev.UsagePage != 0xFF02 || dev.OutputReportLen != 20 || dev.InputReportLen != 20) return false;
            if (dev.VendorId == VID_MCHOSE_COMPX_KB || dev.VendorId == VID_AULA_COMPX) return true;
            string mfg = (dev.Manufacturer ?? "").ToLowerInvariant();
            string prod = (dev.ProductName ?? "").ToLowerInvariant();
            return mfg.IndexOf("compx", StringComparison.Ordinal) >= 0
                || prod.IndexOf("mchose", StringComparison.Ordinal) >= 0
                || prod.IndexOf("aula", StringComparison.Ordinal) >= 0
                || prod.IndexOf("dareu", StringComparison.Ordinal) >= 0;
        }

        private static void CollectMchoseCompxKb(List<HidInfo> all, List<DeviceReading> output)
        {
            HashSet<string> seen = new HashSet<string>();
            for (int i = 0; i < all.Count; i++)
            {
                HidInfo info = all[i];
                if (!IsKb13Candidate(info)) continue;
                string seenKey = info.VendorId.ToString("X4") + ":" + info.ProductId.ToString("X4");
                if (seen.Contains(seenKey)) continue;
                seen.Add(seenKey);

                byte[] req = BuildKb13Request();
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    byte[] reply = null;
                    try
                    {
                        reply = info.TransactReport(req, 20, 220, 2, delegate(byte[] r)
                        {
                            return r.Length >= 20 && r[0] == 0x13 && r[1] == 0x4A;
                        });
                    }
                    catch { }
                    int percent; bool charging;
                    if (reply != null && ParseKb13Response(reply, out percent, out charging))
                    {
                        string name = string.IsNullOrEmpty(info.ProductName)
                            ? string.Format("无线键盘 ({0:X4}:{1:X4})", info.VendorId, info.ProductId)
                            : info.ProductName.Trim();
                        string lower = name.ToLowerInvariant();
                        if (lower == "mchose 2.4g wireless" || lower == "2.4g wireless receiver") name = name + " 键盘";
                        DeviceReading r = new DeviceReading();
                        r.Id = string.Format("hid:mchose-kb13:{0:X4}:{1:X4}", info.VendorId, info.ProductId);
                        r.RawName = name;
                        r.DisplayName = Branding.GetDisplayName(name, DeviceKind.Keyboard);
                        r.Kind = DeviceKind.Keyboard;
                        r.Transport = "2.4G";
                        r.Percent = percent;
                        r.Charging = charging;
                        r.Connected = true;
                        r.Source = ReadingSource.MchoseCompxKb;
                        r.UpdatedAt = DateTime.Now;
                        output.Add(r);
                        break;
                    }
                    if (attempt < 2) Thread.Sleep(70);
                }
            }
        }

        // =====================================================================
        // Compx / Nordic 17 字节公版协议 (Report 0x08, cmd 0x04)
        // =====================================================================
        private static readonly int[] KNOWN_COMPX_VIDS = new int[]
        {
            0x373B, 0x3554, 0x248A, 0x1D57, 0x25A7, 0x3710, 0x24AE, 0x3151
        };

        private static byte[] BuildCompx17Request()
        {
            byte[] buf = new byte[17];
            buf[0] = 0x08;
            buf[1] = 0x04;
            int sum = 0;
            for (int i = 0; i < 16; i++) sum = (sum + buf[i]) & 0xFF;
            buf[16] = (byte)((0x55 - sum) & 0xFF);
            return buf;
        }

        private static bool ParseCompx17Response(byte[] raw, out int percent, out bool charging)
        {
            percent = 0; charging = false;
            if (raw == null || raw.Length < 17 || raw[0] != 0x08 || raw[1] != 0x04) return false;
            int sum = 0;
            for (int i = 0; i < 16; i++) sum = (sum + raw[i]) & 0xFF;
            int expected = (0x55 - sum) & 0xFF;
            int altExpected = (0x55 - ((sum - 0x08) & 0xFF)) & 0xFF;
            if (raw[16] != (byte)expected && raw[16] != (byte)altExpected) return false;
            int pct = raw[6];
            if (pct <= 0 || pct > 100) return false;
            percent = pct;
            charging = raw[7] != 0;
            return true;
        }

        private static bool IsCompx17Candidate(HidInfo dev)
        {
            if (dev.UsagePage != 0xFF02 || dev.Usage != 0x0002) return false;
            bool supports17 = (dev.OutputReportLen >= 17 && dev.InputReportLen >= 17) || dev.FeatureReportLen >= 17;
            if (!supports17) return false;
            if (dev.VendorId == 0x41E4 && dev.OutputReportLen == 20) return false;
            for (int i = 0; i < KNOWN_COMPX_VIDS.Length; i++)
                if (KNOWN_COMPX_VIDS[i] == dev.VendorId) return true;
            string mfg = (dev.Manufacturer ?? "").ToLowerInvariant();
            string prod = (dev.ProductName ?? "").ToLowerInvariant();
            return mfg.IndexOf("compx", StringComparison.Ordinal) >= 0
                || mfg.IndexOf("nordic", StringComparison.Ordinal) >= 0
                || prod.IndexOf("vgn", StringComparison.Ordinal) >= 0
                || prod.IndexOf("vxe", StringComparison.Ordinal) >= 0
                || prod.IndexOf("atk", StringComparison.Ordinal) >= 0
                || prod.IndexOf("zaopin", StringComparison.Ordinal) >= 0
                || prod.IndexOf("darmoshark", StringComparison.Ordinal) >= 0
                || prod.IndexOf("scyrox", StringComparison.Ordinal) >= 0;
        }

        private static DeviceReading BuildCompx17Reading(HidInfo info, int percent, bool charging)
        {
            string name = string.IsNullOrEmpty(info.ProductName)
                ? string.Format("2.4G 无线外设 ({0:X4}:{1:X4})", info.VendorId, info.ProductId)
                : info.ProductName.Trim();
            string prod = (info.ProductName ?? "").ToLowerInvariant();
            DeviceKind kind = (prod.IndexOf("keyboard", StringComparison.Ordinal) >= 0 || prod.IndexOf("kb", StringComparison.Ordinal) >= 0)
                ? DeviceKind.Keyboard : DeviceKind.Mouse;
            DeviceReading r = new DeviceReading();
            r.Id = string.Format("hid:compx17:{0:X4}:{1:X4}", info.VendorId, info.ProductId);
            r.RawName = name;
            r.DisplayName = Branding.GetDisplayName(name, kind);
            r.Kind = kind;
            r.Transport = "2.4G";
            r.Percent = percent;
            r.Charging = charging;
            r.Connected = true;
            r.Source = ReadingSource.CompxNordic;
            r.UpdatedAt = DateTime.Now;
            return r;
        }

        private static void CollectCompxNordic(List<HidInfo> all, List<DeviceReading> output)
        {
            HashSet<string> seen = new HashSet<string>();
            for (int i = 0; i < all.Count; i++)
            {
                HidInfo info = all[i];
                if (!IsCompx17Candidate(info)) continue;
                string seenKey = info.VendorId.ToString("X4") + ":" + info.ProductId.ToString("X4");
                if (seen.Contains(seenKey)) continue;
                seen.Add(seenKey);

                byte[] req17 = BuildCompx17Request();
                int percent; bool charging;

                if (info.OutputReportLen >= 17 && info.InputReportLen >= 17)
                {
                    byte[] outPkt = new byte[info.OutputReportLen];
                    Array.Copy(req17, outPkt, 17);
                    byte[] reply = null;
                    try
                    {
                        reply = info.TransactReport(outPkt, info.InputReportLen, 160, 3, delegate(byte[] r)
                        {
                            return r.Length >= 17 && r[0] == 0x08 && r[1] == 0x04;
                        });
                    }
                    catch { }
                    if (reply != null && ParseCompx17Response(reply, out percent, out charging))
                    {
                        output.Add(BuildCompx17Reading(info, percent, charging));
                        continue;
                    }
                }

                if (info.FeatureReportLen >= 17)
                {
                    byte[] feat = new byte[info.FeatureReportLen];
                    Array.Copy(req17, feat, 17);
                    byte[] reply = null;
                    try { reply = info.TransactFeature(feat, 0x08, info.FeatureReportLen, 35); } catch { }
                    if (reply != null && ParseCompx17Response(reply, out percent, out charging))
                        output.Add(BuildCompx17Reading(info, percent, charging));
                }
            }
        }

        // =====================================================================
        // Razer 90 字节特征帧 (class 0x07, cmd 0x80 / 0x84)
        // =====================================================================
        private const int VID_RAZER = 0x1532;

        private static byte RazerChecksum(byte[] frame, int offset)
        {
            byte x = 0;
            for (int i = 2; i < 88; i++) x ^= frame[offset + i];
            return x;
        }

        private static byte[] BuildRazerRequest(byte txId, byte cls, byte cmd, out int frameOffset)
        {
            // 返回 91 字节（含 Report ID 0x00），frame 从索引 1 开始
            byte[] buf = new byte[91];
            buf[0] = 0x00;
            frameOffset = 1;
            int f = 1;
            buf[f + 0] = 0x00;
            buf[f + 1] = txId;
            buf[f + 5] = 0x02;
            buf[f + 6] = cls;
            buf[f + 7] = cmd;
            buf[f + 88] = RazerChecksum(buf, 1);
            return buf;
        }

        private static byte[] Slice(byte[] src, int start, int count)
        {
            byte[] dst = new byte[count];
            Array.Copy(src, start, dst, 0, count);
            return dst;
        }

        private static byte[] RazerFrame(byte[] raw, out int offset)
        {
            offset = 0;
            if (raw == null) return null;
            if (raw.Length >= 91 && raw[0] == 0x00) { offset = 1; return raw; }
            if (raw.Length >= 90) { offset = 0; return raw; }
            return null;
        }

        private static bool ParseRazerBattery(byte[] raw, out int percent)
        {
            percent = 0;
            int off;
            byte[] frame = RazerFrame(raw, out off);
            if (frame == null) return false;
            if (frame[off + 0] != 0x02 && frame[off + 0] != 0x00) return false;
            if (frame[off + 6] != 0x07 || frame[off + 7] != 0x80) return false;
            if (frame[off + 88] != RazerChecksum(frame, off)) return false;
            int rawLevel = frame[off + 9];
            if (rawLevel == 0) return false;
            percent = Math.Min(100, (rawLevel * 100 + 127) / 255);
            return true;
        }

        private static bool ParseRazerCharging(byte[] raw)
        {
            int off;
            byte[] frame = RazerFrame(raw, out off);
            if (frame == null) return false;
            if (frame[off + 0] != 0x02 && frame[off + 0] != 0x00) return false;
            if (frame[off + 6] != 0x07 || frame[off + 7] != 0x84) return false;
            if (frame[off + 88] != RazerChecksum(frame, off)) return false;
            return frame[off + 9] == 1 || frame[off + 11] == 1;
        }

        private static void CollectRazer(List<HidInfo> all, List<DeviceReading> output)
        {
            HashSet<int> seen = new HashSet<int>();
            for (int i = 0; i < all.Count; i++)
            {
                HidInfo info = all[i];
                if (info.VendorId != VID_RAZER || info.FeatureReportLen < 90) continue;
                if (seen.Contains(info.ProductId)) continue;
                seen.Add(info.ProductId);

                byte[] txIds = new byte[] { 0x1F, 0x3F, 0xFF };
                for (int t = 0; t < txIds.Length; t++)
                {
                    byte tx = txIds[t];
                    int off;
                    byte[] req = BuildRazerRequest(tx, 0x07, 0x80, out off);
                    byte[] send = info.FeatureReportLen == 90 ? Slice(req, 1, 90) : req;
                    byte[] reply = null;
                    try { reply = info.TransactFeature(send, 0x00, info.FeatureReportLen, 45); } catch { }
                    int percent;
                    if (reply == null || !ParseRazerBattery(reply, out percent)) continue;

                    bool charging = false;
                    byte[] chgReq = BuildRazerRequest(tx, 0x07, 0x84, out off);
                    byte[] chgSend = info.FeatureReportLen == 90 ? Slice(chgReq, 1, 90) : chgReq;
                    byte[] chgReply = null;
                    try { chgReply = info.TransactFeature(chgSend, 0x00, info.FeatureReportLen, 40); } catch { }
                    if (chgReply != null) charging = ParseRazerCharging(chgReply);

                    string name = string.IsNullOrEmpty(info.ProductName)
                        ? string.Format("Razer 无线外设 ({0:X4})", info.ProductId)
                        : info.ProductName.Trim();
                    string low = name.ToLowerInvariant();
                    if (low.IndexOf("blackshark", StringComparison.Ordinal) >= 0
                        || low.IndexOf("kraken", StringComparison.Ordinal) >= 0
                        || low.IndexOf("barracuda", StringComparison.Ordinal) >= 0
                        || low.IndexOf("nari", StringComparison.Ordinal) >= 0
                        || low.IndexOf("headset", StringComparison.Ordinal) >= 0)
                        break;
                    DeviceKind kind = (low.IndexOf("blackwidow", StringComparison.Ordinal) >= 0
                        || low.IndexOf("deathstalker", StringComparison.Ordinal) >= 0
                        || low.IndexOf("huntsman", StringComparison.Ordinal) >= 0
                        || low.IndexOf("keyboard", StringComparison.Ordinal) >= 0)
                        ? DeviceKind.Keyboard : DeviceKind.Mouse;

                    DeviceReading r = new DeviceReading();
                    r.Id = string.Format("hid:razer:{0:X4}", info.ProductId);
                    r.RawName = name;
                    r.DisplayName = Branding.GetDisplayName(name, kind);
                    r.Kind = kind;
                    r.Transport = "2.4G";
                    r.Percent = percent;
                    r.Charging = charging;
                    r.Connected = true;
                    r.Source = ReadingSource.RazerHid;
                    r.UpdatedAt = DateTime.Now;
                    output.Add(r);
                    break;
                }
            }
        }

        // =====================================================================
        // SteelSeries 鼠标 (cmd 0x92 / 0xD2)
        // =====================================================================
        private const int VID_STEELSERIES = 0x1038;

        private static bool ParseSteelSeriesMouse(byte cmd, byte[] raw, out int percent, out bool charging)
        {
            percent = 0; charging = false;
            if (raw == null || raw.Length < 4) return false;
            int off = raw[0] == 0x00 ? 1 : 0;
            if (raw.Length < off + 3 || raw[off] != cmd) return false;
            int b1 = raw[off + 1];
            int b2 = raw[off + 2];
            if (b2 >= 1 && b2 <= 100 && b1 <= 3)
            {
                percent = b2;
                charging = (b1 == 1 || b1 == 3);
                return true;
            }
            bool chg = (b1 & 0x80) != 0;
            int level = b1 & 0x7F;
            if (level >= 1 && level <= 100)
            {
                percent = level;
                charging = chg;
                return true;
            }
            return false;
        }

        private static void CollectSteelSeries(List<HidInfo> all, List<DeviceReading> output)
        {
            HashSet<int> seen = new HashSet<int>();
            for (int i = 0; i < all.Count; i++)
            {
                HidInfo info = all[i];
                if (info.VendorId != VID_STEELSERIES) continue;
                if (info.UsagePage < 0xFF00 || info.OutputReportLen <= 0 || info.InputReportLen <= 0) continue;
                if (seen.Contains(info.ProductId)) continue;
                seen.Add(info.ProductId);

                string name = string.IsNullOrEmpty(info.ProductName)
                    ? string.Format("SteelSeries 无线外设 ({0:X4})", info.ProductId)
                    : info.ProductName.Trim();
                string low = name.ToLowerInvariant();
                if (low.IndexOf("arctis", StringComparison.Ordinal) >= 0
                    || low.IndexOf("nova", StringComparison.Ordinal) >= 0
                    || low.IndexOf("headset", StringComparison.Ordinal) >= 0)
                    continue;

                byte[] cmds = new byte[] { 0x92, 0xD2 };
                for (int c = 0; c < cmds.Length; c++)
                {
                    byte cmd = cmds[c];
                    byte[] req = new byte[Math.Max(info.OutputReportLen, 64)];
                    req[0] = 0x00;
                    req[1] = cmd;
                    byte[] reply = null;
                    try
                    {
                        reply = info.TransactReport(req, info.InputReportLen, 150, 3, delegate(byte[] r)
                        {
                            return r.Length >= 3 && (r[0] == cmd || (r[0] == 0x00 && r[1] == cmd));
                        });
                    }
                    catch { }
                    int percent; bool charging;
                    if (reply != null && ParseSteelSeriesMouse(cmd, reply, out percent, out charging))
                    {
                        DeviceReading r = new DeviceReading();
                        r.Id = string.Format("hid:steelseries:{0:X4}", info.ProductId);
                        r.RawName = name;
                        r.DisplayName = Branding.GetDisplayName(name, DeviceKind.Mouse);
                        r.Kind = DeviceKind.Mouse;
                        r.Transport = "2.4G";
                        r.Percent = percent;
                        r.Charging = charging;
                        r.Connected = true;
                        r.Source = ReadingSource.SteelSeriesHid;
                        r.UpdatedAt = DateTime.Now;
                        output.Add(r);
                        break;
                    }
                }
            }
        }

        // =====================================================================
        // Corsair Bragi (Usage Page 0xFF42, GET 0x02, prop 0x0F / 0x10)
        // =====================================================================
        private const int VID_CORSAIR = 0x1B1C;

        private static byte[] BuildBragiGet(byte target, byte prop, int reportLen)
        {
            byte[] buf = new byte[Math.Max(64, reportLen)];
            buf[0] = 0x00;
            buf[1] = target;
            buf[2] = 0x02;
            buf[3] = prop;
            return buf;
        }

        private static bool ParseBragiU16(byte[] raw, byte expectedProp, out int value)
        {
            value = 0;
            if (raw == null || raw.Length < 7) return false;
            int off = (raw[0] == 0x00 || raw[0] == 0x01) ? 1 : 0;
            if (raw.Length < off + 6) return false;
            if (raw[off + 1] != 0x02 || raw[off + 2] != 0x00) return false;
            if (raw[off + 3] == expectedProp)
                value = raw[off + 4] | (raw[off + 5] << 8);
            else
                value = raw[off + 3] | (raw[off + 4] << 8);
            return true;
        }

        private static int NormalizeBragiPercent(int rawVal)
        {
            if (rawVal == 0) return -1;
            if (rawVal <= 100) return rawVal;
            if (rawVal <= 1000) return Math.Min(100, (rawVal + 5) / 10);
            return -1;
        }

        private static void CollectCorsair(List<HidInfo> all, List<DeviceReading> output)
        {
            HashSet<int> seen = new HashSet<int>();
            for (int i = 0; i < all.Count; i++)
            {
                HidInfo info = all[i];
                if (info.VendorId != VID_CORSAIR || info.UsagePage != 0xFF42 || info.OutputReportLen < 64) continue;
                if (seen.Contains(info.ProductId)) continue;
                seen.Add(info.ProductId);

                string baseName = string.IsNullOrEmpty(info.ProductName)
                    ? string.Format("Corsair 无线外设 ({0:X4})", info.ProductId)
                    : info.ProductName.Trim();
                string lowBase = baseName.ToLowerInvariant();
                if (lowBase.IndexOf("virtuoso", StringComparison.Ordinal) >= 0
                    || lowBase.IndexOf("hs80", StringComparison.Ordinal) >= 0
                    || lowBase.IndexOf("hs70", StringComparison.Ordinal) >= 0
                    || lowBase.IndexOf("void", StringComparison.Ordinal) >= 0
                    || lowBase.IndexOf("headset", StringComparison.Ordinal) >= 0)
                    continue;

                byte[] targets = new byte[] { 0x08, 0x09, 0x0A };
                for (int t = 0; t < targets.Length; t++)
                {
                    byte target = targets[t];
                    byte[] req = BuildBragiGet(target, 0x0F, info.OutputReportLen);
                    byte[] reply = null;
                    try { reply = info.TransactReport(req, info.InputReportLen, 140, 3, null); } catch { }
                    int rawVal;
                    if (reply == null || !ParseBragiU16(reply, 0x0F, out rawVal)) continue;
                    int percent = NormalizeBragiPercent(rawVal);
                    if (percent < 0) continue;

                    bool charging = false;
                    byte[] chgReq = BuildBragiGet(target, 0x10, info.OutputReportLen);
                    byte[] chgReply = null;
                    try { chgReply = info.TransactReport(chgReq, info.InputReportLen, 120, 3, null); } catch { }
                    int st;
                    if (chgReply != null && ParseBragiU16(chgReply, 0x10, out st))
                        charging = (st == 1 || st == 3);

                    string name = target == 0x08 ? baseName : baseName + " #" + (target - 0x08);
                    string low = name.ToLowerInvariant();
                    DeviceKind kind = (low.IndexOf("k57", StringComparison.Ordinal) >= 0
                        || low.IndexOf("k63", StringComparison.Ordinal) >= 0
                        || low.IndexOf("k70", StringComparison.Ordinal) >= 0
                        || low.IndexOf("k100", StringComparison.Ordinal) >= 0
                        || low.IndexOf("keyboard", StringComparison.Ordinal) >= 0)
                        ? DeviceKind.Keyboard : DeviceKind.Mouse;

                    DeviceReading r = new DeviceReading();
                    r.Id = string.Format("hid:corsair:{0:X4}:{1:X2}", info.ProductId, target);
                    r.RawName = name;
                    r.DisplayName = Branding.GetDisplayName(name, kind);
                    r.Kind = kind;
                    r.Transport = "2.4G";
                    r.Percent = percent;
                    r.Charging = charging;
                    r.Connected = true;
                    r.Source = ReadingSource.CorsairHid;
                    r.UpdatedAt = DateTime.Now;
                    output.Add(r);
                }
            }
        }

        // =====================================================================
        // HyperX 无线鼠标 (0x51 0x02)
        // =====================================================================
        private static bool ParseHyperX(byte[] raw, out int percent, out bool charging)
        {
            percent = 0; charging = false;
            if (raw == null || raw.Length < 8) return false;
            int off = raw[0] == 0x00 ? 1 : 0;
            if (raw.Length < off + 6) return false;
            if (raw[off] != 0x51 || raw[off + 1] != 0x02) return false;
            int[,] pairs = new int[,] { { 4, 5 }, { 3, 4 }, { 2, 3 } };
            for (int i = 0; i < 3; i++)
            {
                int pi = off + pairs[i, 0];
                int ci = off + pairs[i, 1];
                if (raw.Length <= ci) continue;
                int pct = raw[pi];
                int chg = raw[ci];
                if (pct >= 1 && pct <= 100 && chg <= 3)
                {
                    percent = pct;
                    charging = (chg == 1 || chg == 2);
                    return true;
                }
            }
            return false;
        }

        private static void CollectHyperX(List<HidInfo> all, List<DeviceReading> output)
        {
            HashSet<string> seen = new HashSet<string>();
            for (int i = 0; i < all.Count; i++)
            {
                HidInfo info = all[i];
                if (info.VendorId != 0x03F0 && info.VendorId != 0x0951) continue;
                if (info.UsagePage < 0xFF00 || info.OutputReportLen < 64 || info.InputReportLen < 64) continue;
                string name = string.IsNullOrEmpty(info.ProductName) ? "" : info.ProductName.Trim();
                string low = name.ToLowerInvariant();
                if (low.IndexOf("hyperx", StringComparison.Ordinal) < 0
                    && low.IndexOf("pulsefire", StringComparison.Ordinal) < 0)
                    continue;
                string seenKey = info.VendorId.ToString("X4") + ":" + info.ProductId.ToString("X4");
                if (seen.Contains(seenKey)) continue;
                seen.Add(seenKey);

                byte[] req = new byte[info.OutputReportLen];
                req[0] = 0x00;
                req[1] = 0x50;
                req[2] = 0x02;
                byte[] reply = null;
                try { reply = info.TransactReport(req, info.InputReportLen, 160, 3, null); } catch { }
                int percent; bool charging;
                if (reply == null || !ParseHyperX(reply, out percent, out charging)) continue;

                DeviceReading r = new DeviceReading();
                r.Id = string.Format("hid:hyperx:{0:X4}:{1:X4}", info.VendorId, info.ProductId);
                r.RawName = name;
                r.DisplayName = Branding.GetDisplayName(name, DeviceKind.Mouse);
                r.Kind = DeviceKind.Mouse;
                r.Transport = "2.4G";
                r.Percent = percent;
                r.Charging = charging;
                r.Connected = true;
                r.Source = ReadingSource.HyperXHid;
                r.UpdatedAt = DateTime.Now;
                output.Add(r);
            }
        }

        // =====================================================================
        // Glorious 无线鼠标 (Feature 0x83)
        // =====================================================================
        private static bool ParseGlorious(byte[] raw, out int percent, out bool charging)
        {
            percent = 0; charging = false;
            if (raw == null || raw.Length < 10) return false;
            int off = raw[0] == 0x00 ? 1 : 0;
            if (raw.Length < off + 9) return false;
            if (raw[off + 4] != 0x83 && raw[off + 5] != 0x83) return false;
            int status = raw[off + 5];
            int pct = Math.Min(100, (int)raw[off + 7]);
            if (pct == 0) return false;
            percent = pct;
            charging = (status == 0x01 || raw[off + 6] == 0x01);
            return true;
        }

        private static void CollectGlorious(List<HidInfo> all, List<DeviceReading> output)
        {
            HashSet<string> seen = new HashSet<string>();
            for (int i = 0; i < all.Count; i++)
            {
                HidInfo info = all[i];
                if (info.VendorId != 0x258A && info.VendorId != 0x093A) continue;
                if (info.FeatureReportLen < 65) continue;
                string name = string.IsNullOrEmpty(info.ProductName) ? "" : info.ProductName.Trim();
                string low = name.ToLowerInvariant();
                if (low.IndexOf("glorious", StringComparison.Ordinal) < 0
                    && low.IndexOf("model ", StringComparison.Ordinal) < 0)
                    continue;
                string seenKey = info.VendorId.ToString("X4") + ":" + info.ProductId.ToString("X4");
                if (seen.Contains(seenKey)) continue;
                seen.Add(seenKey);

                byte[] req = new byte[info.FeatureReportLen];
                req[0] = 0x00;
                req[3] = 0x02;
                req[4] = 0x02;
                req[6] = 0x83;
                byte[] reply = null;
                try { reply = info.TransactFeature(req, 0x00, info.FeatureReportLen, 50); } catch { }
                int percent; bool charging;
                if (reply == null || !ParseGlorious(reply, out percent, out charging)) continue;

                DeviceReading r = new DeviceReading();
                r.Id = string.Format("hid:glorious:{0:X4}:{1:X4}", info.VendorId, info.ProductId);
                r.RawName = name;
                r.DisplayName = Branding.GetDisplayName(name, DeviceKind.Mouse);
                r.Kind = DeviceKind.Mouse;
                r.Transport = "2.4G";
                r.Percent = percent;
                r.Charging = charging;
                r.Connected = true;
                r.Source = ReadingSource.GloriousHid;
                r.UpdatedAt = DateTime.Now;
                output.Add(r);
            }
        }

        // =====================================================================
        // 狼途 / YJX 芯片 2.4G 接收器协议（65 字节 Vendor HID 通道，UsagePage 0xFF01 / Usage 0x10）
        // 报文格式参考狼途 M8 官方网页驱动公开的前端协议：写入 65 字节查询帧，读取带报告 ID 的 65 字节响应。
        // 电量查询帧：00 55 30 A5 0B 2E 01 01 01 00 ...；响应 [9] = 电量百分比，[10] = 充电标志（1 = 充电中）。
        // =====================================================================
        private const int VID_YJX = 0xA8A5;
        private const int PID_YJX_LT_M8_24G = 0x2255;

        private static bool IsYjxCandidate(HidInfo dev)
        {
            if (dev.UsagePage != 0xFF01 || dev.Usage != 0x10) return false;
            if (dev.InputReportLen < 65 || dev.OutputReportLen < 65) return false;
            if (dev.VendorId == VID_YJX) return true;
            string prod = (dev.ProductName ?? "").ToLowerInvariant();
            return prod.IndexOf("lt m8", StringComparison.Ordinal) >= 0
                || prod.IndexOf("m8se", StringComparison.Ordinal) >= 0;
        }

        private static byte[] BuildYjxBatteryRequest(int outLen)
        {
            byte[] buf = new byte[Math.Max(65, outLen)];
            buf[0] = 0x00;   // Report ID
            buf[1] = 0x55;
            buf[2] = 0x30;   // 命令：读取电量/基础状态
            buf[3] = 0xA5;
            buf[4] = 0x0B;
            buf[5] = 0x2E;
            buf[6] = 0x01;
            buf[7] = 0x01;
            buf[8] = 0x01;
            return buf;
        }

        private static bool IsYjxBatteryReply(byte[] raw)
        {
            return raw != null && raw.Length >= 11
                && raw[0] == 0x00 && raw[1] == 0xAA
                && raw[2] == 0x30 && raw[3] == 0xA5
                && raw[6] == 0x01 && raw[7] == 0x01 && raw[8] == 0x01;
        }

        private static void CollectYjxChip(List<HidInfo> all, List<DeviceReading> output)
        {
            HashSet<string> seen = new HashSet<string>();
            for (int i = 0; i < all.Count; i++)
            {
                HidInfo info = all[i];
                if (!IsYjxCandidate(info)) continue;
                string seenKey = info.VendorId.ToString("X4") + ":" + info.ProductId.ToString("X4");
                if (seen.Contains(seenKey)) continue;
                seen.Add(seenKey);

                byte[] req = BuildYjxBatteryRequest(info.OutputReportLen);
                int readLen = Math.Max(65, info.InputReportLen);
                byte[] reply = null;
                try
                {
                    // 接收器会周期性上报状态帧（AA E6 ...），最多连读 16 帧以等待本次查询的响应（AA 30 A5 ...）
                    reply = info.TransactReport(req, readLen, 90, 16, IsYjxBatteryReply);
                }
                catch { }
                if (reply == null || !IsYjxBatteryReply(reply)) continue;

                int pct = reply[9];
                if (pct <= 0 || pct > 100) continue;
                int chargeRaw = reply[10];

                string name = string.IsNullOrEmpty(info.ProductName)
                    ? (info.ProductId == PID_YJX_LT_M8_24G ? "LT M8 2.4G" : string.Format("2.4G 接收器 ({0:X4}:{1:X4})", info.VendorId, info.ProductId))
                    : info.ProductName.Trim();
                DeviceReading r = new DeviceReading();
                r.Id = string.Format("hid:yjx:{0:X4}:{1:X4}", info.VendorId, info.ProductId);
                r.RawName = name;
                r.DisplayName = Branding.GetDisplayName(name, DeviceKind.Mouse);
                r.Kind = DeviceKind.Mouse;
                r.Transport = "2.4G";
                r.Percent = pct;
                r.Charging = chargeRaw == 1;
                r.Connected = true;
                r.Source = ReadingSource.YjxChip;
                r.UpdatedAt = DateTime.Now;
                output.Add(r);
            }
        }
    }
}
