using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Crucible.Assets;
using Crucible.Binary;
using Crucible.Serialization;

namespace Crucible.Physics.Editor;

/// <summary>Collision data cooked into a model for Mesh and Convex colliders (ADR 0086).</summary>
public enum CollisionImport
{
    None,
    Mesh,   // each mesh's triangles: level geometry, static bodies
    Convex, // each mesh's convex hull: props, anything that moves
}

/// <summary>A model's settings for the Physics plugin, under its sidecar's Extensions.Physics (ADR 0156).</summary>
[Serialized]
public partial class CollisionImportSettings
{
    /// <summary>
    /// Collision data generated for Mesh or Convex colliders as the model is
    /// imported (ADR 0086): Mesh for level geometry (static bodies), Convex
    /// for props and anything that moves. Shown as "Generate Collision" (ADR
    /// 0087); the key stays Collision.
    /// </summary>
    [Label("Generate Collision")]
    [Tooltip("Collision data to generate for Mesh or Convex colliders: Mesh for level geometry, Convex for anything that moves")]
    public CollisionImport Collision = CollisionImport.None;

    /// <summary>The most vertices a convex hull keeps (4 to 128).</summary>
    public int MaxHullVertices = 32;
}

/// <summary>
/// Generate Collision (ADR 0086, 0156): each mesh's first level cooked by
/// Box3D as the model is imported, a triangle mesh (COLM) or a convex hull
/// (COLH), sections of the model's .crmesh: a CollisionEntry per mesh, then
/// each mesh's data, 16-byte aligned (crucible/MeshFile.h).
/// </summary>
public sealed class CollisionExtension : MeshImportExtension<CollisionImportSettings>
{
    internal const string ExtensionName = "Physics";

    public override string Name => ExtensionName;

    // 1: as the model importer's version 7 wrote them; moving the Box3D pin
    // to a changed data format bumps it.
    public override int Version => 1;

    public override void Import(ImportContext context, CollisionImportSettings settings, MeshImportInput input,
        ImportedFileWriter output)
    {
        if (settings.Collision == CollisionImport.None)
        {
            return;
        }
        FindNative();
        bool hull = settings.Collision == CollisionImport.Convex;
        uint maxVertices = (uint)Math.Clamp(settings.MaxHullVertices, 4, 128);
        int entrySize = Marshal.SizeOf<CollisionEntry>();
        List<byte> section = [.. new byte[input.Meshes.Count * entrySize]];
        for (int m = 0; m < input.Meshes.Count; ++m)
        {
            MeshTriangles mesh = input.Meshes[m];
            uint size = Api.CookCollision(mesh.Positions, mesh.Indices, hull, maxVertices);
            CollisionEntry entry = default;
            if (size > 0)
            {
                while (section.Count % 16 != 0)
                {
                    section.Add(0);
                }
                byte[] cooked = new byte[size];
                Api.CopyCooked(cooked);
                entry = new CollisionEntry { Offset = (uint)section.Count, Size = size };
                section.AddRange(cooked);
            }
            else if (mesh.Positions.Length > 0)
            {
                context.Warn($"mesh {m}: no collision {(hull ? "hull (it needs four points not all in a plane)" : "mesh")} could be made from it");
            }
            byte[] bytes = new byte[entrySize];
            MemoryMarshal.Write(bytes, in entry);
            for (int i = 0; i < entrySize; ++i)
            {
                section[m * entrySize + i] = bytes[i];
            }
        }
        output.Add(Tag.Of(hull ? "COLH" : "COLM"), 1, [.. section]);
    }

    private static int _finding;

    // Cooking may come before the editor loads the plugin's module (a
    // project opening, the no-GPU build's own process): its library is then
    // found in the editor's Plugins/Physics. Cooking needs it loaded, not
    // started.
    private static void FindNative()
    {
        if (Interlocked.Exchange(ref _finding, 1) != 0 ||
            AssemblyLoadContext.GetLoadContext(typeof(Api).Assembly) is not { } context)
        {
            return;
        }
        context.ResolvingUnmanagedDll += (assembly, library) =>
        {
            if (library != "Physics.Native" || assembly != typeof(Api).Assembly || OfficialPlugins.Folder is not { } folder)
            {
                return 0;
            }
            string file = OperatingSystem.IsWindows() ? "Physics.Native.dll"
                : OperatingSystem.IsMacOS() ? "Physics.Native.dylib" : "Physics.Native.so";
            return NativeLibrary.TryLoad(Path.Combine(folder, ExtensionName, file), out nint handle) ? handle : 0;
        };
    }
}
