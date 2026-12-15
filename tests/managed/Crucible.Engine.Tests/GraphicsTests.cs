using Crucible.Render;

namespace Crucible.Tests;

// The GPU choice's C# side (ADR 0172) without a renderer, as a game's tests
// see it; with one, the editor's GraphicsChecks and the native tests cover it.
public class GraphicsTests
{
    [Test]
    public async Task WithoutARendererNoGpuIsRunningOrListed()
    {
        await Assert.That(Graphics.Device).IsNull();
        await Assert.That(Graphics.IsSoftware).IsFalse();
        await Assert.That(Graphics.Fallback).IsEqualTo(GraphicsFallback.None);
        await Assert.That(Graphics.Devices.Count).IsEqualTo(0);
    }

    [Test]
    public async Task AGpuIdIsItsVendorAndDeviceInHexadecimal()
    {
        GpuInfo gpu = new() { VendorId = 0x10de, DeviceId = 0x1f07 };
        await Assert.That(gpu.Id).IsEqualTo("10de:1f07");
        await Assert.That(new GpuInfo { VendorId = 0x1002, DeviceId = 0x744c }.Id).IsEqualTo("1002:744c");
    }
}
