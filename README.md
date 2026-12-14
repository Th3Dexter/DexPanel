# DexPanel

**Version 0.1** · Windows 10/11 (x64) · IOS/Android · [Download](../../releases/latest) ·
[What's new](CHANGELOG.md)

> **Made with AI.** DexPanel was written almost entirely by an AI model (Claude, by Anthropic),
> directed, tested and used daily by its author on his own PC and Phone. The code has automated
> tests and was tried on real hardware, but it has not had an independent human code review.
> It installs a Windows service that runs as LocalSystem, so read
> [docs/SECURITY.md](docs/SECURITY.md) and decide for yourself. Bug reports are welcome.

A private PC hardware monitor that turns an old Phone into a dedicated secondary display.
A lightweight Windows service reads the sensors and streams them over your local Wi-Fi to a
dashboard that it serves itself, over HTTPS. No cloud, no accounts, no data leaves your network
(the only outside traffic is a once-a-second ping for the latency reading, see `pingTarget`).

<p align="center"><img src="Media/01-overview.png" alt="DexPanel Overview page on a phone" width="820"></p>

```
agent/       Windows agent: C# / .NET 11 / ASP.NET Core / LibreHardwareMonitor
dashboard/   Phone dashboard: React / TypeScript / Vite / Tailwind / Recharts (PWA)
schema/      Wire protocol (telemetry.v1.md)
scripts/     install / uninstall / build / package / firewall / smoke test
installer/   .exe installer (Inno Setup), wraps scripts/install.ps1
docs/        INSTALL · IOS-CERTIFICATE · IOS-DISPLAY-SETTINGS · CONFIG · SECURITY
```

## Quick start

1. Download **`DexPanel-Setup-<version>-win-x64.exe`** from [Releases](../../releases/latest) and
   run it (.NET is included). Windows may warn that the app is unrecognised (it isn't code-signed):
   **More info → Run anyway**. Your home network must be set to **Private** in Windows.
   Optional, for CPU temperatures: `winget install --id namazso.PawnIO -e`.
2. Or without the installer: unzip `DexPanel-<version>-win-x64.zip` and, in an **elevated**
   PowerShell in that folder, run
   ```powershell
   Set-ExecutionPolicy -Scope Process Bypass -Force
   Get-ChildItem -Recurse | Unblock-File
   .\scripts\install.ps1
   ```
   (Building from source instead: [docs/INSTALL.md](docs/INSTALL.md).)
3. On the Phone, open the printed **setup link** and trust the certificate
   ([docs/IOS-CERTIFICATE.md](docs/IOS-CERTIFICATE.md)).
4. Open the **pairing link**, then Share → Add to Home Screen.
5. Set the Phone up as a display ([docs/IOS-DISPLAY-SETTINGS.md](docs/IOS-DISPLAY-SETTINGS.md)):
   rotation unlocked, Auto-Lock *Never*, low brightness.

The links are also in the **DexPanel** app on the PC (Start menu), on its Panel page.

## What it shows

Landscape, eight pages plus your own. Swipe either way, endlessly:

1. **Overview**: tiles: **Health** (0–100, see below); **CPU** and **GPU** with the
   temperature, Stable / Rising / Cooling, model, clock or hot spot, power, the chip's own limit,
   load, a temperature graph and the peak / average; **Cooling** (CPU fan RPM; the agent finds the CPU fan by itself, as the fan whose speed follows
   the CPU temperature, so it appears after the CPU has warmed up under load once; remembered in
   `%ProgramData%\DexPanel\cpu-fan.txt`, delete that file to let it learn again); **Memory**. Fixed; make your own pages for other tiles.

   *Health* is about heat: how many degrees the CPU and the GPU have left before their own
   maximum temperature (e.g. 89 °C for a Ryzen 7 7800X3D, 90 °C for an RTX 4070; the GPU hot spot
   counts too where the maker publishes a limit). The chip with less room decides: 25 °C or more
   of room = 100, at the limit = 30, linear in between. Memory above 90 % takes off 1.5 points per
   percent. 85+ Excellent, 70+ Good, 50+ Warm (amber), below Hot (red). Load alone doesn't lower it.
2. **Performance**: per-core load bars; CPU average/peak clock, GPU core/memory clock, GPU hot
   spot; load history (CPU, GPU, RAM) and temperature history (CPU, GPU) — last 5 minutes by
   default, kept on the phone only. CPU is always white, GPU blue, RAM grey.

   <img src="Media/02-performance.png" alt="Performance page" width="720">

3. **Media**: now playing from the Windows media session (Spotify preferred; also browsers and
   players) with cover art, a draggable timeline, previous / play-pause / next, shuffle and repeat;
   on the right the output volume and every app with sound, each with a slider, tap-to-mute and a
   small 20 × 8 dot meter of how loud it plays right now. Needs **DexPanel Companion** (installed
   with the agent as the **DexPanel** app; starts at sign-in) because the service can't see your session's audio.

   <img src="Media/03-media.png" alt="Media page" width="720">

4. **Deck**: your own Stream Deck, up to 10 buttons (2 rows of 5) defined on the PC: open apps,
   links or folders, key combinations, media keys, screen switching and a microphone mute that
   shows its state. See [docs/DECK.md](docs/DECK.md).

   <img src="Media/04-deck.png" alt="Deck page" width="720">

5. **Calendar**: the month and the selected day's events (from Google Calendar, Outlook.com or
   iCloud: add the calendar's iCal link in the DexPanel app → Calendar), and the PC's Windows
   notifications (Discord, YouTube, Twitch, Kick and other sites in the browser, …), newest on top;
   ✕ dismisses one, **Clear all** all of them (Windows is asked to remove them too, which it may
   refuse for other apps; then they leave only the phone).

   <img src="Media/05-calendar.png" alt="Calendar page" width="720">

6. **Devices**: Bluetooth devices paired with the PC (headphones, mice, keyboards, controllers…),
   connected or not, with battery and signal where the device reports them (AirPods and Beats
   too: read from their Bluetooth broadcast, in 10 % steps). Devices on a USB
   receiver (2.4 GHz dongle) are not visible to Windows and don't appear.

   <img src="Media/06-devices.png" alt="Devices page" width="720">

7. **System**: the 15 busiest processes, sortable by CPU or memory (same-named processes
   combined); tap one to end it (your own apps only — never Windows or DexPanel; can be turned
   off in the DexPanel app). Download/upload with a 60-second graph and totals; **ping** to the
   internet (1.1.1.1 by default), **jitter**, **packet loss** and the router's ping, so you can tell
   a Wi-Fi problem from an internet one; every drive's free space, usage, read/write speed and active time.

   <img src="Media/07-system.png" alt="System page" width="720">

8. **PC**: the setup score and checks from the DexPanel app's Overview (memory channels and
   speed, drives, PCIe slot, drivers, power supply…), the parts in the PC, and **game tests**: start
   testing and the first 20 minutes of each game you play are measured (average and 1 % low FPS
   against your monitor, loads, temperatures, what limits it), then kept. Your own pages can show
   **PC setup** and **Game test** tiles.

   <img src="Media/08-pc.png" alt="PC page" width="720">

On every page, an app that stops responding on the PC pops up a red bar with **End** and
dismiss; it is also pinned on top of the System list.

Values glide to new readings instead of jumping. A value that can't be read is never invented:
it shows why it is missing (*Needs admin*, *Needs PawnIO*, *Not reported*).

Tap the status dot for connection details and **Settings**:
- OLED protection: dim after 1 min (down to fully black), pixel shift, reduced motion, keep screen on.
- **Your own pages**: Settings → Pages → *Add page*, name it, move it anywhere in the swipe
  order (all pages can be reordered), delete it. On the page, **hold** to edit: an invisible grid
  of 4 × 2 slots; tiles are 1×1, 1×2, 2×1 or 2×2 slots; drag to move, ⤢ size, ✕ remove, + adds
  Health, CPU, GPU, Cooling, Memory, Session peaks, Network & ping, Disks, Now playing, PC setup
  or Game test.
  The built-in pages stay as they are.

  <table><tr>
  <td><img src="Media/09-custom-page.png" alt="Your own page" width="400"></td>
  <td><img src="Media/10-custom-page-editing.png" alt="Editing your own page" width="400"></td>
  </tr></table>

- Fits any screen: designed on an iPhone 12, scaled up on bigger phones, tablets and monitors
  (tiles and graphs fill the extra height) and slightly down on small phones; Settings → Size nudges it.
- Animated background: **Background 1** (flowing contour lines, the default) or **Background 2**
  (soft light in the accent colour from the screen edges), or off. It can follow the PC: livelier
  under load, warmer near the temperature limits, pulsing with music; it rests while the screen is dimmed.
- Accent colour: six presets (sky, indigo, purple, mint, green, white) or any colour from the
  colour picker (spectrum, grid or RGB sliders); refresh rate, history length, which pages are shown and
  which one the app opens on.

## Sensor access

CPU temperature, clocks and power on Ryzen need the **PawnIO** driver
(`winget install --id namazso.PawnIO -e`) and administrator rights. The service runs as
LocalSystem, so it has those rights. GPU (NVIDIA driver), RAM, disks, network and processes work
without them. Run `DexPanel.Agent --dump-sensors` to see every raw sensor and how it's mapped.

## Footprint (measured)

Agent with one phone connected: about **0.5–1 % of one CPU core**, memory steady at about
**105 MB** over a 3-minute run (no growth). About **2 KB/s** of telemetry. With no phone
connected: **~0.1 %** (sensors are not polled). Dashboard: 86 KB gzipped at start; the chart
library loads when you first open Performance.

## Tests

```powershell
cd agent;     dotnet test --solution DexPanel.slnx     # 267 tests
cd dashboard; npm test                                 # 119 tests
node scripts\smoke-test.mjs …                         # 17 end-to-end checks, see docs/INSTALL.md
```

## Releasing

Update the version in `agent/Directory.Build.props` and `dashboard/package.json`, add a section
to [CHANGELOG.md](CHANGELOG.md), then push a tag (`git tag v0.1.0 && git push --tags`). The
**Release** workflow builds the x64 and ARM64 installers and zips and publishes them with the changelog
section as release notes. Locally, `.\scripts\package.ps1` builds the same into `dist\` (the
installer needs Inno Setup 6: `winget install JRSoftware.InnoSetup`).

## Video

<p align="center">
  <a href="Media/promo.mp4"><img src="Media/promo-poster.jpg" alt="DexPanel video (1:19)" width="720"></a>
  <br><sub>DexPanel in 79 seconds: click to watch</sub>
</p>

## License

[MIT](LICENSE). DexPanel uses open-source components listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md); LibreHardwareMonitor (MPL-2.0) reads the sensors.
