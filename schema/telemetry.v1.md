# DexPanel wire protocol — schema v1

Every WebSocket message is a UTF-8 JSON object with `v` (schema version, currently `1`) and `type`.
Property names are camelCase. A metric the agent cannot read is sent as `null`, never omitted and
never estimated.

Status: **Milestone 3** — complete v1 schema: connection, authentication, heartbeat and
CPU / GPU / RAM / storage / network / process telemetry.

## HTTP

| Endpoint | Auth | Response |
|---|---|---|
| `GET /api/health` | none | `{ status, schemaVersion, agentVersion, agentUptimeSeconds }` |
| `GET /api/info` | `Authorization: Bearer <token>` | `{ schemaVersion, agentVersion, hostname, osDescription, logicalProcessors, systemUptimeSeconds, agentStartedAt, enabledModules, intervals, heartbeatIntervalSeconds, connectedClients }` |

Unknown `/api/*` paths return 404.

## WebSocket `/ws`

Connection flow:

1. Client opens `ws(s)://<agent>/ws`. Browser upgrades must be same-origin (403 otherwise).
2. Within **5 s** the client sends `auth`. Anything else, an invalid token or a timeout closes the
   socket (policy violation, 1008) after an `error` message where possible.
3. Agent replies `hello`.
4. Agent sends `ping` every `heartbeatIntervalSeconds`; client answers `pong`. A client silent for
   3 intervals is disconnected.
5. One session per `clientId`: a new authenticated connection with the same id closes the old one
   (`error` code `replaced`).
6. When the agent shuts down it closes every socket with 1001 (Going Away).

### Client → server (strictly validated: max 4 KB, no unknown or duplicate properties)

```json
{ "v": 1, "type": "auth", "token": "<pairing code, e.g. K7QM4XPA; case, spaces and dash ignored>", "clientId": "<8-64 chars [A-Za-z0-9_-]>" }
{ "v": 1, "type": "pong", "ts": 1764602400000 }
```

### Server → client

```json
{ "v": 1, "type": "hello", "agentVersion": "0.1.0", "hostname": "DEX-PC", "sessionId": "5af357fd742a",
  "heartbeatIntervalSeconds": 10, "enabledModules": ["cpu","gpu","ram","storage","network","processes"],
  "intervals": { "hardwareMs": 1000, "systemMs": 1000, "storageNetworkMs": 1000, "processesMs": 2000 } }

{ "v": 1, "type": "ping", "ts": 1764602400000 }

{ "v": 1, "type": "error", "code": "auth_failed", "message": "Invalid pairing code." }
{ "v": 1, "type": "error", "code": "rate_limited", "message": "Too many wrong pairing codes. Try again in 7 min." }
```

```json
{ "v": 1, "type": "telemetry", "seq": 42, "ts": 1764602400000, "systemUptimeSeconds": 18000,
  "cpu": { "name": "AMD Ryzen 9 7900X 12-Core Processor", "loadPct": 23.4, "tempC": 61.2,
           "clockMHz": 5112.0, "maxClockMHz": 5450.0, "powerW": 78.5, "fanRpm": 1420, "fanState": null,
           "cores": [ { "index": 1, "loadPct": 30.0, "clockMHz": 5400.0 } ] },
  "gpu": { "name": "NVIDIA GeForce RTX 4070", "loadPct": 41.0, "tempC": 54.0, "hotspotC": 66.0,
           "vramUsedMB": 3870.0, "vramTotalMB": 12282.0, "coreClockMHz": 2610.0,
           "memoryClockMHz": 10501.0, "powerW": null },
  "ram": { "totalMB": 31923.0, "usedMB": 13020.0, "availableMB": 18903.0, "loadPct": 40.8 },
  "storage": { "drives": [
      { "name": "C:", "label": null, "fileSystem": "NTFS", "totalGB": 1862.9, "usedGB": 1640.2,
        "freeGB": 222.7, "usedPct": 88.0, "readBps": 1572864.0, "writeBps": 20480.0, "activePct": 3.2 } ] },
  "network": { "adapters": ["Ethernet"], "downloadBps": 4404019.0, "uploadBps": 186000.0,
               "totalReceivedBytes": 38654705664.0, "totalSentBytes": 2147483648.0,
               "pingMs": 14.0, "jitterMs": 2.3, "lossPct": 0.0, "gatewayPingMs": 0.8, "pingTarget": "1.1.1.1" },
  "processes": { "count": 312,
      "byCpu":    [ { "name": "chrome", "instances": 23, "cpuPct": 4.2, "memoryMB": 2450.3 } ],
      "byMemory": [ { "name": "chrome", "instances": 23, "cpuPct": 4.2, "memoryMB": 2450.3 } ] } }
```

