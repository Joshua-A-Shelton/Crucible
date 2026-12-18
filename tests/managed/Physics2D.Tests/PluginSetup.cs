using System.Reflection;
using System.Runtime.InteropServices;
using Crucible.Ecs;
using Crucible.Physics2D;

namespace Crucible.Tests.Physics2DPlugin;

// The plugins as a project using them gets them (ADR 0156, 0159): Physics2D
// and CharacterController2D, each one's native module loaded and started from the editor's Plugins/<Name>, its
// bindings pointed at it, and its components registered beside the engine's.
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
            Load(folder, "Physics2D", typeof(RigidBody2D).Assembly);
            Load(folder, "CharacterController2D", typeof(CharacterController2D).Assembly);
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
