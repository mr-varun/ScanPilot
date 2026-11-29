# ScanPilot

A free, open-source scanner app for **Windows 10 and Windows 11**. Scan from almost any scanner,
clean the pages up, and save exactly the file you need (PDF, JPG or PNG, under a size limit, at an
exact pixel size), all offline.

- **Every kind of scanner**: WIA (USB/network), **TWAIN including old 32-bit drivers** (the ones
  Photoshop 7 uses), and driverless **Wi-Fi printer-scanners** (eSCL/AirScan). Your **phone camera** works too.
- **Preview and boxes**: preview the glass, draw boxes around a photo and a signature, and one scan
  gives you each as its own page (or press **Auto-detect**).
- **Online forms made easy**: "Passport photo for form" and "Signature for form" in one click,
  **save under X KB**, **exact pixel size** (e.g. 200 × 230), correct DPI in the file.
- **Passport photo sheets**: 8 copies on 4 × 6 in photo paper (30 on A4), real size, cut lines.
- **Clean-up**: crop (passport/visa/signature shapes), straighten, auto-crop, whiten paper,
  black & white, brightness/contrast, sharpen, remove blank pages, undo.
- **OCR**: copy text from a scan, save **searchable PDFs**, and find any document in the **Library**
  by a word inside it. Uses the OCR built into Windows, nothing to download.
- **Presets** for repeat jobs, **import/merge** PDFs and images, a **command line** for automation,
  and **automatic updates**.

## Install

Download **`ScanPilot.Desktop-win-Setup.exe`** from the
[latest release](https://github.com/mr-varun/ScanPilot/releases/latest) and run it. No admin rights
and no .NET install are needed; ScanPilot updates itself. On PCs where you cannot install software,
use the **Portable** zip from the same page.

> Windows may show "Windows protected your PC" because the installer is not code-signed yet:
> click **More info → Run anyway**.

## How to…

**Scan a document to PDF**: pick your scanner, choose **Document**, press **Scan**, then **Save…**.
For several pages, choose *More options → Document feeder* (or *both sides*).

**Passport photo for an online form**
1. Put the photo on the glass and press **Scan** (or **Preview**, box it, and **Scan 1 area**).
2. **Crop / edit → Crop**, choose *Passport photo 3.5 × 4.5 cm*, adjust, **Apply crop**.
3. **Save… → Passport photo for form** (JPG, 200 × 230 px, under 50 KB; change the numbers to
   match the form) → **Save**.

**Signature under 20 KB**: same as above with the *Signature* crop shape and **Signature for form**.
Tip: **Adjust → Black & white** makes signatures crisp and tiny.

**Photo and signature in one scan**: place both on the glass → **Preview** → **Auto-detect** (or
drag boxes yourself) → **Scan 2 areas**. Each becomes its own page, labelled *Photo* and *Signature*.

**Passport photo print sheet**: open the cropped photo in the Editor → **Print sheet** → choose
paper (4 × 6 in or A4) → **Make sheet** → **Save…** as PDF or JPG and print at **100 % / actual size**.

**Old scanner that worked in Photoshop**: pick the entry marked **(TWAIN)**. If a scan fails, turn
on *More options → Use the scanner's own window*.

**Wi-Fi printer-scanner not listed**: Settings → *Network scanners* → type its IP address
(shown on the printer's screen or network report).

**Use your phone**: **Use phone** → scan the QR code with the phone (same Wi-Fi) → take photos.
They arrive as pages. Allow ScanPilot on *private networks* if Windows asks.

**Merge PDFs**: **Import files**, select several PDFs/photos, then **Save…** as one PDF.

**Find an old scan**: **Library** → type any word that appears in the document.

## Command line

`scanpilot-cli.exe` is installed next to the app:

```powershell
scanpilot-cli list                                   # scanners, numbered
scanpilot-cli presets                                # preset ids
scanpilot-cli scan --preset receipt --source feeder --out D:\Scans
scanpilot-cli scan --scanner 2 --format jpg --size 200x230 --max-kb 50 --name "Photo_{counter}"
```

It prints the saved file paths on stdout and returns exit code 0 (ok), 1 (wrong options),
2 (scanner/save problem) or 3 (nothing scanned).

## Where things are

| What | Where |
|---|---|
| Saved scans | `Documents\ScanPilot` (change in Settings) |
| Settings, presets, library, logs | `%LocalAppData%\ScanPilot\` (Settings → *Open logs* when reporting a problem) |
| Program files | `%LocalAppData%\ScanPilot.Desktop\` (removed on uninstall; your data above is kept) |

## For developers

Requirements: Windows 10 1809+ or Windows 11, [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build ScanPilot.slnx
dotnet run --project src/ScanPilot.App          # launch the app
dotnet test --solution ScanPilot.slnx           # run the tests
./build/release.ps1 -Version 1.0.0              # installer → artifacts/releases
```

No scanner? The built-in **ScanPilot Virtual Scanner** makes sample pages (hide it in Settings).
`SCANPILOT_VIRTUAL_SCENE=photo-signature` puts a photo and a signature on its glass;
`SCANPILOT_TWAIN_FAKE=1` makes the TWAIN helper simulate a scanner.

**Releasing:** push a tag such as `v1.0.0`. The `release` workflow tests, builds the installer and
publishes it to GitHub Releases, where installed copies pick it up as an update.

| Path | What it is |
|---|---|
| `src/ScanPilot.App` | WinUI 3 desktop app (MVVM) |
| `src/ScanPilot.Core` | Models, driver interface, sessions, presets, settings, print-sheet layout |
| `src/ScanPilot.Drivers.Wia` | Windows Image Acquisition (WIA 2.0) |
| `src/ScanPilot.Drivers.Twain` + `src/ScanPilot.TwainWorker` | TWAIN via isolated 32/64-bit helper processes (.NET Framework 4.7.2) |
| `src/ScanPilot.Drivers.Escl` | Driverless network scanning (eSCL/AirScan): DNS-SD discovery + manual IP |
| `src/ScanPilot.Drivers.Virtual` | Fake scanner for development and tests |
| `src/ScanPilot.Imaging` | Crop, rotate, resize, filters, deskew, area detection, print sheets, DPI headers |
| `src/ScanPilot.Export` | PDF/JPG/PNG with size targeting and OCR text layer |
| `src/ScanPilot.Ocr` | Windows built-in OCR |
| `src/ScanPilot.Import` | PDF/image/TIFF import and the phone upload server |
| `src/ScanPilot.Library` | SQLite + FTS5 library (search inside scans) |
| `src/ScanPilot.Cli` | `scanpilot-cli` |
| `tests/ScanPilot.Core.Tests` | xUnit tests (real helper processes, fake eSCL server, real Windows OCR) |
| `docs/PLAN.md` | Feature list and roadmap |

## License

MIT, see [LICENSE](LICENSE). Third-party libraries are MIT-licensed as well (PDFsharp is pinned to
6.2.4, the last MIT version).
