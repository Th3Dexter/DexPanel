# Security review (Milestone 6)

DexPanel is a **read-only** monitor for one home network. The review assumes an attacker on the
same Wi-Fi (another device, a guest) and a malicious website opened on the iPhone. A local
administrator on the PC is out of scope: they already control the machine.

## What an attacker could want and what stops them

| Threat | Mitigation | Verified by |
|---|---|---|
| Reach the agent from the internet | Binds to one **private** LAN IPv4 only; `0.0.0.0` and public addresses are refused at startup. The firewall rule allows only **Private** networks from the **local subnet**. | `SecurityTests`, `firewall-rule.ps1` |
| Read telemetry / pair from another LAN device | 8-character random pairing code (31 symbols, ≈ 2^39.6), compared in constant time. Brute force is capped by `AuthAttemptLimiter`: 5 wrong codes per address and 30 in total per 10 min; while locked, attempts are refused (`rate_limited` / HTTP 429) without checking the code. 1 s delay after each failure; at most 8 unauthenticated sockets; auth must arrive within 5 s. Worst case ≈ 4 300 guesses/day → decades on average. Side effect: someone on the LAN can deliberately trigger the global lockout and block new pairing for 10 min (already paired phones are blocked too while it lasts). | limiter + token tests, smoke test |
| Steal the token | Delivered in the URL **fragment** (never sent over the network, stripped from the address bar). Never written to logs or the Event Log. Only printed in an elevated console. The config folder is ACL-locked to SYSTEM + Administrators. HTTP never accepts it (API/WS are HTTPS-only). | code review, `install.ps1` |
| Eavesdrop / tamper on Wi-Fi | HTTPS/WSS only (TLS 1.2+; TLS 1.3 negotiated, TLS 1.1 refused). Plain HTTP serves only the setup page, the public CA certificate and `/api/health`. Everything else redirects or returns 403. | smoke test, `openssl s_client` |
| Misuse of the local root certificate | **Name constraints** (critical): it can only certify private IPs and `.local`/PC-name hosts. Path length 0. Private key ACL-protected and never served. | `Root_cannot_vouch_for_public_addresses_or_websites` |
| A website on the phone talking to the agent (CSWSH) | WebSocket upgrades must be same-origin; the token lives in the dashboard origin's storage only. | smoke test (cross-origin → 403) |
| Run commands on the PC | No arbitrary commands, by design. Besides `auth`/`pong`, a paired phone can send only fixed media actions (play/pause, next, previous, seek, shuffle, repeat), set a volume or mute (`master` or an app id `[a-z0-9._-]{1,64}`, 0–100), press a Stream Deck button **by id** and subscribe to levels. What a button does is defined only in `deck.json` in the user's profile on the PC; the phone cannot add or change buttons. It can also ask to **end an app by name** (1–64 characters of letters, digits, space and `._-()+`); DexPanel Companion does this as the signed-in user without administrator rights, only for processes in that user's session, never for Windows' own processes or DexPanel, and only while "Let the phone end apps" is on in the DexPanel app. It can also dismiss a PC notification **by id** (hex and one dash), or clear them all; Windows is asked to remove it from its notification centre too, which it may refuse for other apps. Each is validated by the strict parser and forwarded to DexPanel Companion as a typed command, never as text to execute. There are no write endpoints; `dashboard.json` is read, never written. | parser tests (`MediaParserTests`, `ProcessControlTests`) |
| Abuse of the companion pipe | The agent's pipe `\\.\pipe\DexPanel.Companion` allows SYSTEM and **interactive** (signed-in) users only, one connection at a time; nothing on the network can reach it. Everything the companion sends is validated and re-serialised (lengths clipped, ids and enums checked, images PNG/JPEG only and size-capped, 4 MB per line). Residual: another program running in your session could pretend to be the companion and show fake music info or ignore volume commands. | `MediaHubTests` |
| Malformed or oversized input | Strict parser: 4 KB max, known message types and fields only, duplicate keys rejected, JSON depth 2. HTTP body and header limits are 16 KB each. Unknown `/api` routes return 404. | parser tests, smoke test |
| XSS in the dashboard | Strict CSP (`default-src 'self'`, no inline script), no third-party requests, React escaping (process names are text). | headers checked by smoke test |
| Turning the panel off/on from the DexPanel app | install.ps1 lets interactive users **start and stop** the DexPanel service (SDDL `RPWPLCRC` for IU), nothing else: not change its configuration or binary (that would allow privilege escalation). | install.ps1 |
| Resource exhaustion | Live audio levels (~12/s) are produced only while a phone has the Media page open. At most 4 clients. Bounded per-client queues that drop the oldest frame. Sensors aren't polled while nobody is connected. One shared serialisation per tick. | code review, performance run |
| Vulnerable dependencies | `npm audit`: 0 (the build-tool `glob`/`minimatch` are pinned to patched versions via `overrides`). `dotnet list package --vulnerable`: none. | 2026-12-01 |

## Accepted residual risks

- **Kernel driver:** CPU sensors need the third-party **PawnIO** driver and an agent running as
  LocalSystem. That is the same trust LibreHardwareMonitor itself requires. Without PawnIO those
  values are simply unavailable.
- **Ping:** while a phone is connected, the agent sends one ICMP echo per second to `pingTarget`
  (1.1.1.1 by default) and to the router. Nothing else goes out; set `"pingTarget": ""` to keep
  everything inside the LAN.
- **Health endpoint:** reveals that DexPanel runs and its version, nothing else.
- **Pairing token at rest:** stored in plain text in `agent.json`, readable only by
  SYSTEM/Administrators. Rotate it with `--regenerate-token`; every phone must then pair again.
- **No per-device revocation:** all paired phones share one token. Regenerating it unpairs all of them.

## Routine

- After updates: `npm audit` and `dotnet list DexPanel.slnx package --vulnerable --include-transitive`.
- If a phone is lost: run `--regenerate-token`, restart the service, then pair the remaining phones again.
