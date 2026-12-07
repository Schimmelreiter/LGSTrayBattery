using LGSTrayPrimitives;
using LGSTrayPrimitives.MessageStructs;
using LGSTrayHID.Features;
using System.Text;

using static LGSTrayHID.HidppDevices;

#if DEBUG
using Log = System.Console;
#else
using Log = System.Diagnostics.Debug;
#endif

namespace LGSTrayHID
{
    public class HidppDevice
    {
        private readonly SemaphoreSlim _initSemaphore = new(1, 1);
        private Func<HidppDevice, Task<BatteryUpdateReturn?>>? _getBatteryAsync;

        public string DeviceName { get; private set; } = string.Empty;
        public int DeviceType { get; private set; } = 3;
        public string Identifier { get; private set; } = string.Empty;

        private BatteryUpdateReturn lastBatteryReturn;
        private DateTimeOffset lastUpdate = DateTimeOffset.MinValue;

        // No answer to battery queries since (a sleeping device does not answer; only long gaps are logged)
        private DateTimeOffset? _noAnswerSince;
        private bool _noAnswerLogged;
        private static readonly TimeSpan NoAnswerLogAfter = TimeSpan.FromMinutes(30);

        // Set when a reconnect replaced this device; ends its battery loop
        private volatile bool _stopped;
        public void Stop() => _stopped = true;

        // Reading name and serial number again if the answer was garbage
        private const int MaxInitAttempts = 3;
        private static readonly TimeSpan InitRetryDelay = TimeSpan.FromSeconds(5);

        private readonly HidppDevices _parent;
        public HidppDevices Parent => _parent;

        private readonly byte _deviceIdx;
        public byte DeviceIdx => _deviceIdx;

        private readonly Dictionary<ushort, byte> _featureMap = [];
        public Dictionary<ushort, byte> FeatureMap => _featureMap;

        public HidppDevice(HidppDevices parent, byte deviceIdx)
        {
            _parent = parent;
            _deviceIdx = deviceIdx;
        }

