namespace Crucible.Hosting;

/// <summary>
/// Where what comes with an executable is (the core, Data, the editor's
/// files): the executable's own folder, except in a macOS app bundle (ADR
/// 0181), whose Contents/MacOS can only hold code and whose files are in
/// Contents/Resources. The launcher's filesDirectory does the same.
/// </summary>
internal static class ApplicationFolder
{
    /// <summary>The running executable's.</summary>
    public static string Current => Of(Environment.ProcessPath ?? "");

    public static string Of(string executable)
    {
        string folder = Path.GetDirectoryName(executable) ?? "";
        return OperatingSystem.IsMacOS() ? InBundle(folder) : folder;
    }

    /// <summary>An executable's folder as <see cref="Of"/> gives it on macOS: a bundle's Contents/Resources, or the folder itself outside one.</summary>
    internal static string InBundle(string folder) =>
        Path.GetFileName(folder) == "MacOS" && Path.GetDirectoryName(folder) is { } contents && Path.GetFileName(contents) == "Contents"
            ? Path.Combine(contents, "Resources")
            : folder;
}
