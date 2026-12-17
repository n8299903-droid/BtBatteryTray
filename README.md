# BtBatteryTray

Windows tray app that lists Bluetooth and USB/HID devices and lets you store a manual battery percentage for each device.

## Build
GitHub Actions runs on every push to `main`. Download the `BtBatteryTray-Windows-x64` artifact from the Actions run.

## Important limitation
Windows does not expose a battery percentage for every Bluetooth peripheral or 2.4 GHz USB receiver. This starter version enumerates matching Plug-and-Play devices and supports manual percentages. It does not claim to read battery levels from devices that do not expose them through a supported Windows interface.

Manual values are stored in `%LocalAppData%\BtBatteryTray\battery_overrides.json`.
