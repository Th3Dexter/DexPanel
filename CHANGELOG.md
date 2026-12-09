# Changelog

## 0.1.0 — first public release

**Phone dashboard** (landscape, swipe between pages)
- **Overview**: Health (temperature headroom of CPU and GPU), CPU and GPU with temperature
  trend, load and history, cooling (CPU fan found automatically), memory.
- **Performance**: per-core load, clocks, load and temperature history.
- **Media**: now playing with controls, output and per-app volume with live level meters.
- **Deck**: up to 10 Stream Deck–style buttons defined on the PC.
- **Calendar**: month view with events from iCal links; Windows notifications (dismiss, clear all).
- **Devices**: Bluetooth devices with battery and signal.
- **System**: busiest processes (end a task), network with ping, jitter and loss, drives.
- **PC**: setup score and checks, the PC's parts, and game tests.
- **Your own pages**: a 4 × 2 grid of tiles in four sizes, editable on the phone.
- Alerts for apps that stop responding.
- Animated background (contour lines or glow) that can follow load, temperatures and music.
- Accent colour: six presets or any colour; fits phones, tablets and monitors.
- OLED protection: dimming, pixel shift, keep screen on.

**DexPanel app on the PC**
- Pairing and setup links, phone controls, Stream Deck and calendar setup.
- **Overview**: the PC's parts and a setup score with explained checks (memory channels and
  XMP/EXPO, drives, PCIe slot, drivers, BIOS, power plan, power supply headroom).
- **Game tests** (off until started): the first 20 minutes of each game played full screen —
  average and 1 % low FPS against the monitor, loads, temperatures and what limits the game.

**Install**
- `.exe` installer (x64 and ARM64, .NET included), uninstall from Windows Settings → Apps;
  or the zip with `scripts\install.ps1`.

**Agent**
- Windows service, local network only, HTTPS with its own certificate, pairing code.
- Sensors through LibreHardwareMonitor; GPU load as reported by the graphics driver.