Telemetry rules:

- A module turned off in `agent.json` is `null`. A metric the agent could not read is `null`.
  Keys are never omitted and `0` is never used as a stand-in.
- Values are rounded to one decimal. `cpu.clockMHz` is the average of active cores (parked cores
  reporting 0 MHz are excluded); `cores[].loadPct` averages the core's hardware threads.
- `cpu.clockMHz` uses effective clocks (real work, including sleep); `maxClockMHz` is the
  fastest core's running frequency (peak boost).
- `network.pingMs` is the median of the last 5 replies from `pingTarget`, `jitterMs` the mean
  difference between consecutive replies, `lossPct` the share without a reply over the last 30 s,
  `gatewayPingMs` the router's ping. Null until replies arrive; `pingTarget` null = internet ping off.
- `cpu.fanRpm` is null until the CPU fan is known; `cpu.fanState` then says why: `learning` (the
  agent is still finding the fan that follows the CPU temperature) or `none` (no fan speeds readable).
- Rates (`readBps`, `writeBps`, `downloadBps`, `uploadBps`) and `processes.byCpu` need two
  samples: they are `null` on the first frame and after a pause of more than three intervals.
- Drives: fixed, ready volumes; capacity refreshed every 10 s; throughput and active time from
  the Windows `LogicalDisk` performance counters.
- Network: summed over adapters that have a default gateway (virtual switches are excluded so
  traffic is not counted twice). Totals are the adapters' own counters (usually since boot).
- Processes: same-named processes are summed (`instances`); `cpuPct` is a share of all logical
  CPUs (Task Manager scale); `memoryMB` is the working set. Top 15 each, every `processesMs`.
- Frames are only produced while at least one client is connected. A newly authenticated
  client receives the most recent frame (if under 5 s old) right after `hello`.

`hello` (and `GET /api/info`) also carry:

```json
"environment": { "isWindows": true, "isElevated": true, "pawnIoInstalled": true, "pawnIoVersion": "2.2.0" },
"sensors": { "cpu.loadPct": "ok", "cpu.tempC": "requiresAdmin", "gpu.powerW": "unavailable", "ram.usage": "ok" }
```

Status keys added in M3: `storage.capacity`, `storage.throughput`, `storage.activeTime`,
`network.throughput`, `processes.memory`, `processes.cpu`.

Sensor status values: `ok`, `unavailable` (hardware does not report it), `requiresAdmin`,
`driverMissing` (PawnIO not installed), `disabled` (module off), `unsupported` (not Windows).

Error codes: `auth_required`, `auth_failed`, `auth_timeout`, `rate_limited`, `invalid_message`,
`unsupported_version`, `replaced`, `server_full`, `heartbeat_timeout`.

## Media and audio (since 1.1, same schema version)

Sent only when DexPanel Companion runs in the user's session. Images are fetched over HTTPS with the
bearer token: `GET /api/media/art/{artId}` and `GET /api/media/icon/{appId}` (PNG/JPEG, 404 if unknown).

Server → client:

