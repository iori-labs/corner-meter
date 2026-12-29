# CornerMeter

[简体中文](README.zh-CN.md) · Windows 11 x64 · [MIT](LICENSE)

A tiny resource meter that sits in the corner of the desktop, or on the taskbar. One small executable, no installer, no administrator rights, no background service.

![CornerMeter on the desktop, showing the load of 12 logical processors](docs/screenshot.png)

![The two-line taskbar layout](docs/taskbar.png)

It shows:

- average CPU load, and one bar per logical processor
- how many logical processors are fully loaded (or at 95% and above)
- CPU temperature, when the hardware exposes it
- memory use, and download and upload speed

By default the window is click-through, hides itself while a full-screen app is running, and stops sampling while hidden.

The interface is in Chinese for now. The menu items are translated below.

## Get it

Download `CornerMeter.exe` from the [Releases](../../releases) page, put it in a folder you plan to keep, and run it. It needs .NET Framework 4.x, which Windows 11 already includes.

The program is not code-signed, so Windows SmartScreen may warn you the first time. You can also build it yourself; see below.

## Use it

Click the blue bar-chart icon in the system tray to hide or show the meter. Right-click it for the menu:

| Menu item | What it does |
| --- | --- |
| 锁定位置 | Lock position. Clear it to drag the meter; select it again to make the meter click-through. |
| 恢复右下角位置 | Move back to the bottom-right corner |
| 深色背景 | Dark background |
| 按 ≥95% 统计高负载 | Count processors at 95% and above instead of only 100% |
| 每 2 秒刷新 | Refresh every 2 seconds instead of every second |
| 全屏时自动隐藏 | Hide while a full-screen app is running |
| 重新检测 CPU 温度 | Look for a CPU temperature sensor again |
| 登录时启动 | Start at sign-in |
| 退出 CornerMeter | Quit |

To dock the meter on the taskbar, unlock it and drop it on an empty part of the primary monitor's horizontal taskbar. Drag it back to the desktop to get the bars back.

"Start at sign-in" stores the current path of the program, so turn it off before you move or delete the file.

## How the numbers are measured

- **CPU** is busy time, not frequency-adjusted utilization, so it can differ from Task Manager. Bars turn orange at 95% and red at 100%.
- **Temperature** comes from the AMD display driver (ADL, CPU channel 32) when it is available. Otherwise CornerMeter reads the CPU sensors of a LibreHardwareMonitor that is already running. If neither works it shows a dash. It never installs or loads a driver of its own.
- **Network** is the total of connected physical Ethernet and Wi-Fi adapters, including traffic inside your local network.

## Privacy

CornerMeter keeps no history and makes no network connections. It writes only its display settings, to `%LOCALAPPDATA%\CornerMeter\display.ini`, and one `Run` registry value if you turn on "start at sign-in".

## Build

Run `build.cmd` on 64-bit Windows. It uses the C# compiler that comes with .NET Framework, so there is nothing to install. The result is `CornerMeter.exe` in the same folder.

| File | Contents |
| --- | --- |
| `Corner.cs` | Window, tray menu, sign-in start and settings |
| `Meters.cs` | CPU, memory, network and temperature sampling |
| `Panel.cs` | Drawing of the panel and the tray icon |

## License

[MIT](LICENSE)
