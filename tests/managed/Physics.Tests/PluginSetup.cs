using System.Reflection;
using System.Runtime.InteropServices;
using Crucible.Ecs;
using Crucible.Physics;

namespace Crucible.Tests.PhysicsPlugin;

// The plugin as a project using it gets it (ADR 0156): its native module
// loaded and started from the editor's Plugins/Physics, its bindings
// pointed at it, and its components registered beside the engine's.
internal static class PluginSetup
{
    private static readonly Lock Gate = new();
    private static bool _done;

    public static void Start()
    {
        lock (Gate)
        {
            if (_done)
            {
                return;
            }
            _done = true;
            Crucible.Scenes.EngineComponents.Register();
            string folder = Environment.GetEnvironmentVariable("CRUCIBLE_OFFICIAL_PLUGINS") ??
                            throw new InvalidOperationException("CRUCIBLE_OFFICIAL_PLUGINS isn't set");
            string library = Path.Combine(folder, "Physics",
                OperatingSystem.IsWindows() ? "Physics.Native.dll" : "Physics.Native.so");
            Assembly runtime = typeof(RigidBody).Assembly;
            NativeLibrary.SetDllImportResolver(runtime,
                (name, _, _) => name == "Physics.Native" ? NativeLibrary.Load(library) : 0);
            Crucible.Api.LoadModule(library);
            if (runtime.GetCustomAttribute<ComponentRegistrationAttribute>() is { } registration)
            {
                ((IComponentRegistration)Activator.CreateInstance(registration.RegistrationType)!).Register();
            }
        }
    }
}