```jsonc
{ "v": 1, "type": "helper", "connected": true, "version": "1.0.0" }   // on connect and on change
{ "v": 1, "type": "media", "available": true, "source": "spotify", "sourceName": "Spotify",
  "title": "…", "artist": "…", "album": "…", "status": "playing",        // playing | paused | stopped
  "positionMs": 81000, "durationMs": 214000,                               // null if unknown
  "canPlayPause": true, "canNext": true, "canPrevious": true, "canSeek": true,
  "canShuffle": true, "canRepeat": true, "shuffle": false, "repeat": "none", // none | track | list | null
  "artId": "a0123456789abcdef" }                                           // every second while playing
{ "v": 1, "type": "audio", "master": { "name": "Speakers", "volume": 80, "muted": false },
  "apps": [ { "id": "spotify", "name": "Spotify", "volume": 65, "muted": false, "active": true, "hasIcon": true } ] }
{ "v": 1, "type": "levels", "ts": 1733150000000, "master": 0.42, "apps": { "spotify": 0.38 } } // ~12/s, subscribers only
{ "v": 1, "type": "deck", "buttons": [ { "id": "mic", "label": "Microphone", "icon": "mic",
  "hasImage": false, "color": null, "active": true } ] }            // picture: /api/media/icon/deck-{id}
{ "v": 1, "type": "devices", "devices": [ { "id": "3f2504e0-…", "name": "WH-1000XM4", "kind": "headphones",
  "connection": "bluetooth", "connected": true, "batteryPct": 80, "signalPct": null } ] }
  // kind: headphones headset speaker mouse keyboard gamepad phone watch computer other
  // connection: bluetooth | bluetoothLE; batteryPct/signalPct 0–100 or null (not reported)
{ "v": 1, "type": "hung", "apps": [ { "name": "Discord", "title": "#general - Discord", "since": 1764950400000 } ] }
  // apps with a window Windows marks "Not responding"; checked every 2 s, sent when the list changes (≤ 10)
{ "v": 1, "type": "endProcessResult", "name": "steam", "ended": 6, "error": null }
  // reply to endProcess; error explains what couldn't be ended (null when all were)
```

Client → server:

```jsonc
{ "v": 1, "type": "media", "action": "playPause" }        // also next, previous
{ "v": 1, "type": "media", "action": "seek", "positionMs": 90000 }
{ "v": 1, "type": "media", "action": "shuffle", "shuffle": true }
{ "v": 1, "type": "media", "action": "repeat", "repeat": "list" }
{ "v": 1, "type": "volume", "target": "master", "volume": 40 }   // or "muted": true; target = app id
{ "v": 1, "type": "subscribe", "levels": true }                  // Media page visible / hidden
{ "v": 1, "type": "deck", "button": "discord" }                  // Stream Deck button pressed (id only)
{ "v": 1, "type": "endProcess", "target": "steam" }            // end every "steam" process
{ "v": 1, "type": "notification", "action": "dismiss", "target": "1a2b-1d9f3e" }   // or "action": "clear" (all)
```

`endProcess` is carried out by the DexPanel app as the signed-in user (no administrator rights), so
only that user's own apps in their session can be ended. Windows' own processes and DexPanel are
refused, and it can be turned off in the DexPanel app (Panel → Phone controls). The name must be
1–64 characters of letters, digits, space and `._-()+`.

## Hardware summary (`hwReport`)

Built by the agent on request; never streamed. The phone asks with
`{ "v": 1, "type": "hwRequest" }` (optional `"gameTesting": true|false` to start/stop game testing,
`"target": "<game id>"` to test a game again) and gets the report back on its own connection. The
DexPanel app's **Overview** page asks for it over the local pipe (`{ "type": "hwRequest", "psuWatts": 750 }`: `psuWatts` saves the power
supply's wattage first, `0` clears it). The phone will get the same message once its page exists.

```jsonc
{ "v": 1, "type": "hwReport", "generatedAt": 1796743103000,
  "system": { "os": "Windows 11 Pro", "version": "24H2", "build": 26100, "manufacturer": "Micro-Star",
              "model": "MS-7E26", "isLaptop": false, "powerPlan": "balanced", "uptimeHours": 5.2 },
  "cpu": { "name": "AMD Ryzen 7 7800X3D", "cores": 8, "threads": 16, "maxClockMHz": 4200, "socket": "AM5" },
  "gpus": [ { "name": "NVIDIA GeForce RTX 4070", "vramMB": 12282, "driverVersion": "32.0.15.6614",
              "driverDate": "2026-10-01", "pcieWidth": 16, "pcieMaxWidth": 16, "primary": true } ],
  "board": { "manufacturer": "Micro-Star", "product": "MAG B650 TOMAHAWK", "biosVersion": "7D75v1E", "biosDate": "2026-05-01" },
  "memory": { "totalMB": 32768, "kind": "DDR5", "slots": 4, "channels": "dual",
              "modules": [ { "slot": "DIMM_A2", "capacityMB": 16384, "ratedMTs": 6000, "configuredMTs": 6000,
                             "manufacturer": "Kingston", "partNumber": "KF560C30-16" } ] },
  "disks": [ { "model": "Samsung 990 PRO", "kind": "nvme", "sizeGB": 2000, "health": "ok", "wearPct": 3, "tempC": 40,
               "system": true, "volumes": [ { "letter": "C:", "totalGB": 1999, "freeGB": 900, "system": true } ] } ],
  "power": { "peakCpuW": 120, "peakGpuW": 220, "estimatedLoadW": 390, "recommendedW": 550, "psuW": 850 },
  "findings": [ { "id": "memory.channels", "severity": "good", "area": "memory",
                  "title": "Dual-channel memory", "detail": "…" } ],
  "score": 100,
  "games": [ { "id": "worldoftanks", "name": "World of Tanks", "state": "done", "minutes": 20, "testMinutes": 20,
               "lastPlayed": 1796743103000, "score": 92, "rating": "excellent", "avgFps": 141.6, "lowFps": 98.2, "refreshHz": 144,
               "gpu": { "avg": 86, "max": 99 }, "cpu": { "avg": 31, "max": 58 }, "coreMax": 81, "ram": { "avg": 54, "max": 58 },
               "gpuTempMax": 72, "cpuTempMax": 79, "gpuPct": 65, "cpuPct": 0, "otherPct": 35, "verdict": "gpu" } ] }
```

