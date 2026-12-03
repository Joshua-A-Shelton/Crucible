using System.Text.Json.Nodes;
using Crucible.Ecs;

namespace Crucible.Scenes;

/// <summary>
/// The components in a scene or prefab that nothing registers (a plugin
/// turned off, a type renamed without <c>[FormerlyNamed]</c>), kept as the
/// file had them so saving writes them back (ADR 0154). Only the editor
/// keeps them (<see cref="Scene.KeepUnregistered"/>); a game leaves them out
/// with a warning. An instance's are its prefab's with its overrides merged
/// in, as a registered component's value is, so saving writes the
/// difference. Entity references inside them are kept as written, not
/// remapped. Not saved itself: each is written under its own name.
/// </summary>
internal sealed class UnregisteredComponents
{
    /// <summary>Each by its saved name.</summary>
    public SortedDictionary<string, JsonNode?> Components { get; } = new(StringComparer.Ordinal);

    /// <summary>The entity's, if it has any.</summary>
    public static SortedDictionary<string, JsonNode?>? Of(World world, Entity entity) =>
        world.TryGetManaged<UnregisteredComponents>(entity, out var kept) && kept.Components.Count > 0 ? kept.Components : null;

    /// <summary>Keeps one, replacing any of that name; null <paramref name="value"/> removes it.</summary>
    public static void Set(World world, Entity entity, string name, JsonNode? value)
    {
        if (value is null)
        {
            if (world.TryGetManaged<UnregisteredComponents>(entity, out var kept) && kept.Components.Remove(name) && kept.Components.Count == 0)
            {
                world.Remove(entity, Ecs.Components.Of<UnregisteredComponents>());
            }
            return;
        }
        if (!world.TryGetManaged<UnregisteredComponents>(entity, out var holder))
        {
            holder = new UnregisteredComponents();
            world.SetManaged(entity, holder);
        }
        holder.Components[name] = value;
    }
}
