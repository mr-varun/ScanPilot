using ScanPilot.Cli;
using ScanPilot.Core.Scanning;
using SkiaSharp;

namespace ScanPilot.Core.Tests;

public sealed class CliTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();

    public void Dispose() => _temp.Dispose();

    private Task<int> Run(params string[] args) =>
        CliApp.RunAsync(args, _out, _err, _temp.Paths, includeTestScanner: true, TestContext.Current.CancellationToken);

    private string OutFolder => Path.Combine(_temp.Root, "out");

    [Fact]
    public async Task List_shows_numbered_scanners()
    {
        Assert.Equal(CliApp.Ok, await Run("list"));
        Assert.Contains("ScanPilot Virtual Scanner", _out.ToString());
    }

    [Fact]
    public async Task Scan_with_preset_prints_the_saved_path()
    {
        var code = await Run("scan", "--scanner", "virtual", "--preset", "receipt", "--source", "feeder", "--out", OutFolder);

        Assert.Equal(CliApp.Ok, code);
        var path = _out.ToString().Trim();
        Assert.True(File.Exists(path), path);
        Assert.StartsWith("Receipt_", Path.GetFileName(path));
        Assert.EndsWith(".pdf", path);
        Assert.True(new FileInfo(path).Length <= 300 * 1024); // the Receipt preset's limit
    }

    [Fact]
    public async Task Online_form_photo_from_the_command_line()
    {
        var code = await Run("scan", "--test", "--scanner", "1", "--format", "jpg", "--size", "200x230", "--max-kb", "30", "--name", "Photo_{counter}", "--out", OutFolder);

        Assert.Equal(CliApp.Ok, code);
        var path = _out.ToString().Trim();
        Assert.EndsWith("Photo_001.jpg", path);
        using var image = SKBitmap.Decode(path);
        Assert.Equal((200, 230), (image.Width, image.Height));
        Assert.True(new FileInfo(path).Length <= 30 * 1024);
    }

    [Theory]
    [InlineData("--dpi", "abc")]
    [InlineData("--color", "purple")]
    [InlineData("--size", "200")]
    [InlineData("--bogus")]
    public async Task Wrong_options_explain_themselves(params string[] bad)
    {
        Assert.Equal(CliApp.UsageError, await Run(["scan", .. bad]));
        Assert.Contains("--help", _err.ToString());
    }

    [Fact]
    public async Task Unknown_preset_and_scanner_are_reported()
    {
        Assert.Equal(CliApp.ScanError, await Run("scan", "--preset", "nope"));
        Assert.Contains("scanpilot-cli presets", _err.ToString());

        Assert.Equal(CliApp.ScanError, await Run("scan", "--scanner", "Epson 9999"));
        Assert.Contains("scanpilot-cli list", _err.ToString());
    }

    [Fact]
    public async Task Help_lists_commands()
    {
        Assert.Equal(CliApp.Ok, await Run("--help"));
        Assert.Contains("scanpilot-cli scan", _out.ToString());
    }

    [Fact]
    public void Scanner_can_be_picked_by_number_text_or_last_used()
    {
        ScannerInfo D(string id, string name) => new(id, name, ScannerKind.Wia, ScannerCapabilities.CommonDefaults);
        var devices = new[] { D("a", "Canon LiDE 300"), D("b", "HP LaserJet MFP") };

        Assert.Equal("b", CliApp.PickScanner(devices, "2", null)!.Id);
        Assert.Equal("b", CliApp.PickScanner(devices, "laserjet", null)!.Id);
        Assert.Equal("b", CliApp.PickScanner(devices, null, "b")!.Id);
        Assert.Equal("a", CliApp.PickScanner(devices, null, "gone")!.Id);
        Assert.Null(CliApp.PickScanner(devices, "3", null));
    }
}
