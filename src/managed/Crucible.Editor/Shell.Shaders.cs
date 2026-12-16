using Crucible.Ecs;

namespace Crucible.Editor;

/// <summary>Shaders' tab (ADR 0177): opened from a <c>.slang</c>, made from Create in the Assets panel.</summary>
internal sealed partial class Shell
{
    private void RegisterShaderWorkspace()
    {
        AddWorkspace(ShaderWorkspace.WorkspaceKey, "Shader", () => new ShaderWorkspace(this), null);
        AddAssetOpener(ShaderWorkspace.WorkspaceKey, "Edit Shader", ".slang",
            asset => OpenWorkspace(ShaderWorkspace.WorkspaceKey, Entity.Null, asset.Id));
    }

    /// <summary>
    /// A new material shader in a folder of the Assets folder, "New
    /// Shader.slang" (numbered if taken): one material type named after the
    /// file (its generated C# struct needs a name no other shader has), with
    /// a colour and the PBR model, written as one undo step, then opened in
    /// its tab. Its path; null if it can't be made.
    /// </summary>
    internal string? CreateShader(string folder)
    {
        if (Project is not { } project)
        {
            return null;
        }
        string path = FreePath(project, folder, "New Shader.slang");
        string type = string.Concat(Path.GetFileNameWithoutExtension(path).Where(char.IsAsciiLetterOrDigit));
        string text = $$"""
            import crucible.material;

            // A material: its fields are its parameters, set on each material in the Inspector.
            public struct {{type}} : IMaterial
            {
                [Color] public float4 tint = float4(1, 1, 1, 1);
                public typealias Shading = PbrShading;

                public SurfaceData surface(SurfaceInput input)
                {
                    SurfaceData s = SurfaceData.defaults(input);
                    s.albedo = tint.rgb;
                    return s;
                }

                public PbrData shading(SurfaceInput input)
                {
                    return PbrData.defaults();
                }
            }

            """;
        if (!WriteExtensionFile(path, System.Text.Encoding.UTF8.GetBytes(text), "Create Shader"))
        {
            return null;
        }
        if (Database?.Find(path) is { } made)
        {
            OpenWorkspace(ShaderWorkspace.WorkspaceKey, Entity.Null, made.Id);
        }
        return path;
    }

    /// <summary>A shader's tab saving its text, as typed, to its file (which reimports it). False (and logged) if it can't be written.</summary>
    internal bool SaveShader(string path, string text)
    {
        if (!AssetFileEdit.Write(this, path, text))
        {
            return false;
        }
        Status($"Saved {path}");
        return true;
    }
}