- Any part Windows can't read is `null` (or an empty list); a check without its data is skipped.
- `findings` are ordered worst first. `severity`: `bad` (−25), `warn` (−10), `info` (tip, 0),
  `good` (passed, 0); `score` = 100 minus those, 0–100.
- `games`: game tests, measured while the owner plays (no benchmark). The DexPanel app reports the
  app in front when it fills its monitor (`{ "type": "foreground", "foreground": { "id": "worldoftanks",
  "name": "World of Tanks", "pid": 4242, "refreshHz": 144 } }`, `null` when none; browsers, video
  players and Windows are never reported). A game without a finished test is measured, even with no
  phone connected, during its first `testMinutes` (20) minutes of real play — samples with the GPU at
  least 25 % busy — then frozen (`state` `done`). `{ "type": "hwRequest", "resetGame": "worldoftanks" }`
  drops a result so the game is tested again. Testing is off until the owner starts it
  (`{ "type": "hwRequest", "gameTesting": true }`, `false` stops it; the report's `gameTesting` says
  which); `"refresh": true` reads the parts again at once (otherwise they're reused for 10 minutes).
  - FPS: the time between the game's Present calls (Windows' DXGI / D3D9 ETW events, as PresentMon
    counts them; nothing is injected into the game). `avgFps` = frames ÷ their time; `lowFps` = "1 % low",
    the rate the slowest 1 % of frames fall below. Gaps over 250 ms (pauses, loading) are left out.
    `null` when no frames were seen (Vulkan / OpenGL games that don't present through DXGI).
  - `score` (null without FPS) = 70 for the rate + 30 for smoothness. Rate: on a log scale from 30 FPS (0)
    to the monitor's refresh rate, counted between 60 and 144 Hz (70). Smoothness: `lowFps` ≥ 70 % of
    `avgFps` = 30, ≤ 30 % = 0. `rating`: ≥ 85 excellent, ≥ 70 good, ≥ 50 ok, else poor.
  - `gpu` / `cpu` (whole processor) / `ram`: average and highest load in %; `coreMax` the busiest single core.
  - Each sample counts as GPU-limited (GPU ≥ 90 %), CPU-limited (a core ≥ 85 % or the CPU ≥ 90 %) or
    neither (FPS cap, V-Sync, menus) → `gpuPct` / `cpuPct` / `otherPct`. Once done, `verdict`: `cpu`
    (CPU-limited ≥ 40 %), `gpu` (GPU-limited ≥ 60 %), `headroom` (neither ≥ 60 %) or `mixed`; finished
    tests also give advice in `findings` (`game.limit`, never costs points).
  - Up to 30 games, most recent first, kept in `%ProgramData%\DexPanel\games.json`.
- `power`: the power supply can't be read, so `psuW` is what the owner entered. The need is
  the highest CPU + GPU power the panel has measured + 50 W; `recommendedW` = need × 1.4, rounded
  up to 50 W (at least 450 W). Peaks are kept in `%ProgramData%\DexPanel\power-peaks.txt` and
  start over when the graphics card changes.

