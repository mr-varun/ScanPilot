using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using ScanPilot.TwainProtocol;

namespace ScanPilot.TwainWorker
{
    /// <summary>
    /// Pretend TWAIN source, enabled with SCANPILOT_TWAIN_FAKE=1. Lets tests (and developers without a
    /// TWAIN scanner) exercise the real process, protocol, cancel and error paths.
    /// Options: SCANPILOT_TWAIN_FAKE_PAGES (feeder pages, default 3), SCANPILOT_TWAIN_FAKE_DELAY_MS
    /// (per page, default 50), SCANPILOT_TWAIN_FAKE_ERROR (condition code to fail with), SCANPILOT_TWAIN_FAKE_CRASH=1.
    /// </summary>
    internal sealed class FakeTwainHost : IHost
    {
        public const string SourceName = "ScanPilot Fake TWAIN";

        private readonly MessageWriter _out;

        public FakeTwainHost(MessageWriter output) => _out = output;

        public bool Run(TwainRequest request, CancellationToken cancel)
        {
            if (Environment.GetEnvironmentVariable("SCANPILOT_TWAIN_FAKE_CRASH") == "1")
            {
                Environment.FailFast("Simulated driver crash");
            }

            switch (request.Command)
            {
                case TwainRequest.List:
                    _out.Write(new TwainMessage { Type = TwainMessage.Source, Name = SourceName, Manufacturer = "ScanPilot", ProductFamily = "Test" });
                    _out.Write(new TwainMessage { Type = TwainMessage.Source, Name = "WIA-Some Scanner", Manufacturer = "Microsoft", ProductFamily = "WIA bridge" });
                    return true;

                case TwainRequest.Caps:
                    _out.Write(new TwainMessage
                    {
                        Type = TwainMessage.Capabilities,
                        Resolutions = new List<int> { 100, 150, 200, 300, 600 },
                        ColorModes = new List<string> { "Color", "Grayscale", "BlackWhite" },
                        Flatbed = true,
                        Feeder = true,
                        Duplex = true,
                    });
                    return true;

                case TwainRequest.Scan:
                    return Scan(request, cancel);

                default:
                    _out.Error("Unknown command '" + request.Command + "'.", null);
                    return false;
            }
        }

        private bool Scan(TwainRequest request, CancellationToken cancel)
        {
            var error = Environment.GetEnvironmentVariable("SCANPILOT_TWAIN_FAKE_ERROR");
            if (!string.IsNullOrEmpty(error))
            {
                _out.Error("Simulated TWAIN error: " + error, error);
                return false;
            }

            var feederPages = int.TryParse(Environment.GetEnvironmentVariable("SCANPILOT_TWAIN_FAKE_PAGES"), out var n) ? n : 3;
            var delay = int.TryParse(Environment.GetEnvironmentVariable("SCANPILOT_TWAIN_FAKE_DELAY_MS"), out var d) ? d : 50;
            var duplex = request.PaperSource == "FeederDuplex";
            var pages = request.PaperSource == "Flatbed" ? 1 : feederPages * (duplex ? 2 : 1);

            Directory.CreateDirectory(request.OutputFolder);
            for (var i = 1; i <= pages; i++)
            {
                if (cancel.WaitHandle.WaitOne(delay))
                {
                    _out.Log("Cancelled after " + (i - 1) + " page(s)");
                    return true;
                }

                // A small A4-shaped page at the requested DPI / 4 to keep tests fast.
                var width = Math.Max(50, (int)(8.27 * request.Dpi / 4));
                var height = Math.Max(70, (int)(11.69 * request.Dpi / 4));
                var path = Path.Combine(request.OutputFolder, "twain_fake_" + i.ToString("D4") + ".bmp");
                using (var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb))
                using (var g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.White);
                    g.DrawString("Fake TWAIN page " + i, SystemFonts.DefaultFont, Brushes.Black, 10, 10);
                    g.FillRectangle(Brushes.SteelBlue, 10, 40, width - 20, 6);
                    bitmap.SetResolution(request.Dpi, request.Dpi);
                    bitmap.Save(path, ImageFormat.Bmp);
                }

                _out.Write(new TwainMessage
                {
                    Type = TwainMessage.Page,
                    Path = path,
                    Index = i,
                    Width = width,
                    Height = height,
                    Dpi = request.Dpi,
                    BackSide = duplex && i % 2 == 0,
                });
            }

            return true;
        }
    }
}
