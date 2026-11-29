namespace ScanPilot.Core.Ocr;

/// <summary>One recognized word, with its box in the page image's pixels.</summary>
public sealed record OcrWord(string Text, double X, double Y, double Width, double Height);

public sealed record OcrLine(IReadOnlyList<OcrWord> Words)
{
    public string Text => string.Join(' ', Words.Select(w => w.Text));
}

/// <summary>Text found on one page. <see cref="ImageWidth"/>/<see cref="ImageHeight"/> are the pixel size the boxes refer to.</summary>
public sealed record OcrResult(IReadOnlyList<OcrLine> Lines, int ImageWidth, int ImageHeight, string Language)
{
    public static OcrResult Empty { get; } = new([], 1, 1, "");

    public string Text => string.Join(Environment.NewLine, Lines.Select(l => l.Text));

    public bool IsEmpty => Lines.Count == 0;
}

public interface IOcrService
{
    /// <summary>False when Windows has no OCR language installed.</summary>
    bool IsAvailable { get; }

    /// <summary>The language used, e.g. "English (United States)".</summary>
    string? LanguageName { get; }

    Task<OcrResult> RecognizeAsync(string imagePath, CancellationToken cancellationToken = default);
}
