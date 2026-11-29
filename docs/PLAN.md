# ScanPilot: plan

Free, open-source (MIT) document and photo scanner for Windows 10 (1809+) and Windows 11.
Goal: **replace the "scan through Photoshop 7.0" workflow** with one tool that scans, cleans up, edits, controls file size and exports.

## Tech stack

- .NET 10 LTS, WinUI 3 (Windows App SDK), CommunityToolkit.Mvvm, Microsoft.Extensions.Hosting, Serilog
- Scanning: WIA 2.0, TWAIN (NTwain, with a 32-bit helper process for old drivers), eSCL/AirScan, WinRT ImageScanner
- Imaging: OpenCvSharp4 + SkiaSharp · OCR: Windows.Media.Ocr + Tesseract 5 · PDF: PDFsharp + PDFium
- Storage: SQLite + FTS5 · Packaging: Velopack installer + MSIX
- License rule: no AGPL (iText) or paid-for-commercial libraries (ImageSharp)

## Features

### Scanning
- Auto-detect USB and network scanners (WIA, TWAIN incl. 32-bit drivers, eSCL/AirScan)
- One-click presets: Document, Color document, Photo, Receipt, ID card, and custom ones
- Flatbed, feeder (ADF), duplex, manual duplex (scan fronts, flip, scan backs, auto-merge)
- Resolution, color mode, page size, brightness and contrast
- Live thumbnails while scanning
- Phone as scanner (QR code → phone browser → PC over Wi-Fi)
- Scanner button, global hotkey and tray quick-scan

### Auto-enhance
- Auto-crop, deskew, perspective correction
- Background whitening, shadow removal, sharpen, despeckle
- Blank page removal, auto-rotate (OCR orientation)
- Split several photos on the glass into separate files

### Image editing (Photoshop replacement)
- Rotate, crop, delete, reorder, undo/redo
- Crop to fixed sizes and **resize to exact cm / inch / px / DPI**
- Levels, curves, brightness/contrast, hue/saturation, sharpen
- **Passport/ID photo maker**: 3.5×4.5 cm crop, many copies on a 4×6 or A4 sheet
- **Signature scan**: crop, clean to pure B&W, export under a size limit
- Annotations, signatures, true redaction
- Print layouts: fit to page, N copies per sheet

### File size control
- Size modes: Original / High / Balanced / Small / **Target size**
- "Save under X KB": quality, DPI and compression adjusted automatically until it fits
- Live size estimate before saving
- JPEG quality slider and DPI downscale on export
- Mixed compression: B&W CCITT G4 for text pages, JPEG for photos
- Compress existing PDFs and images
- Size rule stored per preset (already in the data model: `FileSizeRule`)

### OCR, export and PDF tools
- Searchable PDF, copy text, export to DOCX
- PDF, PDF/A, multi-page TIFF, JPG, PNG
- Merge, split, compress, password-protect, import PDFs and images
- Smart file names: `{date}`, `{counter}`, `{barcode}`, `{ocr:...}`
- Split batches by blank page or barcode separator sheet
- Send to email, printer, OneDrive, Google Drive, Dropbox, network folder

### Library and automation
- Library with tags, folders and full-text search inside scans
- Watch folder / hot folder, command line (`scanpilot scan --preset invoice`)
- Preset import/export

### App experience
- Fluent design, Mica, dark/light, works on Windows 10 and 11
- 3-step first-run setup, drag and drop, keyboard shortcuts
- Clear error messages with a fix, detailed log files
- English and Hindi
- Offline and private: no telemetry

## Milestones

| # | Milestone | Deliverable | Status |
|---|---|---|---|
| M0 | Foundation | Solution, DI, logging, settings, presets, virtual scanner, app shell, tests, CI | ✅ Done |
| M1 | First real scan + save | WIA driver, editor (crop with passport/signature shapes, rotate, undo), Save dialog: PDF/JPG/PNG, "under X KB", exact pixel size, DPI in file | ✅ Done (WIA needs real-hardware test) |
| M2 | TWAIN | 32-bit + 64-bit TWAIN helper processes (.NET Framework 4.7.2, no install needed), driver-window option, crash isolation | ✅ Done (needs real-hardware test) |
| M3 | MVP | Preview + multi-area scan (auto-detect), passport photo print sheets, custom presets, eSCL network scanners (auto + by IP) | ✅ Done |
| M4 | Enhance + edit | Straighten (auto-deskew), auto-crop, Adjust panel with live preview (brightness, contrast, color, sharpen, gray, B&W, whiten paper, Auto), blank-page removal, OCR copy text + searchable PDF (Windows OCR) | ✅ Done |
| M5 | Power features | Library with full-text search inside scans, phone as scanner (QR + local upload page), import PDF/images/TIFF (merge PDFs), command line `scanpilot` | ✅ Done |
| M6 | Release | Self-contained installer + portable zip with auto-update (Velopack, GitHub Releases), app icon, release workflow on version tags, README user guide | ✅ Done |

TWAIN moved ahead of the MVP because today's workflow uses Photoshop 7.0 (File → Import → TWAIN),
so the scanner most likely ships a 32-bit TWAIN driver.

## Architecture notes

- Every backend implements `IScannerDriver`; `ScannerService` aggregates them and skips a driver that fails discovery.
- Pages are written to a per-session folder (`%LocalAppData%\ScanPilot\Sessions`) as they arrive, never kept in RAM.
  Stale sessions are cleaned on start-up.
- TWAIN runs out-of-process (x86 helper over named pipes): a crashing driver cannot take the app down.
- The virtual scanner allows UI and pipeline work without hardware.
