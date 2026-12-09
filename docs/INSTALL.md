# Build and install

## Requirements (PC)

- Windows 10/11 x64, administrator rights
- To build from source: .NET 11 SDK (`winget install Microsoft.DotNet.SDK.11`) and
  Node.js 22+ (`winget install OpenJS.NodeJS.LTS`). Not needed with a release package (below).
- PawnIO driver (for CPU temperature, clocks and power): `winget install --id namazso.PawnIO -e`
- Your home network set to **Private** in Windows (Settings → Network & Internet)
- Recommended: a fixed IP for the PC (DHCP reservation in the router)

## Other PCs: release package

On the PC with the source, make a package once:

```powershell
.\scripts\package.ps1            # → dist\DexPanel-<version>-win-x64.zip (.NET included)
                                 #   and dist\DexPanel-Setup-<version>-win-x64.exe (needs Inno Setup 6)
```

On the other PC, run the **.exe** (it asks for administrator rights; Windows may say the app is
unrecognised because it isn't code-signed: *More info → Run anyway*). Or copy the zip, unzip it,
open PowerShell **as administrator** in that folder and run `.\scripts\install.ps1`. Both do the same. Nothing is built there; no SDK, Node.js or .NET runtime needed (still
install PawnIO for CPU sensors). Each PC makes its own certificate and pairing code: on the phone,
trust that PC's certificate once (its setup page) and add its app address to the Home Screen;
every PC becomes its own icon. The Stream Deck buttons are per PC and per Windows user.

The sensors adapt to the hardware: AMD and Intel CPUs (including Intel's P/E-core CPUs), NVIDIA,
AMD and Intel GPUs (with several GPUs the one with the most memory is shown, NVIDIA first), any
number of disks and network adapters.

## Install as a Windows Service (normal use)

Run in an elevated PowerShell, from the repository folder:

```powershell
.\scripts\install.ps1
```

It builds and tests everything, then installs to `%ProgramFiles%\DexPanel`. It registers the
**DexPanel** service: LocalSystem, delayed automatic start, restarts automatically on failure or
when the LAN address changes. It also locks down `%ProgramData%\DexPanel`, opens the firewall for
Private networks only, and prints the setup and pairing links.

It also installs the **DexPanel** app (`%ProgramFiles%\DexPanel\companion`, Start menu →
DexPanel): a small window that runs under your Windows account and provides the Media and Deck
pages (now playing, volumes, levels, Stream Deck buttons).
The service can't do this itself because it runs as SYSTEM, outside your session. The companion
starts at every sign-in (HKLM `Run`), has a Start-menu shortcut, talks only to the local agent over
a named pipe and opens no network port.

In the app:
- **Panel** tab: **Turn on / off** and **Restart** (no admin prompt; "off" stays off, also after a
  restart of the PC, until you turn it on again), the pairing code and the phone links with
  **Copy** buttons, and **Open log folder**.
- **Overview** tab: what's in the PC (processor, graphics, motherboard, memory, drives, power supply)
  and a **setup score** with checks that explain what to fix: memory in single channel or without
  XMP/EXPO, Windows on a hard disk, failing, worn or full drives, a graphics card in a slower PCIe
  slot, old graphics driver or BIOS, the Power saver plan, and whether the power supply (enter its
  wattage) has headroom over the highest power the panel has measured. **Game tests** (off until you
  press **Start testing**; **Stop testing** any time): the first 20 minutes you play a game full screen are its test — average FPS and "1 % low" against your
  monitor's refresh rate, a score, average and highest GPU, CPU and RAM load, top temperatures and
  whether the graphics card or the processor holds it back. Measured from the game itself (like
  PresentMon; nothing is injected, no benchmark), then kept; **Test again** starts over. FPS works for
  DirectX games; Vulkan and OpenGL games may show none. `DexPanel.Agent.exe --fps <process id>`
  (as administrator, with the service stopped or not) prints a game's FPS to check. **Copy report** puts it all
  on the clipboard as text.
- **Stream Deck** tab: the phone's buttons (see [DECK.md](DECK.md)).

Closing the window keeps the app running next to the clock (the phone still needs it); right-click
that icon → **Exit** to quit. At sign-in it starts in the background, without the window. It also keeps the panel running: if the panel is
not running and wasn't turned off in the app (for example after waking the PC), it starts it
within about 20 seconds.

Then do the one-time iPhone steps in [IOS-CERTIFICATE.md](IOS-CERTIFICATE.md) and the display
settings in [IOS-DISPLAY-SETTINGS.md](IOS-DISPLAY-SETTINGS.md).

| Task | Command (elevated) |
|---|---|
| Update after pulling new code | `.\scripts\install.ps1` (keeps configuration, token, certificates) |
| Hard reset (remove everything, rebuild, reinstall, self-check) | `.\scripts\reset.ps1` (add `-SetNetworkPrivate` on your home network). New code **and** new certificate: redo the iPhone setup. |
| Show the links again | `& "$env:ProgramFiles\DexPanel\DexPanel.Agent.exe" --show-pairing` |
| New pairing token | `& "$env:ProgramFiles\DexPanel\DexPanel.Agent.exe" --regenerate-token`, then `Restart-Service DexPanel` |
| Status / restart | `Get-Service DexPanel` · `Restart-Service DexPanel` |
| Logs (warnings and errors) | Event Viewer → Windows Logs → Application → source **DexPanel** |
| Check sensors | `Stop-Service DexPanel; & "$env:ProgramFiles\DexPanel\DexPanel.Agent.exe" --dump-sensors; Start-Service DexPanel` |
| App not running | Start menu → **DexPanel** (Panel tab: "Connected to the panel") |
| Uninstall | Installed with the .exe: Settings → Apps → DexPanel → Uninstall (it asks whether to delete configuration and certificates). Otherwise `.\scripts\uninstall.ps1` (add `-RemoveData` to delete them) |

## Development

```powershell
cd dashboard; npm install; npm test; npm run build; cd ..
cd agent;    dotnet test --solution DexPanel.slnx
dotnet run -c Release --project src\DexPanel.Agent      # elevated, stop the service first
```

Hot-reload the dashboard against a running agent: set `"requireHttps": false` in `agent.json`, then

```powershell
cd dashboard
$env:DEXPANEL_AGENT = 'http://192.168.1.50:8420'; npm run dev
```

End-to-end protocol test (17 checks) against a running agent:

```powershell
$env:NODE_EXTRA_CA_CERTS = "$env:ProgramData\DexPanel\certs\ca.cer"
node scripts\smoke-test.mjs --url https://192.168.1.50:8443 --http http://192.168.1.50:8420 --config "$env:ProgramData\DexPanel\agent.json"
```
(The data folder is admin-only, so run this elevated.)
