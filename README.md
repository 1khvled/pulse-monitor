# Pulse

**A clean hardware monitor for Windows 11.** Live CPU, GPU, memory, temperature, storage and network — in one calm card, or as a chip in the top bar.

<p align="center">
  <img src="docs/screenshot.png" width="340" alt="Pulse dashboard">
</p>

---

## Why

Windows has Task Manager, and it looks like a spreadsheet. Pulse shows the same numbers with the clarity of a phone's status screen: big values, colour that means something, and no windows you have to dig through.

It is a single 44 KB executable. No installer framework, no Electron, no runtime to install, no telemetry, no account.

## Features

| | |
|---|---|
| **Processor** | per-core load, current clock, model name |
| **Graphics** | utilisation, temperature, VRAM (NVIDIA via NVML) |
| **Memory** | used / total, live |
| **Temperature** | CPU package and per-core (via Core Temp) |
| **Storage** | C: usage and free space |
| **Network** | download / upload throughput |
| **Graph** | 90 seconds of CPU and GPU history |
| **Processes** | live top 6 by CPU and memory |
| **Two modes** | full panel, or a slim chip in the top bar |
| **Themes** | dark and light |
| **Launcher** | pin your own .exe files and open them from the card |

### Colour that means something

Blue / purple / green while things are fine, **amber above 75 %**, **red above 90 %**. Temperature reads *Cool / Normal / Warm / Hot* instead of a bare number.

## Install

Requires Windows 10/11 and .NET Framework 4.8 (installed on every Windows 11 by default). No admin rights.

```powershell
git clone https://github.com/1khvled/pulse-monitor
cd pulse-monitor
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

The script compiles `src/Pulse.cs` with the C# compiler that ships inside Windows, copies the result to `%LOCALAPPDATA%\Programs\Pulse`, and adds it to your startup.

Prefer to compile it yourself?

```powershell
.\build.ps1
.\Pulse.exe
```

### Uninstall

```powershell
.\uninstall.ps1          # keeps your settings
.\uninstall.ps1 --all    # removes them too
```

## Using it

- **Click the chip** in the top bar to open the panel
- **−** collapses it back to the chip
- **►** opens your pinned apps
- **⚙** opens settings: which cards to show, theme, start with Windows
- **Drag** the card anywhere; drag the bottom-right corner to resize
- **Right-click** anywhere for a quick menu

## Where the numbers come from

| Metric | Source |
|---|---|
| CPU load | `NtQuerySystemInformation` (per core) |
| Clock speed | `CallNtPowerInformation` |
| Memory | `GlobalMemoryStatusEx` |
| GPU | NVML (`nvml.dll`, ships with the NVIDIA driver) |
| CPU temperature | Core Temp shared memory — **start Core Temp for this card to work** |
| Storage | `GetDiskFreeSpaceEx` |
| Network | per-interface byte counters |

CPU temperature needs [Core Temp](https://www.alcpu.com/CoreTemp/) running with *Enable global shared memory* ticked. Everything else works out of the box.

## Settings file

`%APPDATA%\Pulse\cfg.txt` — plain text, rewritten when you change something:

```
mode=panel
metrics=15
light=0
tab=0
```

## Built with

C# on WinForms, drawn entirely with GDI+ — no web view, no UI framework. About 1 600 lines in one file: `src/Pulse.cs`.

[Inter](https://rsms.me/inter/) by Rasmus Andersson, bundled under the SIL Open Font License. Core Temp shared-memory layout per ALCPU's published SDK. NVML via the NVIDIA driver.

Not affiliated with Apple, Microsoft or the WacOS project.

## License

MIT — see [LICENSE](LICENSE).
