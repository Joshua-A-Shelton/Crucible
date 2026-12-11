using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Crucible.Ecs;
using Crucible.Scenes;

namespace Crucible.Editor;

/// <summary>
/// Required components (ADR 0157): what a component's
/// <see cref="RequiresComponentsAttribute"/> names is added with it, in the
/// same undo step, and kept while it's there; the fields its
/// <see cref="HoldsFieldAttribute"/>s name are set and not editable. Plus
/// extensions' set-up of what's added, and their warnings on cards.
/// </summary>
internal sealed partial class Shell
{
    // Extensions' set-up of what a component's addition added, and their warnings, by component.
    private readonly List<(Type Component, Action<Entity> SetUp, EditorContext Owner)> _setUps = [];
    private readonly List<(Type Component, Func<World, Entity, string?> Check, EditorContext Owner)> _warnings = [];

    internal void SetUpRequired(Type component, Action<Entity> setUp, EditorContext owner)
    {
        (Type, Action<Entity>, EditorContext) entry = (component, setUp, owner);
        _setUps.Add(entry);
        owner.OnStop(() => _setUps.Remove(entry));
    }

    internal void AddWarning(Type component, Func<World, Entity, string?> check, EditorContext owner)
    {
        (Type, Func<World, Entity, string?>, EditorContext) entry = (component, check, owner);
        _warnings.Add(entry);
        owner.OnStop(() => _warnings.Remove(entry));
    }

    // Each type's attributes, read once: cards ask on every update. Weak, so a
    // reloaded game's old types don't stay loaded (ADR 0011).
    private sealed record Rules(IReadOnlyList<Type> Requires, HoldsFieldAttribute[] Holds);

    private static readonly ConditionalWeakTable<Type, Rules> _rules = [];

    private static Rules RulesOf(Type component) => _rules.GetValue(component, type => new Rules(
        type.GetCustomAttribute<RequiresComponentsAttribute>()?.Components ?? [],
        [.. type.GetCustomAttributes<HoldsFieldAttribute>()]));

    /// <summary>The components a component type requires on its entity.</summary>
    internal static IReadOnlyList<Type> RequiredBy(Type component) => RulesOf(component).Requires;

    /// <summary>The saved names of the entity's components requiring <paramref name="component"/>.</summary>
    internal IReadOnlyList<string> RequirersOf(Entity entity, Type component)
    {
        List<string> requirers = [];
        if (!World.IsAlive(entity))
        {
            return requirers;
        }
        foreach (SavedComponent saved in SavedComponents.All())
        {
            if (RequiredBy(saved.Type).Contains(component) && World.Has(entity, saved.Id))
            {
                requirers.Add(saved.Type.Name);
            }
        }
        return requirers;
    }

    /// <summary>
    /// The fields of <paramref name="component"/> the entity's other
    /// components hold: each field's name, the value it's held at (as saved),
    /// and the holder's type name.
    /// </summary>
    internal IReadOnlyList<(string Field, JsonNode? Value, string Holder)> HeldOf(Entity entity, Type component)
    {
        List<(string, JsonNode?, string)> held = [];
        if (!World.IsAlive(entity))
        {
            return held;
        }
        foreach (SavedComponent saved in SavedComponents.All())
        {
            foreach (HoldsFieldAttribute holds in RulesOf(saved.Type).Holds)
            {
                if (holds.Component == component && World.Has(entity, saved.Id))
                {
                    held.Add((holds.Field, SavedValue(holds.Value), saved.Type.Name));
                }
            }
        }
        return held;
    }

    /// <summary>A held value as the component's JSON holds it: an enum by name, bools and numbers as themselves.</summary>
    internal static JsonNode? SavedValue(object value) => value switch
    {
        Enum named => JsonValue.Create(named.ToString()),
        string text => JsonValue.Create(text),
        bool flag => JsonValue.Create(flag),
        int number => JsonValue.Create(number),
        uint number => JsonValue.Create(number),
        float number => JsonValue.Create(number),
        double number => JsonValue.Create(number),
        _ => JsonValue.Create(value.ToString()),
    };

    /// <summary>
    /// What the editor warns about on a component's card, as of now: the
    /// components it requires that are missing, and its extensions' warnings.
    /// </summary>
    internal IReadOnlyList<string> WarningsOf(Entity entity, Type component)
    {
        List<string> warnings = [];
        if (!World.IsAlive(entity))
        {
            return warnings;
        }
        foreach (Type required in RequiredBy(component))
        {
            if (SavedComponents.Find(Components.NameOf(required)) is { } saved && !World.Has(entity, saved.Id))
            {
                warnings.Add($"Needs a {required.Name}, which it requires");
            }
        }
        if (BothSources(entity, component) is { } both)
        {
            warnings.Add(both);
        }
        foreach ((Type type, Func<World, Entity, string?> check, EditorContext owner) in _warnings.ToArray())
        {
            if (type != component)
            {
                continue;
            }
            string? warning = null;
            GuardExtension(owner, "AddWarning", () => warning = check(World, entity));
            if (warning is { Length: > 0 })
            {
                warnings.Add(warning);
            }
        }
        return warnings;
    }

    // A clip source and a state machine source on one animator (ADR 0162):
    // the state machine plays; said on the Animator's (or SpriteAnimator's) card.
    private string? BothSources(Entity entity, Type component) =>
        component == typeof(Crucible.Animation.Animator)
            ? Both<Crucible.Animation.ClipAnimationSource, Crucible.Animation.StateMachineAnimationSource>(entity)
            : component == typeof(Crucible.Render2D.SpriteAnimator)
                ? Both<Crucible.Render2D.ClipAnimationSource2D, Crucible.Render2D.StateMachineAnimationSource2D>(entity)
                : null;

    private string? Both<TClip, TMachine>(Entity entity) where TClip : unmanaged where TMachine : unmanaged =>
        World.Has(entity, Components.Of<TClip>()) && World.Has(entity, Components.Of<TMachine>())
            ? $"Has a {typeof(TClip).Name} and a {typeof(TMachine).Name}; the state machine plays"
            : null;

    // What a component just added requires, in the step adding it: its
    // extensions' set-up first (adding them with their starting values), then
    // any still missing with their defaults, then the fields it holds set.
    private void AddRequiredOf(Type component, Entity entity)
    {
        foreach ((Type type, Action<Entity> setUp, EditorContext owner) in _setUps.ToArray())
        {
            if (type == component)
            {
                GuardExtension(owner, "SetUpRequired", () => setUp(entity));
            }
        }
        foreach (Type required in RequiredBy(component))
        {
            AddComponent(entity, Components.NameOf(required));
        }
        foreach (HoldsFieldAttribute holds in RulesOf(component).Holds)
        {
            string name = Components.NameOf(holds.Component);
            if (SceneIds.Read(World, entity, name) is JsonObject value)
            {
                value[holds.Field] = SavedValue(holds.Value);
                SetComponent(entity, name, value, "Add Component");
            }
        }
    }
}
