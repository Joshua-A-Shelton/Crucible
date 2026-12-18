using System.Reflection;
using System.Runtime.InteropServices;
using Crucible.Ecs;
using Crucible.Physics;

namespace Crucible.Tests.PhysicsPlugin;

// The plugins as a project using them gets them (ADR 0156): Physics and
// CharacterController, each one's native module loaded and started from the
// editor's Plugins/<Name>, its bindings pointed at it, and its components
// registered beside the engine's.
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
            // Each after the plugins it uses, as the editor loads them.
            Load(folder, "Physics", typeof(RigidBody).Assembly);
            Load(folder, "CharacterController", typeof(CharacterController).Assembly);
        }
    }

    private static void Load(string folder, string plugin, Assembly runtime)
    {
        string library = Path.Combine(folder, plugin,
            OperatingSystem.IsWindows() ? $"{plugin}.Native.dll"
            : OperatingSystem.IsMacOS() ? $"{plugin}.Native.dylib"
            : $"{plugin}.Native.so");
        NativeLibrary.SetDllImportResolver(runtime,
            (name, _, _) => name == $"{plugin}.Native" ? NativeLibrary.Load(library) : 0);
        Crucible.Api.LoadModule(library);
        if (runtime.GetCustomAttribute<ComponentRegistrationAttribute>() is { } registration)
        {
            ((IComponentRegistration)Activator.CreateInstance(registration.RegistrationType)!).Register();
        }
    }
}
