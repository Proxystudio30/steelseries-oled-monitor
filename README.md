# OledMonitor

Hardware monitoring on the OLED screen of a SteelSeries keyboard, and now-playing
info on a GameDAC — without SteelSeries GG fighting you for the screen.

A small Windows tray application. It reads CPU, GPU, fan and power sensors with
[LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor),
renders a 1-bit bitmap, and pushes it to the device through the local SteelSeries
GameSense API.

> Code comments and the configuration file are in French. The code itself is
> plain C# and the README is here in English — open an issue if you want the rest
> translated.

| | |
|---|---|
| ![Temperatures](docs/apercu-temperatures.png) | ![Fans](docs/apercu-ventilateurs.png) |
| ![Load](docs/apercu-charges.png) | ![Now playing](docs/apercu-musique.png) |

*Actual output, reconstructed from the bytes sent to the device.*

## What it does

- **Keyboard screen (128×40)** — rotates between three pages: CPU/GPU temperatures
  in large digits, fan speeds, and load + power draw.
- **GameDAC screen (128×52)** — the current track, with the separator line doubling
  as a progress bar.
- **OLED protection** — the screen goes black when the machine is idle, and the
  whole drawing shifts by a few pixels on a 25-position cycle so no pixel stays lit
  in the same place.
- **Hot-reloaded settings** — edit `config.json`, save, and it applies without a
  restart.

## Two things worth knowing

These cost me some time, so they are written down here.

**The GameSense port is not stable.** SteelSeries Engine picks a new port every
time it starts and publishes it in
`%ProgramData%\SteelSeries\SteelSeries Engine 3\coreProps.json`. Never hardcode it.
This app re-reads the file and re-registers itself whenever a send fails, so it
survives a restart of GG.

**The GameDAC screen is also its settings menu.** Writing to it continuously makes
the device's own menu unreachable — the dial appears dead. The rule this app
follows: *only write when there is something new to show, then stay quiet*. A new
track triggers one scrolling pass, then a frozen frame, then silence. A slow
refresh every few seconds advances the progress bar and takes the screen back if
you left it on the menu. When playback stops, the event binding is removed
entirely — and note that **stopping sends is not enough**: as long as the binding
exists, SteelSeries keeps your last frame on screen.

The same applies to any generic `screened` handler: it targets *every* connected
screen at once. That is why SteelSeries' own NowPlaying integration shows up on
the keyboard as well as the DAC. This app binds `screened-128x40` and
`screened-128x52` separately, so each screen gets only what belongs to it.

## Requirements

- Windows 10/11
- [.NET 9 SDK](https://dotnet.microsoft.com/download) to build
- SteelSeries GG installed and running
- A SteelSeries device with a screen. Tested on an **Apex Pro** (128×40) and an
  **Arctis Pro + GameDAC** (128×52). The SDK also documents 128×36 (Rival 700/710)
  and 128×48 (Arctis Pro Wireless), which should work by changing the resolution
  passed to the handler.
- **Administrator rights** for CPU temperatures and motherboard fan speeds. Without
  them the GPU still reports fine, but the CPU reads 0 °C.

## Build and install

```powershell
dotnet publish -c Release -o publish
```

Then, from an elevated PowerShell, register it to start at logon with the rights it
needs:

```powershell
.\installer-tache.ps1
```

This creates a scheduled task that runs at logon with highest privileges, so you
get no UAC prompt in daily use. To remove it:

```powershell
Unregister-ScheduledTask -TaskName OledMonitor -Confirm:$false
```

You can also just run `publish\OledMonitor.exe` directly — it works, but without
elevation the CPU and fan readings stay empty.

`OledMonitor.exe --apercu` renders every page to PNG in an `apercu` folder, scaled
4×, without touching any device. Useful when changing the layout.

## Configuration

`config.json` is created next to the executable on first run and re-read whenever it
changes. Sensor names come from `capteurs.txt`, written at every start, which lists
everything LibreHardwareMonitor can see on your machine.

| Setting | Default | What it does |
|---|---|---|
| `IntervalleMs` | 1000 | Sensor polling and keyboard refresh period |
| `RotationPageSecondes` | 6 | Seconds per page, `0` to disable rotation |
| `Pages` | all three | `Temperatures`, `Ventilateurs`, `Charges`, in display order |
| `EteindreAuRepos` | true | Blank the keyboard screen when idle |
| `SeuilCpuC` / `SeuilGpuC` | 80 / 55 | Temperature above which the machine counts as busy |
| `SeuilChargePct` | 35 | Same, for CPU or GPU load |
| `DelaiExtinctionSecondes` | 30 | Idle delay before blanking |
| `DecalagePixels` | true | Anti burn-in pixel shift |
| `PeriodeDecalageSecondes` | 90 | Seconds between shifts |
| `AmplitudeDecalage` | 2 | Shift range in pixels, also the margin reserved for it |
| `MusiqueSurGameDac` | true | Now-playing on the GameDAC |
| `IntervalleMusiqueMs` | 100 | Redraw period during a scrolling pass |
| `VitesseDefilementPxParSeconde` | 26 | Scroll speed, `0` for a single static frame per track |
| `DefilementContinu` | false | Scroll forever — **keeps the DAC menu unreachable** |
| `DureeDefilementMaxSecondes` | 60 | Safety cap on one scrolling pass |
| `RetourMusiqueSecondes` | 5 | Slow refresh: advances the progress bar, takes the screen back |
| `CapteurTempCpu` | `Core (Tctl/Tdie)` | CPU temperature sensor name |
| `Ventilateurs` | `System Fan #1..3` | Sensor name → short label shown on screen |

The fan defaults match a Nuvoton NCT6687D (MSI B650). On another board, open
`capteurs.txt` and use the names you find there.

## Thresholds and AMD X3D chips

`SeuilCpuC` defaults to 80 °C on purpose. A Ryzen X3D spikes 15 °C in a second on a
single click, so a lower threshold would wake the screen constantly. If your CPU
idles cooler, lower it.

## License

MIT — see [LICENSE](LICENSE).

LibreHardwareMonitorLib is MPL-2.0 and is consumed as an unmodified NuGet package.
