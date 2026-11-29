using System.Net;
using System.Net.Sockets;
using System.Xml.Linq;
using SkiaSharp;

namespace ScanPilot.Core.Tests;

/// <summary>A tiny eSCL scanner over real HTTP on localhost, for driver tests.</summary>
public sealed class FakeEsclServer : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _stop = new();
    private int _remainingPages;

    public FakeEsclServer(int feederPages = 3, bool busy = false)
    {
        FeederPages = feederPages;
        Busy = busy;
        Port = FreePort();
        _listener.Prefixes.Add($"http://localhost:{Port}/");
        _listener.Start();
        _ = Task.Run(LoopAsync);
    }

    public int Port { get; }

    public int FeederPages { get; }

    public bool Busy { get; }

    public Uri BaseUri => new($"http://localhost:{Port}/eSCL/");

    /// <summary>The last ScanSettings XML the client posted.</summary>
    public XDocument? LastSettings { get; private set; }

    public int DeletedJobs { get; private set; }

    public const string Capabilities = """
        <?xml version="1.0" encoding="UTF-8"?>
        <scan:ScannerCapabilities xmlns:scan="http://schemas.hp.com/imaging/escl/2011/05/03" xmlns:pwg="http://www.pwg.org/schemas/2010/12/sm">
          <pwg:Version>2.63</pwg:Version>
          <pwg:MakeAndModel>HP OfficeJet Fake 9000</pwg:MakeAndModel>
          <scan:Platen>
            <scan:PlatenInputCaps>
              <scan:MaxWidth>2550</scan:MaxWidth>
              <scan:MaxHeight>3508</scan:MaxHeight>
              <scan:SettingProfiles><scan:SettingProfile>
                <scan:ColorModes><scan:ColorMode>RGB24</scan:ColorMode><scan:ColorMode>Grayscale8</scan:ColorMode></scan:ColorModes>
                <scan:SupportedResolutions><scan:DiscreteResolutions>
                  <scan:DiscreteResolution><scan:XResolution>100</scan:XResolution><scan:YResolution>100</scan:YResolution></scan:DiscreteResolution>
                  <scan:DiscreteResolution><scan:XResolution>300</scan:XResolution><scan:YResolution>300</scan:YResolution></scan:DiscreteResolution>
                  <scan:DiscreteResolution><scan:XResolution>600</scan:XResolution><scan:YResolution>600</scan:YResolution></scan:DiscreteResolution>
                </scan:DiscreteResolutions></scan:SupportedResolutions>
              </scan:SettingProfile></scan:SettingProfiles>
            </scan:PlatenInputCaps>
          </scan:Platen>
          <scan:Adf>
            <scan:AdfSimplexInputCaps><scan:MaxWidth>2550</scan:MaxWidth><scan:MaxHeight>4200</scan:MaxHeight></scan:AdfSimplexInputCaps>
            <scan:AdfDuplexInputCaps><scan:MaxWidth>2550</scan:MaxWidth><scan:MaxHeight>4200</scan:MaxHeight></scan:AdfDuplexInputCaps>
          </scan:Adf>
        </scan:ScannerCapabilities>
        """;

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _listener.Close();
    }

    private async Task LoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception) when (_stop.IsCancellationRequested)
            {
                return;
            }
            catch (HttpListenerException)
            {
                return;
            }

            try
            {
                await HandleAsync(context);
            }
            finally
            {
                context.Response.Close();
            }
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        var path = context.Request.Url!.AbsolutePath;
        var response = context.Response;

        if (path == "/eSCL/ScannerCapabilities" && context.Request.HttpMethod == "GET")
        {
            await WriteAsync(response, "text/xml", System.Text.Encoding.UTF8.GetBytes(Capabilities));
            return;
        }

        if (path == "/eSCL/ScanJobs" && context.Request.HttpMethod == "POST")
        {
            if (Busy)
            {
                response.StatusCode = 503;
                return;
            }

            using var reader = new StreamReader(context.Request.InputStream);
            LastSettings = XDocument.Parse(await reader.ReadToEndAsync());
            var feeder = LastSettings.Descendants().First(e => e.Name.LocalName == "InputSource").Value == "Feeder";
            var duplex = LastSettings.Descendants().FirstOrDefault(e => e.Name.LocalName == "Duplex")?.Value == "true";
            _remainingPages = feeder ? FeederPages * (duplex ? 2 : 1) : 1;
            response.StatusCode = 201;
            response.Headers["Location"] = $"http://localhost:{Port}/eSCL/ScanJobs/42";
            return;
        }

        if (path == "/eSCL/ScanJobs/42/NextDocument" && context.Request.HttpMethod == "GET")
        {
            if (_remainingPages <= 0)
            {
                response.StatusCode = 404;
                return;
            }

            _remainingPages--;
            await WriteAsync(response, "image/jpeg", MakeJpeg());
            return;
        }

        if (path == "/eSCL/ScanJobs/42" && context.Request.HttpMethod == "DELETE")
        {
            DeletedJobs++;
            return;
        }

        response.StatusCode = 404;
    }

    private static async Task WriteAsync(HttpListenerResponse response, string type, byte[] body)
    {
        response.ContentType = type;
        response.ContentLength64 = body.Length;
        await response.OutputStream.WriteAsync(body);
    }

    private static byte[] MakeJpeg()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(255, 350, SKColorType.Rgba8888, SKAlphaType.Opaque));
        bitmap.Erase(new SKColor(240, 240, 235));
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 85);
        return data.ToArray();
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
