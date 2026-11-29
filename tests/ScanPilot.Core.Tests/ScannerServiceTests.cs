using Microsoft.Extensions.Logging.Abstractions;
using ScanPilot.Core.Scanning;
using ScanPilot.Drivers.Virtual;

namespace ScanPilot.Core.Tests;

public sealed class ScannerServiceTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task A_failing_driver_does_not_break_discovery()
    {
        var service = Create(new ThrowingDriver(), new VirtualScannerDriver());

        var devices = await service.DiscoverAsync(TestContext.Current.CancellationToken);

        Assert.Equal(VirtualScannerDriver.DeviceId, Assert.Single(devices).Id);
    }

    [Fact]
    public async Task Real_devices_are_listed_before_the_virtual_one()
    {
        var real = new ScannerInfo("wia:1", "Canon LiDE", ScannerKind.Wia, VirtualScannerDriver.Device.Capabilities);
        var service = Create(new VirtualScannerDriver(), new FixedDriver(ScannerKind.Wia, real));

        var devices = await service.DiscoverAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["wia:1", VirtualScannerDriver.DeviceId], devices.Select(d => d.Id));
    }

    [Fact]
    public async Task Failing_capability_probe_falls_back_to_discovery_capabilities()
    {
        var service = Create(new ThrowingDriver());
        var device = VirtualScannerDriver.Device with { Kind = ScannerKind.Wia };

        var caps = await service.GetCapabilitiesAsync(device, TestContext.Current.CancellationToken);

        Assert.Same(device.Capabilities, caps);
    }

    [Fact]
    public async Task Scanning_with_no_matching_driver_throws_friendly_error()
    {
        var service = Create(new VirtualScannerDriver());
        var twainDevice = VirtualScannerDriver.Device with { Kind = ScannerKind.Twain };
        var session = _temp.CreateSessionStore().CreateSession();

        await Assert.ThrowsAsync<ScannerException>(async () =>
        {
            await foreach (var _ in service.ScanAsync(twainDevice, new ScanSettings(), session, TestContext.Current.CancellationToken))
            {
            }
        });
    }

    private static ScannerService Create(params IScannerDriver[] drivers) =>
        new(drivers, NullLogger<ScannerService>.Instance);

    private sealed class ThrowingDriver : IScannerDriver
    {
        public ScannerKind Kind => ScannerKind.Wia;

        public Task<IReadOnlyList<ScannerInfo>> DiscoverAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("driver exploded");

        public Task<ScannerCapabilities> GetCapabilitiesAsync(ScannerInfo s, CancellationToken c = default) =>
            throw new InvalidOperationException("caps exploded");

        public IAsyncEnumerable<ScannedPage> ScanAsync(ScannerInfo s, ScanSettings o, ScanSession x, CancellationToken c = default) =>
            throw new NotSupportedException();
    }

    private sealed class FixedDriver(ScannerKind kind, ScannerInfo device) : IScannerDriver
    {
        public ScannerKind Kind => kind;

        public Task<IReadOnlyList<ScannerInfo>> DiscoverAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ScannerInfo>>([device]);

        public Task<ScannerCapabilities> GetCapabilitiesAsync(ScannerInfo s, CancellationToken c = default) =>
            Task.FromResult(device.Capabilities);

        public IAsyncEnumerable<ScannedPage> ScanAsync(ScannerInfo s, ScanSettings o, ScanSession x, CancellationToken c = default) =>
            throw new NotSupportedException();
    }
}
