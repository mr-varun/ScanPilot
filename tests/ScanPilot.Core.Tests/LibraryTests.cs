using Microsoft.Extensions.Logging.Abstractions;
using ScanPilot.Library;

namespace ScanPilot.Core.Tests;

public sealed class LibraryTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly LibraryService _library;

    public LibraryTests()
    {
        _library = new LibraryService(Path.Combine(_temp.Root, "library.db"), NullLogger<LibraryService>.Instance);
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Finds_documents_by_words_inside_the_scan()
    {
        var invoice = await AddFileAsync("Scan_2026-11-29_001.pdf", "TAX INVOICE No. 4821 Sharma Traders Total 1,250.00");
        await AddFileAsync("Scan_2026-11-29_002.pdf", "Aadhaar Government of India");

        var hits = await _library.SearchAsync("sharma 4821", ct: TestContext.Current.CancellationToken);

        Assert.Equal(invoice, Assert.Single(hits).Path);
    }

    [Fact]
    public async Task Prefix_and_file_name_search()
    {
        var path = await AddFileAsync("Receipt_Petrol_Pump.jpg", null);

        Assert.Single(await _library.SearchAsync("petr", ct: TestContext.Current.CancellationToken));
        Assert.Single(await _library.SearchAsync("RECEIPT", ct: TestContext.Current.CancellationToken));
        Assert.Empty(await _library.SearchAsync("invoice", ct: TestContext.Current.CancellationToken));
        Assert.Equal("JPG", (await _library.SearchAsync(null, ct: TestContext.Current.CancellationToken))[0].Format);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task Text_added_later_becomes_searchable()
    {
        await AddFileAsync("Scan_1.pdf", null);
        var id = (await _library.SearchAsync(null, ct: TestContext.Current.CancellationToken))[0].Id;
        Assert.Empty(await _library.SearchAsync("electricity", ct: TestContext.Current.CancellationToken));

        await _library.SetTextAsync(id, "Electricity bill November", TestContext.Current.CancellationToken);

        Assert.Single(await _library.SearchAsync("electricity", ct: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Newest_first_remove_and_resave_replaces()
    {
        var first = await AddFileAsync("A.pdf", "alpha");
        await Task.Delay(20, TestContext.Current.CancellationToken);
        await AddFileAsync("B.pdf", "beta");
        await _library.AddAsync(first, 3, null, "alpha again", TestContext.Current.CancellationToken); // saved again over A.pdf

        var all = await _library.SearchAsync(null, ct: TestContext.Current.CancellationToken);
        Assert.Equal(["A", "B"], all.Select(e => e.Title));
        Assert.Equal(3, all[0].Pages);

        await _library.RemoveAsync(all[0].Id, TestContext.Current.CancellationToken);
        Assert.Equal(["B"], (await _library.SearchAsync(null, ct: TestContext.Current.CancellationToken)).Select(e => e.Title));
        Assert.Empty(await _library.SearchAsync("alpha", ct: TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("inv 48", "\"inv\"* \"48\"*")]
    [InlineData("  \"drop\" OR (x) ", "\"drop\"* \"OR\"* \"x\"*")]
    [InlineData("", null)]
    [InlineData("***", null)]
    public void User_text_becomes_a_safe_query(string input, string? expected) =>
        Assert.Equal(expected, LibraryService.ToFtsQuery(input));

    private async Task<string> AddFileAsync(string name, string? text)
    {
        var path = Path.Combine(_temp.Root, name);
        await File.WriteAllTextAsync(path, "x", TestContext.Current.CancellationToken);
        await _library.AddAsync(path, 1, null, text, TestContext.Current.CancellationToken);
        return Path.GetFullPath(path);
    }
}
