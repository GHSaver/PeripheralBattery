using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace PeripheralBattery
{
    public static class BluetoothProvider
    {
        private static readonly Guid BatteryServiceUuid = new Guid("0000180f-0000-1000-8000-00805f9b34fb");
        private static readonly Guid BatteryLevelUuid = new Guid("00002a19-0000-1000-8000-00805f9b34fb");
        private static readonly Guid BatteryLevelStatusUuid = new Guid("00002bed-0000-1000-8000-00805f9b34fb");

        private class BtCandidate
        {
            public string InstanceId;
            public string Name;
            public ulong Address;
            public DeviceKind Kind;
            public bool IsBle;
            public int? PnpPercent;
            public bool PnpCharging;
            public DateTime? PnpUpdated;
        }

        private class GattReading
        {
            public bool DeviceFound;
            public bool Connected;
            public bool HasBatteryService;
            public int? Percent;
            public bool Live;
            public bool ChargingKnown;
            public bool Charging;
        }

        public static async Task<List<DeviceReading>> CollectAsync()
        {
            List<DeviceReading> result = new List<DeviceReading>();
            List<BtCandidate> candidates = new List<BtCandidate>();
            List<PnpDevice> devices = PnpNative.EnumeratePresentDevices();
            for (int i = 0; i < devices.Count; i++)
            {
                PnpDevice d = devices[i];
                string id = d.InstanceId ?? "";
                bool isBle = id.StartsWith("BTHLE\\DEV_", StringComparison.OrdinalIgnoreCase);
                bool isClassic = id.StartsWith("BTHENUM\\DEV_", StringComparison.OrdinalIgnoreCase);
                if (!isBle && !isClassic) continue;

                ulong? addr = ParseAddress(id);
                if (!addr.HasValue) continue;

                DeviceKind? kind = ClassifyKind(d);
                if (!kind.HasValue) continue;

                // 跳过长期未连接的陈旧配对记录（例如几年前用过的旧鼠标），避免每轮都等待其连接超时
                if (d.LastConnectedLocal.HasValue && (DateTime.Now - d.LastConnectedLocal.Value).TotalDays > 30) continue;

                BtCandidate c = new BtCandidate();
                c.InstanceId = id;
                c.Name = string.IsNullOrEmpty(d.FriendlyName) ? ("蓝牙设备 " + addr.Value.ToString("X")) : d.FriendlyName.Trim();
                c.Address = addr.Value;
                c.Kind = kind.Value;
                c.IsBle = isBle;
                c.PnpPercent = d.BatteryPercent;
                c.PnpCharging = d.Charging;
                c.PnpUpdated = d.BatteryUpdatedLocal;
                candidates.Add(c);
            }

            if (candidates.Count == 0) return result;

            // 并行读取，每台设备内部另有限时保护
            List<Task<GattReading>> tasks = new List<Task<GattReading>>();
            for (int i = 0; i < candidates.Count; i++)
            {
                BtCandidate c = candidates[i];
                if (!c.IsBle)
                {
                    tasks.Add(Task.FromResult(new GattReading()));
                }
                else
                {
                    tasks.Add(ReadWithTimeout(c.Address, 6500));
                }
            }
            GattReading[] gatts = await Task.WhenAll(tasks.ToArray());

            for (int i = 0; i < candidates.Count; i++)
            {
                BtCandidate c = candidates[i];
                GattReading g = gatts[i];
                DeviceReading r = new DeviceReading();
                r.Id = "bt:" + c.InstanceId.ToLowerInvariant();
                r.RawName = c.Name;
                r.DisplayName = Branding.GetDisplayName(c.Name, c.Kind);
                r.Kind = c.Kind;
                r.Transport = "蓝牙";
                r.Connected = g.Connected;

                if (g.Percent.HasValue)
                {
                    r.Percent = g.Percent.Value;
                    r.Source = g.Live ? ReadingSource.GattLive : ReadingSource.GattCached;
                    r.Charging = g.ChargingKnown ? g.Charging : c.PnpCharging;
                    if (g.Live)
                    {
                        r.UpdatedAt = DateTime.Now;
                        r.Connected = true;
                    }
                    else
                    {
                        r.UpdatedAt = c.PnpUpdated;
                    }
                    result.Add(r);
                }
                else if (c.PnpPercent.HasValue)
                {
                    r.Percent = c.PnpPercent.Value;
                    r.Source = ReadingSource.PnpCached;
                    r.Charging = c.PnpCharging;
                    r.UpdatedAt = c.PnpUpdated;
                    result.Add(r);
                }
                else if (g.Connected)
                {
                    // 设备在线，但没有任何标准电量通道（例如部分仅靠指示灯显示电量的蓝牙鼠标）
                    r.Percent = null;
                    r.Source = ReadingSource.Unknown;
                    r.Charging = false;
                    r.UpdatedAt = null;
                    result.Add(r);
                }
                // 离线、无电量、无连接的陈旧配对记录直接忽略，避免列表里出现无关设备
            }
            return result;
        }

        private static async Task<GattReading> ReadWithTimeout(ulong address, int timeoutMs)
        {
            Task<GattReading> task = ReadGattAsync(address);
            Task finished = await Task.WhenAny(task, Task.Delay(timeoutMs));
            if (finished == task)
            {
                try { return await task; }
                catch { return new GattReading(); }
            }
            return new GattReading();
        }

        private static async Task<GattReading> ReadGattAsync(ulong address)
        {
            GattReading res = new GattReading();
            BluetoothLEDevice dev = null;
            GattDeviceService svc = null;
            try
            {
                dev = await BluetoothLEDevice.FromBluetoothAddressAsync(address);
                if (dev == null) return res;
                res.DeviceFound = true;
                res.Connected = dev.ConnectionStatus == BluetoothConnectionStatus.Connected;

                bool liveMode = res.Connected;
                GattCharacteristic levelChar = null;

                if (res.Connected)
                {
                    // 快速路径：复用系统已缓存的服务/特征表，只对“读数”发起实时请求，
                    // 避免每轮都做完整的 GATT 实时发现（实测可把约 5 秒缩短到约 1.5 秒）
                    svc = await FindServiceAsync(dev, BatteryServiceUuid, BluetoothCacheMode.Cached);
                    if (svc != null) levelChar = await FindCharacteristicAsync(svc, BatteryLevelUuid, BluetoothCacheMode.Cached);
                    res.HasBatteryService = svc != null;
                    if (svc == null || levelChar == null)
                    {
                        // 系统缓存里没有该设备（首次发现或缓存表陈旧）：做一次完整实时发现
                        try { if (svc != null) svc.Dispose(); } catch { }
                        svc = null;
                        svc = await FindServiceAsync(dev, BatteryServiceUuid, BluetoothCacheMode.Uncached);
                        if (svc == null) return res;
                        res.HasBatteryService = true;
                        levelChar = await FindCharacteristicAsync(svc, BatteryLevelUuid, BluetoothCacheMode.Uncached);
                        if (levelChar == null) return res;
                    }
                }
                else
                {
                    liveMode = false;
                    svc = await FindServiceAsync(dev, BatteryServiceUuid, BluetoothCacheMode.Cached);
                    if (svc == null) return res;
                    res.HasBatteryService = true;
                    levelChar = await FindCharacteristicAsync(svc, BatteryLevelUuid, BluetoothCacheMode.Cached);
                    if (levelChar == null) return res;
                }

                BluetoothCacheMode readMode = liveMode ? BluetoothCacheMode.Uncached : BluetoothCacheMode.Cached;
                byte[] val = await ReadBytesAsync(levelChar, readMode);
                if ((val == null || val.Length == 0) && liveMode)
                {
                    // 实时读取失败（例如设备刚休眠）：退回系统缓存读数并标记为非实时
                    val = await ReadBytesAsync(levelChar, BluetoothCacheMode.Cached);
                    if (val != null && val.Length > 0) liveMode = false;
                }
                if (val != null && val.Length >= 1 && val[0] <= 100)
                {
                    res.Percent = val[0];
                    res.Live = liveMode && readMode == BluetoothCacheMode.Uncached;
                }

                // 可选：Battery Level Status (0x2BED) 提供充电状态；只用缓存特征表查找，避免额外耗时
                GattCharacteristic statusChar = await FindCharacteristicAsync(svc, BatteryLevelStatusUuid, BluetoothCacheMode.Cached);
                if (statusChar != null)
                {
                    byte[] st = await ReadBytesAsync(statusChar, liveMode ? BluetoothCacheMode.Uncached : BluetoothCacheMode.Cached);
                    if (st == null && liveMode) st = await ReadBytesAsync(statusChar, BluetoothCacheMode.Cached);
                    if (st != null && st.Length >= 1)
                    {
                        int flags = st[0];
                        int present = flags & 0x03;
                        int wired = (flags >> 2) & 0x03;
                        int wireless = (flags >> 4) & 0x03;
                        int chargeState = (flags >> 6) & 0x03;
                        if (present == 1 || present == 2 || wired != 0 || wireless != 0 || chargeState != 0)
                        {
                            res.ChargingKnown = true;
                            res.Charging = chargeState == 1 || wired == 1 || wireless == 1;
                        }
                    }
                }
            }
            catch
            {
            }
            finally
            {
                try { if (svc != null) svc.Dispose(); } catch { }
                try { if (dev != null) dev.Dispose(); } catch { }
            }
            return res;
        }

        private static async Task<GattDeviceService> FindServiceAsync(BluetoothLEDevice dev, Guid uuid, BluetoothCacheMode mode)
        {
            try
            {
                GattDeviceServicesResult r = await dev.GetGattServicesForUuidAsync(uuid, mode);
                if (r.Status != GattCommunicationStatus.Success) return null;
                foreach (GattDeviceService s in r.Services) return s;
            }
            catch { }
            return null;
        }

        private static async Task<GattCharacteristic> FindCharacteristicAsync(GattDeviceService svc, Guid uuid, BluetoothCacheMode mode)
        {
            try
            {
                GattCharacteristicsResult r = await svc.GetCharacteristicsForUuidAsync(uuid, mode);
                if (r.Status != GattCommunicationStatus.Success) return null;
                foreach (GattCharacteristic c in r.Characteristics) return c;
            }
            catch { }
            return null;
        }

        private static async Task<byte[]> ReadBytesAsync(GattCharacteristic ch, BluetoothCacheMode mode)
        {
            try
            {
                GattReadResult r = await ch.ReadValueAsync(mode);
                if (r.Status != GattCommunicationStatus.Success || r.Value == null) return null;
                DataReader reader = DataReader.FromBuffer(r.Value);
                byte[] bytes = new byte[r.Value.Length];
                reader.ReadBytes(bytes);
                return bytes;
            }
            catch { return null; }
        }

        private static ulong? ParseAddress(string instanceId)
        {
            int idx = instanceId.IndexOf("DEV_", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return null;
            string rest = instanceId.Substring(idx + 4);
            int slash = rest.IndexOf('\\');
            if (slash >= 0) rest = rest.Substring(0, slash);
            rest = rest.Trim();
            if (rest.Length != 12) return null;
            ulong addr;
            if (!ulong.TryParse(rest, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out addr)) return null;
            return addr;
        }

        private static DeviceKind? ClassifyKind(PnpDevice d)
        {
            bool catKb = false, catMouse = false;
            if (d.Categories != null)
            {
                for (int i = 0; i < d.Categories.Length; i++)
                {
                    string c = d.Categories[i] ?? "";
                    if (c.IndexOf("Input.Keyboard", StringComparison.OrdinalIgnoreCase) >= 0) catKb = true;
                    if (c.IndexOf("Input.Mouse", StringComparison.OrdinalIgnoreCase) >= 0) catMouse = true;
                }
            }
            if (catKb && !catMouse) return DeviceKind.Keyboard;
            if (catMouse && !catKb) return DeviceKind.Mouse;

            string name = (d.FriendlyName ?? "").ToLowerInvariant();
            bool nameMouse = name.IndexOf("mouse", StringComparison.Ordinal) >= 0 || name.IndexOf("鼠标", StringComparison.Ordinal) >= 0;
            bool nameKb = name.IndexOf("keyboard", StringComparison.Ordinal) >= 0 || name.IndexOf("键盘", StringComparison.Ordinal) >= 0;
            if (nameMouse && !nameKb) return DeviceKind.Mouse;
            if (nameKb && !nameMouse) return DeviceKind.Keyboard;
            if (name.IndexOf("k980", StringComparison.Ordinal) >= 0) return DeviceKind.Keyboard;
            if (name.IndexOf("m8", StringComparison.Ordinal) >= 0) return DeviceKind.Mouse;
            if (catMouse) return DeviceKind.Mouse;
            if (catKb) return DeviceKind.Keyboard;
            return null;
        }
    }
}
