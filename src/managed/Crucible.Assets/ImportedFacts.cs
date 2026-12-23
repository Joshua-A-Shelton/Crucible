using System.Numerics;
using System.Runtime.InteropServices;
using Crucible.Assets.Importers;
using Crucible.Binary;

namespace Crucible.Assets;

// What an imported file says about its asset (ADR 0182), for editor code to
// ask the database: read from the file's small sections, never its pixels,
// samples, or vertices. Each is null where the kind of asset has none.
internal sealed record ImportedFacts(float? Length, (Vector3 Min, Vector3 Max)? Bounds, (int Width, int Height)? PixelSize)
{
    public static readonly ImportedFacts None = new(null, null, null);

    public static bool Has(string kind) =>
        kind is MeshImporter.ClipExtension or TextureImporter.ClipExtension or SoundImporter.FileExtension
            or MeshImporter.FileExtension or TextureImporter.FileExtension;

    public static ImportedFacts Read(string path, string kind)
    {
        try
        {
            switch (kind)
            {
                case MeshImporter.ClipExtension:
                    {
                        using ImportedFile file = ImportedFile.Open(path, MeshImporter.ClipKind, MeshImporter.ClipVersion);
                        return None with { Length = Info<ClipInfo>(file)?.Duration };
                    }
                case TextureImporter.ClipExtension:
                    {
                        using ImportedFile file = ImportedFile.Open(path, TextureImporter.ClipKind, TextureImporter.ClipVersion);
                        return None with { Length = Info<SpriteClipInfo>(file)?.Duration };
                    }
                case SoundImporter.FileExtension:
                    {
                        using ImportedFile file = ImportedFile.Open(path, SoundImporter.Kind, SoundImporter.KindVersion);
                        return Info<SoundInfo>(file) is { SampleRate: > 0 } sound
                            ? None with { Length = (float)((double)sound.FrameCount / sound.SampleRate) }
                            : None;
                    }
                case TextureImporter.FileExtension:
                    {
                        using ImportedFile file = ImportedFile.Open(path, TextureImporter.Kind, TextureImporter.KindVersion);
                        return Info<TextureInfo>(file) is { } texture
                            ? None with { PixelSize = ((int)texture.Width, (int)texture.Height) }
                            : None;
                    }
                case MeshImporter.FileExtension:
                    {
                        using ImportedFile file = ImportedFile.Open(path, MeshImporter.Kind, MeshImporter.KindVersion);
                        return None with { Bounds = ModelBounds(file) };
                    }
                default:
                    return None;
            }
        }
        catch (CrucibleException)
        {
            return None; // unreadable: nothing known
        }
    }

    private static T? Info<T>(ImportedFile file) where T : unmanaged
    {
        ReadOnlySpan<T> info = Section<T>(file, "INFO");
        return info.IsEmpty ? null : info[0];
    }

    private static ReadOnlySpan<T> Section<T>(ImportedFile file, string tag) where T : unmanaged
    {
        int index = file.Find(Tag.Of(tag));
        return index < 0 ? [] : MemoryMarshal.Cast<byte, T>(file.Read(index));
    }

    // Each mesh's own bounds where the model's nodes place it, as its prefab
    // does (ADR 0045, 0078): the bones and what hangs below them aren't
    // there, and a skinned mesh is in the model's space already, in its bind
    // pose. A turned mesh's box is around its box, so it may be looser.
    private static (Vector3, Vector3)? ModelBounds(ImportedFile file)
    {
        ReadOnlySpan<MeshEntry> meshes = Section<MeshEntry>(file, "MSHS");
        ReadOnlySpan<MeshNode> nodes = Section<MeshNode>(file, "NODE");
        HashSet<int> bones = [];
        foreach (BoneEntry bone in Section<BoneEntry>(file, "BONE"))
        {
            bones.Add(bone.Node);
        }
        Vector3 min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);
        for (int index = 0; index < nodes.Length; ++index)
        {
            MeshNode node = nodes[index];
            if (node.Mesh < 0 || node.Mesh >= meshes.Length || meshes[node.Mesh].VertexCount == 0)
            {
                continue;
            }
            MeshEntry mesh = meshes[node.Mesh];
            if (Placed(index, nodes, bones) is not { } placed)
            {
                continue;
            }
            Matrix4x4 place = (mesh.Attributes & (uint)MeshAttribute.Skinned) != 0 ? Matrix4x4.Identity : placed;
            Vector3 low = new(mesh.BoundsMin[0], mesh.BoundsMin[1], mesh.BoundsMin[2]);
            Vector3 high = new(mesh.BoundsMax[0], mesh.BoundsMax[1], mesh.BoundsMax[2]);
            for (int i = 0; i < 8; ++i)
            {
                Vector3 corner = Vector3.Transform(
                    new Vector3((i & 1) != 0 ? high.X : low.X, (i & 2) != 0 ? high.Y : low.Y, (i & 4) != 0 ? high.Z : low.Z), place);
                min = Vector3.Min(min, corner);
                max = Vector3.Max(max, corner);
            }
        }
        return min.X <= max.X ? (min, max) : null;
    }

    // A node's transform in the model; null for a bone or a node below one.
    private static Matrix4x4? Placed(int index, ReadOnlySpan<MeshNode> nodes, HashSet<int> bones)
    {
        Matrix4x4 placed = Matrix4x4.Identity;
        // At most as many steps up as nodes, should a file loop.
        for (int left = nodes.Length; index >= 0 && index < nodes.Length && left > 0; --left)
        {
            if (bones.Contains(index))
            {
                return null;
            }
            placed *= Local(nodes[index]);
            index = nodes[index].Parent;
        }
        return placed;
    }

    private static Matrix4x4 Local(MeshNode node) =>
        Matrix4x4.CreateScale(node.Scale[0], node.Scale[1], node.Scale[2]) *
        Matrix4x4.CreateFromQuaternion(new Quaternion(node.Rotation[0], node.Rotation[1], node.Rotation[2], node.Rotation[3])) *
        Matrix4x4.CreateTranslation(node.Translation[0], node.Translation[1], node.Translation[2]);
}
