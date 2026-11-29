# ScanPilot

A free, open-source scanner app for **Windows 10 and Windows 11**: easy one-click scanning, automatic cleanup, OCR, file size control and PDF tools, all offline.

> Status: **M5 done**: WIA, TWAIN (incl. old 32-bit drivers) and driverless network (eSCL) scanning; preview with multi-area scan; crop; passport print sheets; custom presets; Save as PDF/JPG/PNG with file size control. Straighten, auto-crop, adjust (whiten paper, B&W…), blank-page removal, OCR and searchable PDFs. Library with search inside scans, phone as scanner, import/merge PDFs and images, command line.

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
| `src/ScanPilot.Drivers.Wia` | Windows Image Acquisition (WIA 2.0) driver for USB and network scanners |
| `src/ScanPilot.Drivers.Escl` | Driverless network scanning (eSCL/AirScan): DNS-SD discovery + manual IP |
| `src/ScanPilot.Drivers.Twain` | TWAIN driver: starts the helper below and streams pages back |
| `src/ScanPilot.TwainWorker` | TWAIN helper process (.NET Framework 4.7.2, built as 32-bit and 64-bit; isolates old drivers). Test without a scanner: set `SCANPILOT_TWAIN_FAKE=1` |
| `src/ScanPilot.Imaging` | Crop, rotate, resize, encode, DPI in JPEG/PNG headers |
| `src/ScanPilot.Import` | Import PDFs/images/TIFF (Windows decoders) and the phone upload server |
| `src/ScanPilot.Library` | SQLite + FTS5 library of saved documents (search inside scans) |
| `src/ScanPilot.Cli` | `scanpilot` command line: `list`, `presets`, `scan --preset receipt --out D:\Scans` |
| `src/ScanPilot.Ocr` | Text recognition with Windows' built-in OCR engine (offline) |
| `src/ScanPilot.Export` | PDF/JPG/PNG export with file size targeting ("under X KB", exact pixel size) |
| `src/ScanPilot.App` | WinUI 3 desktop app (MVVM) |
| `tests/ScanPilot.Core.Tests` | xUnit tests |
| `docs/PLAN.md` | Feature list and roadmap |

Logs and settings: `%LocalAppData%\ScanPilot\`.

## License

MIT, see [LICENSE](LICENSE).
