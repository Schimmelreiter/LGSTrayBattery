Fork of [andyvorld/LGSTrayBattery](https://github.com/andyvorld/LGSTrayBattery) - thanks to andyvorld for the original program.

**3.0.9**
- Devices without a receiver (Bluetooth, cable) are found again: asked as device FF first (3.0.8 showed "Not Initialised")
- A reconnect no longer adds another battery loop for the same device
- `lgstray.log` names each device when it is ready, and devices that do not answer pings

**3.0.8**
- HID++ answers must match device, feature and function of the request - fixes garbage names, serial numbers and battery levels (e.g. 126 %) with several devices or late answers
- Battery levels outside 0-100 % are ignored
- Stable ID for devices without a serial number (was different on every program start)

**3.0.7**
- Devices answering with a garbage name or serial number (while waking up or reconnecting) are read again instead of being reported - no more devices with control-character names or `00000000-0000000000` IDs in Home Assistant
- MQTT never announces a device with such a name or an all-zero ID

**3.0.6**
- Settings and logs moved to `%LOCALAPPDATA%\LGSTray` (existing `appsettings.toml` from the program folder is copied once); tray selection stored in `HKCU\Software\LGSTray` - no longer lost after updates
- First device with a battery is selected automatically if nothing is selected
- MQTT: this PC as a device - last boot, CPU load, notebook battery/charging/plug/remaining time
- MQTT: optional buttons for shutdown, restart, cancel, hibernate, sleep, lock (`commands = true`)

**3.0.5**
- MQTT: entity names from Home Assistant's device classes (translated, e.g. "Akku", "Wird geladen") instead of the device name; battery level without decimals
- MQTT: charging icon on the battery entity while charging - no template needed in cards (`state_color: true` gives the colour)
- Native HID: forced battery update was never reported (inverted condition) - fixed
- `lgstray.log`: HID helper crashes/restarts/giving up, devices not answering battery queries for more than 30 min

**3.0.4**
- MQTT publisher with Home Assistant discovery (`[MQTT]` in `appsettings.toml`, disabled by default)
- Startup crash (`NullReferenceException` in `HttpServer.Dispose`) fixed; the real startup error is now logged and shown
- Failing HTTP server no longer stops the program; errors go to `lgstray.log`
- Second instance shows a message instead of crashing

**Updating:** from 3.0.6 on, settings live in `%LOCALAPPDATA%\LGSTray` - just extract the zip over the program folder. (From 3.0.5 or older: your `appsettings.toml` in the program folder is copied there on the first start; the zip only contains `appsettings.default.toml` and does not overwrite it.)

`-standalone` includes .NET 8; the other zip needs the .NET 8 Desktop Runtime.
