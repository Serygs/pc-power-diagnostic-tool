# PC Monitor

A lightweight hardware monitoring overlay for Windows. It shows load, temperatures, clocks, power, memory and fan speed for your components, and records sharp deviations such as overheating or thermal throttling.

The overlay can live on the desktop as a regular window, or inside Xbox Game Bar to stay visible over games.

> The user interface is currently in Ukrainian.

## Features

- CPU, GPU, RAM, drives and motherboard readings, refreshed every second.
- Three views: **compact** (one short line), **everything**, and **custom** (a checkbox for every metric of every component). Any view can be laid out in a single line.
- Always-on-top window that sizes itself to its content, with optional click-through.
- Xbox Game Bar widget that follows the same view settings.
- Event log with the minute of readings that preceded each event.

## Requirements

- Windows 10 version 2004 or later, x64.
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build from source.
- [PawnIO](https://pawnio.eu) driver and administrator rights for CPU temperature, clock and power, drives and motherboard sensors.
- For the Game Bar widget only: Visual Studio 2022 or Build Tools with the **Universal Windows Platform** workload, and Windows Developer Mode.

## Getting started

```powershell
git clone https://github.com/Serygs/pc-power-diagnostic-tool.git
cd pc-power-diagnostic-tool

dotnet publish src/PcMonitor.App -c Release -r win-x64 --self-contained `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish

winget install namazso.PawnIO   # once, for the full set of sensors
.\publish\PcMonitor.exe
```

To get all sensors, right-click the tray icon and choose **«Перезапустити від адміністратора»** (Restart as administrator).

## Usage

| Action | How |
|---|---|
| Show or hide the overlay | `Ctrl+Alt+O`, or double-click the tray icon |
| Toggle click-through | `Ctrl+Alt+L`, or the lock button |
| Move | Drag the overlay |
| Choose the view | Gear button, or **«Вигляд…»** in the tray menu |
| Open the event log | Double-click the overlay |

The buttons at the top of the overlay are: collapse or expand, view settings, click-through, hide to tray, exit. They stay clickable while click-through is on.

The desktop window is visible over games in windowed or borderless mode only. Use the Game Bar widget for full screen.

## Xbox Game Bar widget

1. Build and install it:
   ```powershell
   powershell -ExecutionPolicy Bypass -File widget\build.ps1
   ```
2. Start PC Monitor, press `Win+G`, pick **PC Monitor** in the widget menu and pin it.

The widget receives data from the desktop app, so the app must be running (its overlay may be hidden). It is registered from the repository folder: rebuild it after moving the folder. Some older games running in exclusive full screen may not show Game Bar at all.

## Event log

| Event | Trigger |
|---|---|
| Overheat | Temperature above the limit for 3 samples in a row; escalation to critical and recovery are logged too |
| Temperature spike | CPU or GPU rises by 20 °C within 10 s to 75 °C or more |
| Throttling | Hot and loaded, with the clock more than 15% below its 5-minute peak |
| Unexpected shutdown | The previous session did not exit cleanly: power loss, BSOD, hang or a forced kill |

## Configuration

Files are stored in `%LOCALAPPDATA%\PcMonitor`:

| File | Content |
|---|---|
| `settings.json` | Temperature limits, polling interval, opacity, view. Restart the app after editing |
| `events.jsonl` | Event log, one JSON document per line |
| `errors.log`, `widget.log` | Diagnostics |

Default limits (warning / critical, °C): CPU 85 / 92, GPU 85 / 95, GPU hot spot 95 / 105, NVMe 70 / 80, HDD 50 / 58.

## Project structure

```
src/PcMonitor.Core     detection rules, event storage, view model (no UI)
src/PcMonitor.App      WPF overlay, tray icon, sensor reading
widget/                Xbox Game Bar widget (UWP) and its build script
tests/PcMonitor.Tests  unit tests for the core
```

Run the tests with `dotnet test`. List every sensor the app can see with `PcMonitor.exe --dump sensors.txt`.

## Known limitations

- NVMe temperature may be unavailable when the drive uses a vendor driver (for example Phison) instead of the Microsoft one.
- Motherboard temperature is hidden when the board exposes only unlabelled sensors.

## License

[MIT](LICENSE). Third-party components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
