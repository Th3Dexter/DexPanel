# Third-party notices

DexPanel includes or uses the following open-source components. Each is the property of its
authors and is used under its own license.

## Windows agent and DexPanel app

| Component | License | Use |
|---|---|---|
| [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) | MPL-2.0 | Reads CPU, GPU, motherboard, memory and storage sensors (used unmodified; source at the link) |
| [HidSharp](https://www.zer7.com/software/hidsharp) | Apache-2.0 | USB devices, used by LibreHardwareMonitor |
| [Microsoft.Diagnostics.Tracing.TraceEvent](https://github.com/microsoft/perfview) | MIT | Counts a game's frames (FPS) from Windows events |
| [NAudio](https://github.com/naudio/NAudio) | MIT | App volumes and sound levels |
| [Ical.Net](https://github.com/ical-org/ical.net) | MIT | Reads calendar (iCal) links |
| [NodaTime](https://nodatime.org) | Apache-2.0 | Time zones, used by Ical.Net |
| [Microsoft.Data.Sqlite](https://github.com/dotnet/efcore) | MIT | Reads the Windows notification list |
| [SQLitePCLRaw](https://github.com/ericsink/SQLitePCL.raw) | Apache-2.0 | SQLite for Microsoft.Data.Sqlite |
| [.NET](https://github.com/dotnet/runtime), ASP.NET Core, Windows Forms | MIT | Runtime (included in release packages) |

Optional, not included: the [PawnIO](https://pawnio.eu) driver, installed separately for CPU
temperatures on some processors.

## iPhone dashboard

| Component | License |
|---|---|
| [React](https://react.dev) | MIT |
| [Recharts](https://recharts.org) | MIT |
| [Lucide](https://lucide.dev) icons | ISC |
| [Workbox](https://github.com/GoogleChrome/workbox) (offline support) | MIT |
| [Tailwind CSS](https://tailwindcss.com) (build tool) | MIT |

The animated background's noise follows Stefan Gustavson's public-domain simplex noise.
