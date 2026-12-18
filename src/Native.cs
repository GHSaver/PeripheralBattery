using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace PeripheralBattery
{
    public class PnpDevice
    {
        public string InstanceId;
        public string FriendlyName;
        public string[] Categories;
        public int? BatteryPercent;
        public bool Charging;
        public DateTime? BatteryUpdatedLocal;
        public DateTime? LastConnectedLocal;
    }

    internal static class PnpNative
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVINFO_DATA
        {
            public int cbSize;
            public Guid ClassGuid;
            public uint DevInst;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DEVPROPKEY
        {
            public Guid fmtid;
            public uint pid;
            public DEVPROPKEY(string g, uint p) { fmtid = new Guid(g); pid = p; }
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevs(IntPtr classGuid, string enumerator, IntPtr hwndParent, uint flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref SP_DEVINFO_DATA data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInstanceId(IntPtr set, ref SP_DEVINFO_DATA data, StringBuilder id, int size, out int req);
        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiGetDevicePropertyW(IntPtr set, ref SP_DEVINFO_DATA data, ref DEVPROPKEY key, out uint type, IntPtr buf, uint size, out uint req, uint flags);
        [DllImport("setupapi.dll")]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        private static readonly DEVPROPKEY PK_FriendlyName = new DEVPROPKEY("a45c254e-df1c-4efd-8020-67d146a850e0", 14);
        private static readonly DEVPROPKEY PK_Category = new DEVPROPKEY("78c34fc8-104a-4aca-9ea4-524d52996e57", 90);
        private static readonly DEVPROPKEY PK_BatteryLevel = new DEVPROPKEY("104ea319-6ee2-4701-bd47-8ddbf425bbe5", 2);
        private static readonly DEVPROPKEY PK_BatteryCharging = new DEVPROPKEY("104ea319-6ee2-4701-bd47-8ddbf425bbe5", 3);
        private static readonly DEVPROPKEY PK_BatteryUpdated = new DEVPROPKEY("104ea319-6ee2-4701-bd47-8ddbf425bbe5", 7);
        private static readonly DEVPROPKEY PK_LastConnected = new DEVPROPKEY("2bd67d8b-8beb-48d5-87e0-6cda3428040a", 11);

        private static byte[] GetProp(IntPtr set, ref SP_DEVINFO_DATA d, DEVPROPKEY key, out uint type)
        {
            type = 0;
            uint req = 0;
            SetupDiGetDevicePropertyW(set, ref d, ref key, out type, IntPtr.Zero, 0, out req, 0);
            if (req == 0) return null;
            if (req > 65536) req = 65536;
            IntPtr buf = Marshal.AllocHGlobal((int)req);
            try
            {
                uint got = 0;
                if (!SetupDiGetDevicePropertyW(set, ref d, ref key, out type, buf, req, out got, 0)) return null;
                if (got == 0) return null;
                byte[] res = new byte[got];
                Marshal.Copy(buf, res, 0, (int)got);
                return res;
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }

        private static string DecodeString(byte[] b)
        {
            if (b == null) return null;
            return Encoding.Unicode.GetString(b).TrimEnd('\0').Trim();
        }

        public static List<PnpDevice> EnumeratePresentDevices()
        {
            List<PnpDevice> list = new List<PnpDevice>();
            IntPtr set = IntPtr.Zero;
            try
            {
                // DIGCF_ALLCLASSES | DIGCF_PRESENT
                set = SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, 0x4 | 0x2);
                if (set == IntPtr.Zero || set == new IntPtr(-1)) return list;
                SP_DEVINFO_DATA d = new SP_DEVINFO_DATA();
                d.cbSize = Marshal.SizeOf(typeof(SP_DEVINFO_DATA));
                for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref d); i++)
                {
                    StringBuilder sb = new StringBuilder(512);
                    int req;
                    if (!SetupDiGetDeviceInstanceId(set, ref d, sb, sb.Capacity, out req)) continue;
                    string id = sb.ToString();
                    uint type;
                    PnpDevice dev = new PnpDevice();
                    dev.InstanceId = id;
                    dev.FriendlyName = DecodeString(GetProp(set, ref d, PK_FriendlyName, out type));

                    byte[] cat = GetProp(set, ref d, PK_Category, out type);
                    if (cat != null)
                    {
                        string joined = Encoding.Unicode.GetString(cat).TrimEnd('\0');
                        dev.Categories = joined.Split(new char[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
                    }
                    else
                    {
                        dev.Categories = new string[0];
                    }

                    byte[] lvl = GetProp(set, ref d, PK_BatteryLevel, out type);
                    if (lvl != null && lvl.Length >= 1 && type == 0x03 /* DEVPROP_TYPE_BYTE */ && lvl[0] <= 100)
                        dev.BatteryPercent = (int)lvl[0];

                    byte[] chg = GetProp(set, ref d, PK_BatteryCharging, out type);
                    if (chg != null && chg.Length >= 1)
                        dev.Charging = (chg[0] != 0 || (type == 0x11 && chg.Length >= 2 && (chg[0] | chg[1]) != 0));

                    byte[] upd = GetProp(set, ref d, PK_BatteryUpdated, out type);
                    if (upd != null && upd.Length >= 8 && type == 0x10 /* DEVPROP_TYPE_FILETIME */)
                    {
                        long ft = BitConverter.ToInt64(upd, 0);
                        if (ft > 0)
                        {
                            try { dev.BatteryUpdatedLocal = DateTime.FromFileTimeUtc(ft).ToLocalTime(); }
                            catch { }
                        }
                    }

                    // 最近连接时间用于过滤早已不再使用的陈旧配对记录
                    byte[] lastConn = GetProp(set, ref d, PK_LastConnected, out type);
                    if (lastConn != null && lastConn.Length >= 8 && type == 0x10)
                    {
                        long ft = BitConverter.ToInt64(lastConn, 0);
                        if (ft > 0)
                        {
                            try { dev.LastConnectedLocal = DateTime.FromFileTimeUtc(ft); }
                            catch { }
                        }
                    }
                    list.Add(dev);
                }
            }
            catch { }
            finally
            {
                if (set != IntPtr.Zero && set != new IntPtr(-1)) SetupDiDestroyDeviceInfoList(set);
            }
            return list;
        }
    }

    public class HidInfo
    {
        public string Path;
        public string StableKey;
        public int VendorId;
        public int ProductId;
        public int UsagePage;
        public int Usage;
        public int InputReportLen;
        public int OutputReportLen;
        public int FeatureReportLen;
        public string Manufacturer;
        public string ProductName;

        public string DisplayName
        {
            get
            {
                if (!string.IsNullOrEmpty(ProductName)) return ProductName;
                return string.Format("HID 外设 ({0:X4}:{1:X4})", VendorId, ProductId);
            }
        }

        private SafeFileHandle Open(bool write)
        {
            uint access = write ? (0x80000000u | 0x40000000u) : 0x80000000u;
            return NativeHid.CreateFile(Path, access, 3u, IntPtr.Zero, 3u, 0x40000000u /* FILE_FLAG_OVERLAPPED */, IntPtr.Zero);
        }

        public byte[] ReadReport(int len, int timeoutMs)
        {
            using (SafeFileHandle h = Open(false))
            {
                if (h.IsInvalid) return null;
                byte[] buf = new byte[Math.Max(8, len)];
                int got;
                if (!NativeHid.OverlappedIo(h.DangerousGetHandle(), buf, false, timeoutMs, out got) || got <= 0) return null;
                if (got < buf.Length) Array.Resize(ref buf, got);
                return buf;
            }
        }

        public byte[] TransactReport(byte[] packet, int readLen, int timeoutMs, int maxReads, Func<byte[], bool> predicate)
        {
            using (SafeFileHandle h = Open(true))
            {
                if (h.IsInvalid) return null;
                int written;
                if (!NativeHid.OverlappedIo(h.DangerousGetHandle(), packet, true, timeoutMs, out written)) return null;
                int reads = Math.Max(1, maxReads);
                for (int i = 0; i < reads; i++)
                {
                    byte[] buf = new byte[Math.Max(8, readLen)];
                    int got;
                    if (!NativeHid.OverlappedIo(h.DangerousGetHandle(), buf, false, timeoutMs, out got) || got <= 0) break;
                    if (got < buf.Length) Array.Resize(ref buf, got);
                    if (predicate == null || predicate(buf)) return buf;
                }
                return null;
            }
        }

        public byte[] TransactFeature(byte[] packet, byte readReportId, int readLen, int waitMs)
        {
            SafeFileHandle h = Open(true);
            if (h.IsInvalid)
            {
                h.Dispose();
                h = Open(false);
            }
            if (h.IsInvalid)
            {
                h.Dispose();
                return null;
            }
            using (h)
            {
                bool setOk = NativeHid.HidD_SetFeature(h, packet, (uint)packet.Length);
                if (!setOk) return null;
                if (waitMs > 0) Thread.Sleep(waitMs);
                int target = Math.Max(8, Math.Max(readLen, FeatureReportLen));
                byte[] buf = new byte[target];
                buf[0] = readReportId;
                if (!NativeHid.HidD_GetFeature(h, buf, (uint)buf.Length)) return null;
                return buf;
            }
        }

        public byte[] GetFeature(byte reportId, int len)
        {
            using (SafeFileHandle h = Open(false))
            {
                if (h.IsInvalid) return null;
                int target = Math.Max(8, Math.Max(len, FeatureReportLen));
                byte[] buf = new byte[target];
                buf[0] = reportId;
                if (!NativeHid.HidD_GetFeature(h, buf, (uint)buf.Length)) return null;
                return buf;
            }
        }

        public byte[] GetInputReport(byte reportId, int len)
        {
            using (SafeFileHandle h = Open(false))
            {
                if (h.IsInvalid) return null;
                int target = Math.Max(8, len);
                byte[] buf = new byte[target];
                buf[0] = reportId;
                if (!NativeHid.HidD_GetInputReport(h, buf, (uint)buf.Length)) return null;
                return buf;
            }
        }
    }

    public static class NativeHid
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SP_DEVICE_INTERFACE_DETAIL_DATA
        {
            public int cbSize;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 512)]
            public string DevicePath;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HIDD_ATTRIBUTES
        {
            public int Size;
            public ushort VendorID;
            public ushort ProductID;
            public ushort VersionNumber;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HIDP_CAPS
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        [DllImport("hid.dll")]
        private static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
        [DllImport("hid.dll")]
        private static extern bool HidD_FreePreparsedData(IntPtr p);
        [DllImport("hid.dll")]
        private static extern int HidP_GetCaps(IntPtr p, out HIDP_CAPS c);
        [DllImport("hid.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool HidD_GetProductString(SafeFileHandle h, byte[] buf, uint len);
        [DllImport("hid.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool HidD_GetManufacturerString(SafeFileHandle h, byte[] buf, uint len);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr hwnd, int flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr h, IntPtr dd, ref Guid g, int idx, out SP_DEVICE_INTERFACE_DATA d);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr h, ref SP_DEVICE_INTERFACE_DATA d, ref SP_DEVICE_INTERFACE_DETAIL_DATA dd, int size, out int needed, IntPtr ov);
        [DllImport("setupapi.dll")]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr h);
        [DllImport("hid.dll", SetLastError = true)]
        internal static extern bool HidD_GetFeature(SafeFileHandle h, byte[] buf, uint len);
        [DllImport("hid.dll", SetLastError = true)]
        internal static extern bool HidD_SetFeature(SafeFileHandle h, byte[] buf, uint len);
        [DllImport("hid.dll", SetLastError = true)]
        internal static extern bool HidD_GetInputReport(SafeFileHandle h, byte[] buf, uint len);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadFile(IntPtr h, IntPtr buf, uint n, IntPtr read, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteFile(IntPtr h, IntPtr buf, uint n, IntPtr written, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetOverlappedResult(IntPtr h, IntPtr ov, out uint transferred, bool wait);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CancelIoEx(IntPtr h, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateEvent(IntPtr sec, bool manualReset, bool initialState, IntPtr name);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr h);

        private const int ERROR_IO_PENDING = 997;
        private const uint WAIT_OBJECT_0 = 0;

        internal static bool OverlappedIo(IntPtr handle, byte[] data, bool write, int timeoutMs, out int transferred)
        {
            transferred = 0;
            IntPtr ev = CreateEvent(IntPtr.Zero, true, false, IntPtr.Zero);
            if (ev == IntPtr.Zero) return false;
            int ovSize = IntPtr.Size == 8 ? 32 : 20;
            IntPtr ov = Marshal.AllocHGlobal(ovSize);
            for (int i = 0; i < ovSize; i++) Marshal.WriteByte(ov, i, 0);
            // hEvent 偏移：x64 = 24, x86 = 16
            Marshal.WriteIntPtr(ov, IntPtr.Size == 8 ? 24 : 16, ev);
            GCHandle pin = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                IntPtr ptr = pin.AddrOfPinnedObject();
                bool ok = write
                    ? WriteFile(handle, ptr, (uint)data.Length, IntPtr.Zero, ov)
                    : ReadFile(handle, ptr, (uint)data.Length, IntPtr.Zero, ov);
                if (!ok)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err != ERROR_IO_PENDING) return false;
                    uint w = WaitForSingleObject(ev, (uint)Math.Max(1, timeoutMs));
                    if (w != WAIT_OBJECT_0)
                    {
                        CancelIoEx(handle, ov);
                        uint dummy;
                        GetOverlappedResult(handle, ov, out dummy, true);
                        return false;
                    }
                }
                uint bytes;
                if (!GetOverlappedResult(handle, ov, out bytes, true)) return false;
                transferred = (int)bytes;
                return true;
            }
            finally
            {
                pin.Free();
                Marshal.FreeHGlobal(ov);
                CloseHandle(ev);
            }
        }

        private static string DecodeWide(byte[] b)
        {
            if (b == null) return null;
            string s = Encoding.Unicode.GetString(b).TrimEnd('\0').Trim();
            return s.Length == 0 ? null : s;
        }

        public static List<HidInfo> Enumerate()
        {
            List<HidInfo> result = new List<HidInfo>();
            IntPtr set = IntPtr.Zero;
            try
            {
                Guid hidGuid;
                HidD_GetHidGuid(out hidGuid);
                set = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, 0x12 /* PRESENT | DEVICEINTERFACE */);
                if (set == IntPtr.Zero || set == new IntPtr(-1)) return result;
                SP_DEVICE_INTERFACE_DATA did = new SP_DEVICE_INTERFACE_DATA();
                did.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, i, out did); i++)
                {
                    int need = 0;
                    SP_DEVICE_INTERFACE_DETAIL_DATA det = new SP_DEVICE_INTERFACE_DETAIL_DATA();
                    det.cbSize = IntPtr.Size == 8 ? 8 : 5;
                    if (!SetupDiGetDeviceInterfaceDetail(set, ref did, ref det, Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DETAIL_DATA)), out need, IntPtr.Zero))
                        continue;
                    string path = det.DevicePath;
                    if (string.IsNullOrEmpty(path)) continue;

                    using (SafeFileHandle h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                    {
                        if (h.IsInvalid) continue;
                        HIDD_ATTRIBUTES attr = new HIDD_ATTRIBUTES();
                        attr.Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES));
                        if (!HidD_GetAttributes(h, ref attr)) continue;

                        HIDP_CAPS caps = new HIDP_CAPS();
                        caps.Reserved = new ushort[17];
                        bool capsOk = false;
                        IntPtr pre;
                        if (HidD_GetPreparsedData(h, out pre))
                        {
                            capsOk = HidP_GetCaps(pre, out caps) >= 0x00110000;
                            HidD_FreePreparsedData(pre);
                        }
                        if (!capsOk) continue;

                        byte[] pbuf = new byte[256];
                        string product = HidD_GetProductString(h, pbuf, (uint)pbuf.Length) ? DecodeWide(pbuf) : null;
                        Array.Clear(pbuf, 0, pbuf.Length);
                        string mfg = HidD_GetManufacturerString(h, pbuf, (uint)pbuf.Length) ? DecodeWide(pbuf) : null;

                        string[] parts = path.Split('#');
                        string stable = (parts.Length > 2 ? parts[2] : path).ToLowerInvariant();

                        HidInfo info = new HidInfo();
                        info.Path = path;
                        info.StableKey = stable;
                        info.VendorId = attr.VendorID;
                        info.ProductId = attr.ProductID;
                        info.UsagePage = caps.UsagePage;
                        info.Usage = caps.Usage;
                        info.InputReportLen = caps.InputReportByteLength;
                        info.OutputReportLen = caps.OutputReportByteLength;
                        info.FeatureReportLen = caps.FeatureReportByteLength;
                        info.ProductName = product;
                        info.Manufacturer = mfg;
                        result.Add(info);
                    }
                }
            }
            catch { }
            finally
            {
                if (set != IntPtr.Zero && set != new IntPtr(-1)) SetupDiDestroyDeviceInfoList(set);
            }
            return result;
        }
    }
}
