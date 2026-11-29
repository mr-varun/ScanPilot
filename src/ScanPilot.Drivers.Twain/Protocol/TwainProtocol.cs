// Shared between the app (net10.0) and the TWAIN helper process (net472): keep it plain C# 7-compatible.
using System.Collections.Generic;

namespace ScanPilot.TwainProtocol
{
    /// <summary>
    /// The single request the app sends to the helper, as one JSON line on stdin.
    /// After that the app may send the line "cancel".
    /// </summary>
    public sealed class TwainRequest
    {
        public const string List = "list";
        public const string Caps = "caps";
        public const string Scan = "scan";
        public const string CancelLine = "cancel";

        public string Command { get; set; } = List;

        public string? SourceName { get; set; }

        public int Dpi { get; set; } = 300;

        /// <summary>Color, Grayscale or BlackWhite.</summary>
        public string ColorMode { get; set; } = "Grayscale";

        /// <summary>Flatbed, Feeder or FeederDuplex.</summary>
        public string PaperSource { get; set; } = "Flatbed";

        /// <summary>A4, A5, Letter or Legal; anything else = scanner default.</summary>
        public string? PageSize { get; set; }

        public int Brightness { get; set; }

        public int Contrast { get; set; }

        /// <summary>Show the scanner maker's own settings window (like Photoshop's File → Import).</summary>
        public bool ShowDriverUi { get; set; }

        /// <summary>Folder where the helper writes page bitmaps.</summary>
        public string OutputFolder { get; set; } = "";
    }

    /// <summary>One JSON line the helper writes to stdout.</summary>
    public sealed class TwainMessage
    {
        public const string Source = "source";
        public const string Capabilities = "caps";
        public const string Page = "page";
        public const string Log = "log";
        public const string Error = "error";
        public const string Done = "done";

        public string Type { get; set; } = "";

        // source
        public string? Name { get; set; }

        public string? Manufacturer { get; set; }

        public string? ProductFamily { get; set; }

        // caps
        public List<int>? Resolutions { get; set; }

        public List<string>? ColorModes { get; set; }

        public bool Flatbed { get; set; }

        public bool Feeder { get; set; }

        public bool Duplex { get; set; }

        // page
        public string? Path { get; set; }

        public int Width { get; set; }

        public int Height { get; set; }

        public int Dpi { get; set; }

        public int Index { get; set; }

        public bool BackSide { get; set; }

        // log / error
        public string? Message { get; set; }

        /// <summary>TWAIN condition code name (e.g. PaperJam) when known.</summary>
        public string? Code { get; set; }
    }
}
