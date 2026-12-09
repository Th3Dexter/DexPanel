# Configuration

Both files live in the same folder: `%ProgramData%\DexPanel\` by default, or the folder of the
file passed with `--config`. JSON with `//` comments and trailing commas is accepted.

## agent.json (the Windows agent)

Created on first run. **Restart the agent** after editing it. Unknown keys are rejected with a
clear error, so typos don't go unnoticed.

```jsonc
{
  "bindAddress": "auto",          // or a LAN IPv4 such as "192.168.1.50"; never 0.0.0.0
  "port": 8420,                   // HTTP: setup page + public CA certificate only
  "httpsPort": 8443,              // HTTPS/WSS: the dashboard
  "requireHttps": true,           // false = dashboard also on plain HTTP (development)
  "pairingToken": "K7QM4XPA",     // 8 chars, 2-9 A-Z without I L O; delete to generate a new one (phones must pair again)
  "intervals": {
    "hardwareMs": 1000,           // CPU/GPU sensors          250–60000
    "systemMs": 1000,             // RAM
    "storageNetworkMs": 1000,     // disks + network
    "processesMs": 2000           // top processes
  },
  "modules": { "cpu": true, "gpu": true, "ram": true, "storage": true, "network": true, "processes": true },
  "pingTarget": "1.1.1.1",        // internet host for ping / jitter / loss (once a second while a phone is connected); "" = router only
  "cpuFanSensor": "auto",         // "auto": learns the fan that speeds up with CPU temperature (remembered in cpu-fan.txt; delete it to relearn), or a name from --dump-sensors
  "heartbeatIntervalSeconds": 10, // 2–60
  "maxClients": 4,                // 1–16
  "logLevel": "Information"       // Trace, Debug, Information, Warning, Error, Critical, None
}
```

## dashboard.json (optional defaults for the phone)

Not created automatically (without it the agent answers 204 and the phone uses built-in defaults). If present, the phone loads it every time it connects, so after
editing it just **reload the page** (no agent restart). Every key is optional. Unknown keys and
out-of-range values are ignored (with a warning in the agent log if the file isn't valid JSON).

Precedence: **built-in defaults ← dashboard.json ← changes made in Settings on the phone**.
Settings → *Reset to defaults* removes the phone's own changes.

```jsonc
{
  "backdrop": "lines",             // lines (Background 1) | aurora (Background 2, glow) | off
  "backdropReactive": true,        // background follows load, temperatures and music
  "accent": "cyan",               // cyan (sky) | indigo | purple | mint | green | white, or any "#rrggbb"
                                   // (tile icons, meters, switches; too-dark colours are brightened)
  "refreshMs": 1000,              // UI redraw while active, 500–10000
  "historyMinutes": 5,            // history graphs, 1–60
  "scenes": { "performance": true, "media": true, "deck": true, "calendar": true, "devices": true, "system": true, "pc": true },   // Overview is always shown
  "startScene": "last",
  "uiSize": "auto",               // small | auto | large  (the app scales to the screen; this nudges it)
  "customPages": [                // your own tile pages (normally made on the phone: Settings → Pages)
    { "id": "c1", "name": "Gaming", "layout": [ { "id": "cpu", "x": 0, "y": 0, "size": "L" } ] }
  ],                              // layout: x 0–3, y 0–1 slots; size S 1×1, T 1×2, W 2×1, L 2×2
                                  // tile ids: health cpu gpu cooling memory session network disks media
  "pageOrder": ["overview", "c1", "performance"],  // swipe order; pages not listed follow in the default order           // page the app opens on: last | overview | performance | media | deck | calendar | devices | system
  "oled": {
    "dimAfterSec": 60,            // 0 = never, up to 3600
    "dimLevel": 60,               // 0–100 (% darker; 100 = black)
    "pixelShift": true,
    "pixelShiftMinutes": 2,       // 1–60
    "reducedMotion": true,
    "idleRefreshMs": 5000,        // UI redraw while dimmed, 1000–60000
    "keepScreenOn": true          // Screen Wake Lock (needs HTTPS)
  }
}
```
