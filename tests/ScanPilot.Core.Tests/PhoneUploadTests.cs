using System.Net;
using System.Net.Http.Headers;
using ScanPilot.Import;

namespace ScanPilot.Core.Tests;

public sealed class PhoneUploadTests : IAsyncLifetime
{
    private readonly TempFolder _temp = new();
    private readonly HttpClient _http = new();
    private PhoneUploadServer _server = null!;

    public ValueTask InitializeAsync()
    {
        _server = new PhoneUploadServer(Path.Combine(_temp.Root, "inbox"), IPAddress.Loopback);
        _server.Start();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _server.DisposeAsync();
        _http.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public async Task Phone_page_is_served_only_with_the_secret_link()
    {
        var page = await _http.GetAsync(_server.Url, TestContext.Current.CancellationToken);
        var guess = await _http.GetAsync(new Uri($"http://127.0.0.1:{_server.Port}/"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("Take a photo", await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.NotFound, guess.StatusCode);
    }

    [Fact]
    public async Task Uploaded_photo_arrives_complete_and_is_announced()
    {
        var received = new TaskCompletionSource<string>();
        _server.FileReceived += (_, path) => received.TrySetResult(path);
        var photo = new byte[3 * 1024 * 1024];
        Random.Shared.NextBytes(photo);
        photo[0] = 0xFF;
        photo[1] = 0xD8;

        using var content = new ByteArrayContent(photo);
        content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        var response = await _http.PostAsync(new Uri(_server.Url, "upload?name=IMG_0001.jpg"), content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var path = await received.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.EndsWith(".jpg", path);
        Assert.Equal(photo, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(1, _server.Received);
    }

    [Fact]
    public async Task Other_file_types_are_refused()
    {
        using var content = new StringContent("<script>");
        content.Headers.ContentType = new MediaTypeHeaderValue("text/html");

        var response = await _http.PostAsync(new Uri(_server.Url, "upload"), content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Empty(Directory.GetFiles(Path.Combine(_temp.Root, "inbox")));
    }

    [Theory]
    [InlineData("image/jpeg", ".jpg")]
    [InlineData("image/png; charset=binary", ".png")]
    [InlineData("application/pdf", ".pdf")]
    [InlineData("application/x-msdownload", null)]
    public void Content_types_map_to_extensions(string type, string? ext) =>
        Assert.Equal(ext, PhoneUploadServer.ExtensionFor(type));
}
