# ScanPilot

A free, open-source scanner app for **Windows 10 and Windows 11**: easy one-click scanning, automatic cleanup, OCR, file size control and PDF tools, all offline.

> Status: **M0 (foundation)**. The app shell and a virtual test scanner work. Real scanner support (WIA, then TWAIN) is next.

## Build and run

Requirements: Windows 10 1809+ or Windows 11, [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build ScanPilot.slnx
dotnet run --project src/ScanPilot.App          # launch the app
dotnet test --solution ScanPilot.slnx           # run tests
```

No scanner? The built-in **ScanPilot Virtual Scanner** makes sample pages (you can hide it in Settings).

## Project layout

| Path | What it is |
|---|---|
| `src/ScanPilot.Core` | Models, driver interface, scan sessions, presets (with file size rules), settings |
| `src/ScanPilot.Drivers.Virtual` | Fake scanner for development and tests |
| `src/ScanPilot.App` | WinUI 3 desktop app (MVVM) |
| `tests/ScanPilot.Core.Tests` | xUnit tests |
| `docs/PLAN.md` | Feature list and roadmap |

Logs and settings: `%LocalAppData%\ScanPilot\`.

## License

MIT, see [LICENSE](LICENSE).