        public async Task InitAsync()
        {
            await _initSemaphore.WaitAsync();
            try
            {
                Hidpp20 ret;

                // Sync Ping
                int successCount = 0;
                int successThresh = 3;
                for (int i = 0; i < 10; i++)
                {
                    var ping = await _parent.Ping20(_deviceIdx, 100);
                    if (ping)
                    {
                        successCount++;
                    }
                    else
                    {
                        successCount = 0;
                    }

                    if (successCount >= successThresh) { break; }
                }

                if (successCount < successThresh)
                {
                    AppLog.Write($"HID: device {_deviceIdx:X2} does not answer pings - not initialised");
                    return;
                }

                // A device that is waking up or reconnecting can answer with garbage; read everything again then.
                for (int attempt = 1; ; attempt++)
                {
                    _featureMap.Clear();

                    // Find 0x0001 IFeatureSet
                    ret = await _parent.WriteRead20(_parent.DevShort, new byte[7] { 0x10, _deviceIdx, 0x00, 0x00 | SW_ID, 0x00, 0x01, 0x00 });
                    _featureMap[0x0001] = ret.GetParam(0);

                    // Get Feature Count
                    ret = await _parent.WriteRead20(_parent.DevShort, new byte[7] { 0x10, _deviceIdx, _featureMap[0x0001], 0x00 | SW_ID, 0x00, 0x00, 0x00 });
                    int featureCount = ret.GetParam(0);

                    // Enumerate Features
                    for (byte i = 0; i <= featureCount; i++)
                    {
                        ret = await _parent.WriteRead20(_parent.DevShort, new byte[7] { 0x10, _deviceIdx, _featureMap[0x0001], 0x10 | SW_ID, i, 0x00, 0x00 });
                        ushort featureId = (ushort)((ret.GetParam(0) << 8) + ret.GetParam(1));

                        _featureMap[featureId] = i;
                    }

                    if (await InitPopulateAsync(attempt >= MaxInitAttempts)) { break; }

                    if (attempt >= MaxInitAttempts)
                    {
                        AppLog.Write($"HID: device {_deviceIdx} gave no usable name or serial number after {MaxInitAttempts} attempts - ignored until it reconnects");
                        return;
                    }

                    await Task.Delay(InitRetryDelay);
                }
            }
            finally
            {
                _initSemaphore.Release();
            }
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0018:Inline variable declaration")]
        /// <returns>false if the device answered with an unusable name or serial number (read again).</returns>
        private async Task<bool> InitPopulateAsync(bool lastAttempt)
        {
            Hidpp20 ret;
            byte featureId;

            // Device name
            if (_featureMap.TryGetValue(0x0005, out featureId))
            {
                ret = await _parent.WriteRead20(_parent.DevShort, new byte[7] { 0x10, _deviceIdx, featureId, 0x00 | SW_ID, 0x00, 0x00, 0x00 });
                int nameLength = ret.GetParam(0);

                string name = "";

                while (name.Length < nameLength)
                {
                    ret = await _parent.WriteRead20(_parent.DevShort, new byte[7] { 0x10, _deviceIdx, featureId, 0x10 | SW_ID, (byte)name.Length, 0x00, 0x00 });
                    name += Encoding.UTF8.GetString(ret.GetParams());
                }

                DeviceName = name.TrimEnd('\0');

                if (!DeviceInfoCheck.IsValidName(DeviceName))
                {
                    return false;
                }

                foreach (var tag in GlobalSettings.settings.DisabledDevices)
                {
                    if (DeviceName.Contains(tag))
                    {
                        Log.WriteLine($"{DeviceName} is marked as disabled");
                        return true;
                    }
                };

                ret = await _parent.WriteRead20(_parent.DevShort, new byte[7] { 0x10, _deviceIdx, featureId, 0x20 | SW_ID, 0x00, 0x00, 0x00 });
                DeviceType = ret.GetParam(0);
            }
            else
            {
                // Device does not have a name/Hidpp error ignore it
                return true;
            }

            if (_featureMap.TryGetValue(0x0003, out featureId))
            {
                ret = await _parent.WriteRead20(_parent.DevShort, new byte[7] { 0x10, _deviceIdx, featureId, 0x00 | SW_ID, 0x00, 0x00, 0x00 });

                string unitId = BitConverter.ToString(ret.GetParams().ToArray(), 1, 4).Replace("-", string.Empty);
                string modelId = BitConverter.ToString(ret.GetParams().ToArray(), 7, 5).Replace("-", string.Empty);

                bool serialNumberSupported = (ret.GetParam(14) & 0x1) == 0x1;
                string? serialNumber = null;
                if (serialNumberSupported)
                {
                    ret = await _parent.WriteRead20(_parent.DevShort, new byte[7] { 0x10, _deviceIdx, featureId, 0x20 | SW_ID, 0x00, 0x00, 0x00 });
                    byte[] serialBytes = ret.GetParams().ToArray()[..11];
                    if (DeviceInfoCheck.IsValidSerial(serialBytes))
                    {
                        serialNumber = Convert.ToHexString(serialBytes);
                    }
                    else if (!lastAttempt)
                    {
                        return false;
                    }
                }

                Identifier = serialNumber ?? $"{unitId}-{modelId}";
                if (!DeviceInfoCheck.IsValidIdentifier(Identifier))
                {
                    return false;
                }
            }
            else
            {
                // Device does not have a serial identifier the device name as a hash identifier
                Identifier = DeviceInfoCheck.StableId(DeviceName);
            }

#if DEBUG
            Log.WriteLine("---");
            Log.WriteLine(DeviceName + " Ready");
            Log.WriteLine(Identifier);
            foreach ((ushort featureIdItr, string featureDesc) in new (ushort, string)[]
            {
                (0x1000, "Battery Unified Level"),
                (0x1001, "Battery Voltage"),
                (0x1004, "Unified Battery"),
            })
            {
                if (_featureMap.ContainsKey(featureIdItr))
                {
                    Log.WriteLine($"0x{featureIdItr:X} - {featureDesc} Found");
                }
            }
            Log.WriteLine("---");
#endif

            _getBatteryAsync = FeatureMap switch
            {
                { } when FeatureMap.ContainsKey(0x1000) => Battery1000.GetBatteryAsync,
                { } when FeatureMap.ContainsKey(0x1001) => Battery1001.GetBatteryAsync,
                { } when FeatureMap.ContainsKey(0x1004) => Battery1004.GetBatteryAsync,
                _ => null
            };

            AppLog.Write($"HID: {DeviceName} ({Identifier}) ready as device {_deviceIdx:X2}");

            HidppManagerContext.Instance.SignalDeviceEvent(
                IPCMessageType.INIT,
                new InitMessage(Identifier, DeviceName, _getBatteryAsync != null, (DeviceType)DeviceType)
            );

            await Task.Delay(1000);

            _ = Task.Run(async () =>
            {
                if (_getBatteryAsync == null) { return; }

                while (!_stopped)
                {
                    var now = DateTimeOffset.Now;
#if DEBUG
                    var expectedUpdateTime = lastUpdate.AddSeconds(1);
#else
                    var expectedUpdateTime = lastUpdate.AddSeconds(GlobalSettings.settings.PollPeriod);
#endif
                    if (now < expectedUpdateTime)
                    {
                        await Task.Delay((int)(expectedUpdateTime - now).TotalMilliseconds);
                    }

                    if (_stopped) { break; }
                    await UpdateBattery();
                    await Task.Delay(GlobalSettings.settings.RetryTime * 1000);
                }
            });

            return true;
        }

        public async Task UpdateBattery(bool forceIpcUpdate = false)
        {
            if (Parent.Disposed) { return; }
            if (_getBatteryAsync == null) { return; }

            var ret = await _getBatteryAsync.Invoke(this);

            if (ret == null)
            {
                _noAnswerSince ??= DateTimeOffset.Now;
                if (!_noAnswerLogged && DateTimeOffset.Now - _noAnswerSince > NoAnswerLogAfter)
                {
                    AppLog.Write($"HID: {DeviceName} ({Identifier}) has not answered battery queries since {_noAnswerSince:HH:mm:ss}");
                    _noAnswerLogged = true;
                }
                return;
            }
            if (_noAnswerLogged)
            {
                AppLog.Write($"HID: {DeviceName} ({Identifier}) answers battery queries again");
            }
            _noAnswerSince = null;
            _noAnswerLogged = false;

            var batStatus = ret.Value;
            if (!DeviceInfoCheck.IsValidBatteryPercent(batStatus.batteryPercentage))
            {
                // Misread answer; keep the last value
                return;
            }
            lastUpdate = DateTimeOffset.Now;

            // Don't report if no change - unless an update is forced (was inverted before: a forced
            // update was never reported)
            if (!forceIpcUpdate && (batStatus == lastBatteryReturn))
            {
                return;
            }

            lastBatteryReturn = batStatus;
            HidppManagerContext.Instance.SignalDeviceEvent(
                IPCMessageType.UPDATE,
                new UpdateMessage(Identifier, batStatus.batteryPercentage, batStatus.status, batStatus.batteryMVolt, lastUpdate)
            );
        }
    }
}
