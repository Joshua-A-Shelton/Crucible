using System.Text;
using Crucible.Loop;

namespace Crucible.Render;

/// <summary>
/// The GPU and backend a game runs on, and choosing them (ADR 0172). The
/// launcher picks them before the game starts (<c>--backend</c>, <c>--gpu</c>),
/// falling back when its choice can't start; a game's settings menu shows
/// <see cref="Devices"/> and applies a choice with <see cref="Restart"/>,
/// keeping it in its own saved settings. Main thread only, like the renderer.
/// </summary>
public static unsafe class Graphics
{
    /// <summary>The GPU running; null without a renderer (<c>--no-gpu</c>, tests).</summary>
    public static GpuInfo? Device
    {
        get
        {
            GpuInfo info;
            return Interop.Native.RenderRunningGpu(&info) == Status.Ok ? info : null;
        }
    }

    /// <summary>Why <see cref="Device"/> isn't the GPU asked for; None when it is.</summary>
    public static GraphicsFallback Fallback => Api.GraphicsFallback();

    /// <summary>Whether the GPU running is a software one (WARP): correct, but slow.</summary>
    public static bool IsSoftware => Device is { Type: GpuType.Software };

    /// <summary>The GPUs the running backend lists, in the order it prefers them.</summary>
    public static IReadOnlyList<GpuInfo> Devices
    {
        get
        {
            GpuInfo[] devices = new GpuInfo[Api.ListedGpus([])];
            Api.ListedGpus(devices);
            return devices;
        }
    }

    /// <summary>
    /// Quits, then starts the game again on <paramref name="choice"/>'s
    /// backend and GPU, with the arguments it started with. The choice isn't
    /// kept: a game saves it itself, and restarts with it when it starts on
    /// another. A fallback can still happen on the next start.
    /// </summary>
    public static void Restart(FrameContext context, GraphicsChoice choice)
    {
        GraphicsBackend backend = choice.Backend ?? Device?.Backend
            ?? (OperatingSystem.IsMacOS() ? GraphicsBackend.Metal : GraphicsBackend.D3D12);
        Api.RequestRestart(backend, choice.Gpu ?? "");
        context.QuitRequested = true;
    }

    internal static string NameOf(uint index)
    {
        Span<byte> name = stackalloc byte[256];
        uint length = Api.GpuName(index, name);
        return Encoding.UTF8.GetString(name[..(int)Math.Min(length, (uint)name.Length)]);
    }
}

/// <summary>What <see cref="Graphics.Restart"/> starts on (ADR 0172).</summary>
public sealed class GraphicsChoice
{
    /// <summary>The backend; null for the one running.</summary>
    public GraphicsBackend? Backend;

    /// <summary>
    /// The GPU as <see cref="GpuInfo.Id"/> gives it (or its name); null for
    /// the backend's first.
    /// </summary>
    public string? Gpu;
}

public partial struct GpuInfo
{
    /// <summary>The GPU's name, as its driver gives it.</summary>
    public readonly string Name => Graphics.NameOf(Index);

    /// <summary>
    /// "vendor:device" in hexadecimal, as <c>--gpu</c> and
    /// <see cref="GraphicsChoice.Gpu"/> take it: the same GPU model across
    /// restarts and driver updates.
    /// </summary>
    public readonly string Id => $"{VendorId:x4}:{DeviceId:x4}";
}
