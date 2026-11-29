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
- **GameDAC screen (128×52)** — the current track, in one of seven layouts. The
  default, `Spectre`, is a **real-time spectrum analyser**: the whole width shows
  the sound of the moment, bass on the left, treble on the right, spread by
  octaves rather than by hertz — the ear hears octaves, and a linear split would
  give three quarters of the screen to inaudible highs. Nothing is remembered;
  every frame is recomputed from a fresh FFT. Playback position keeps a single
  pixel row at the very bottom.

  The alternative, `Onde`, draws a histogram of the track that **reveals itself as
  the song plays**:
  a track's waveform cannot be known ahead of time, so the app records the output
  level into buckets mapped to the playback position. The boundary between drawn
  and empty bars is the progress indicator.

  The scale adapts at **both ends**. Tracking only the loudest level is not
  enough: the gap between a verse and a chorus is small in absolute terms, so
  every bar ends up crammed at the top. Following the quietest level as well
  spreads the range the track actually uses over the full height. Each bucket
  also stores the *average* level rather than the peak — over several seconds of
  music the peak is almost always near the track maximum, which would flatten
  everything.

![Layouts](docs/styles-musique.png)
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

**Giving the screen back is a manual affair, and here is why.** A real-time
display writes constantly, so it never releases the device on its own. Two
automatic signals were tried and both failed:

- *Reading the dial over HID.* The GameDAC exposes exactly one HID interface
  (usage `0x000C0001`, 62-byte reports) and Windows lets you open it, but a
  passive read receives nothing when the dial turns. Raw Input
  (`WM_INPUT` + `RIDEV_INPUTSINK`, usage pages `0x0C` and `0x01/0x80`) captures
  an Apex Pro's volume keys perfectly — reports `01 EA 00 00 00` — and still
  nothing from the DAC. The dial does not push events to the host; GG polls it.
- *Watching the Windows volume.* It fires, but for the wrong device: a
  keyboard's volume roller changes the same value, so adjusting volume on the
  keyboard blanked the DAC.

So the tray menu's manual *release* entry is the only mechanism left.

**`remove_game_event` is not surgical.** Removing one screen binding makes GG
re-evaluate the active integration and reset the devices — on an Apex Pro the
backlight goes out and comes back. Expect a visible blink on every release, and
do not call it on a hair trigger.

**Two timeouts, not one.** `game_event` only forwards a frame and answers in
milliseconds, but `game_metadata` and `bind_game_event` make SteelSeries write to
its database and can take several seconds right after logon. A single short
timeout makes registration fail silently at startup while everything looks fine
afterwards. This app uses 2 s for frames and 10 s for registration.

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
| `StyleMusique` | `Spectre` | Layout: `Spectre`, `Onde`, `Titre`, `Centre`, `Compteur`, `Laterale`, `Geant` |
| `IntervalleMusiqueMs` | 100 | Redraw period: the spectrum frame rate, and the title scroll |
| `VitesseDefilementPxParSeconde` | 26 | Scroll speed, `0` for a single static frame per track |
| `DefilementContinu` | false | Scroll forever — **keeps the DAC menu unreachable** |
| `DureeDefilementMaxSecondes` | 60 | Safety cap on one scrolling pass |
| `RetourMusiqueSecondes` | 1 | Refresh period: animates the histogram, takes the screen back. Raise to 5 for a usable DAC menu |
| `LiberationManuelleSecondes` | 30 | Duration of the tray menu's manual release |
| `CapteurTempCpu` | `Core (Tctl/Tdie)` | CPU temperature sensor name |
| `Ventilateurs` | `System Fan #1..3` | Sensor name → short label shown on screen |

The fan defaults match a Nuvoton NCT6687D (MSI B650). On another board, open
`capteurs.txt` and use the names you find there.

## Thresholds and AMD X3D chips

`SeuilCpuC` defaults to 80 °C on purpose. A Ryzen X3D spikes 15 °C in a second on a
single click, so a lower threshold would wake the screen constantly. If your CPU
idles cooler, lower it.

## What it reads from your machine

Hardware sensors, and the title and artist Windows already exposes to any media
client.

For the audio display it also reads the sound itself, and the two layouts differ
on how:

- `Spectre` opens a **WASAPI loopback capture** on the default output device —
  the system mix, no microphone. Samples land in a 1024-value ring buffer
  (~21 ms), are turned into a spectrum, and are overwritten by the next ones.
  Nothing is stored, written to disk or transmitted.
- `Onde` only reads the **peak meter** Windows maintains anyway: one number
  between 0 and 1, no samples at all.

Nothing leaves the machine either way: every request goes to `127.0.0.1`.
`config.json`, `capteurs.txt` and `journal.txt` stay local and are git-ignored.

## License

MIT — see [LICENSE](LICENSE).

Dependencies, both consumed as unmodified NuGet packages:
[LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)
(MPL-2.0) and [NAudio.Wasapi](https://github.com/naudio/NAudio) (MIT).
