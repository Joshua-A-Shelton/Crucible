using Crucible.Assets;
using Crucible.Binary;

namespace Crucible.Particles.Editor;

/// <summary>
/// Imports a 2D effect (ADR 0185): an authored <c>.crparticles2d</c>, checked
/// as <see cref="ParticlesImporter"/> does a <c>.crparticles</c>, into a
/// <c>.crpar2d</c>: a PAR2 file (ParticlesFile.h).
/// </summary>
/// <remarks>
/// The file is a <c>.crparticles</c>'s but for these; all may be left out, for
/// the values shown.
/// <code>
/// "Shape": {
///   "Kind": "Fan",             Point, Circle, Rectangle
///   "Radius": 0.25,            Circle; Fan: half its line. Meters
///   "Angle": 15,               Fan: how far it opens to each side. Degrees
///   "Size": [1, 1],            Rectangle: meters
///   "EdgeOnly": false          Circle, Rectangle: from its edge
/// },
/// "Start": {
///   "Size": 1                  times the picture's own size
/// },
/// "OverLife": {
///   "MaterialData": [[0, 0], [1, 1]]    0 to 1: the first number of the material's data
/// },
/// "Look": {
///   "Texture": "…",            its asset ID; none, a white square
///   "Material": "…",           a sprite material's; none, as plain sprites are drawn
///   "Facing": "Camera",        as the picture is; Along: the way it moves
///   "InFront": "Newest",       Oldest: which of its particles are over the others
///   "Unlit": false             left as drawn by 2D lights
/// }
/// </code>
/// There's no Sorted.
/// </remarks>
public sealed class Particles2DImporter : Importer<ParticlesImportSettings>
{
    public static readonly uint Kind = Tag.Of("PAR2");
    public const uint KindVersion = 1; // as particles2DFileVersion
    public const string FileExtension = ".crparticles2d";
    public const string ImportedExtension = ".crpar2d";

    public override string Name => "Particles2D";

    public override bool IsText => true;

    public override string? Icon => "sparkles";

    public override int Version => 1;

    public override IReadOnlyList<string> Extensions => [FileExtension];

    public override string OutputExtension => ImportedExtension;

    public override void Import(ImportContext context, ParticlesImportSettings settings) =>
        ParticlesImporter.Write(context, ParticlesImporter.Read(context.ReadSource(), is2D: true), Kind, KindVersion);
}
