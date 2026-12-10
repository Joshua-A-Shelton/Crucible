using Crucible.Ecs;
using Crucible.Serialization;

namespace Crucible.Editor;

/// <summary>
/// Custom inspectors (ADR 0126): the drawers extensions registered, found
/// for a component, a field's type, or a field's [Drawer] name; the
/// Inspector made again when they change, so a reloaded extension's drawers
/// replace the old ones (and the old code can unload).
/// </summary>
internal sealed partial class Shell
{
    private readonly List<DrawerRegistration> _drawers = [];

    /// <summary>Changes when drawers are added or taken out (the Inspector rebuilds).</summary>
    internal int DrawersVersion { get; private set; }

    // What components need beside them, by extension (ADR 0156).
    private readonly List<(Type Component, Action<Entity> Add, EditorContext Owner)> _companions = [];

    internal void AddCompanions(Type component, Action<Entity> add, EditorContext owner)
    {
        (Type, Action<Entity>, EditorContext) entry = (component, add, owner);
        _companions.Add(entry);
        owner.OnStop(() => _companions.Remove(entry));
    }

    // The companions of a component just added, in the step adding it.
    private void AddCompanionsOf(Type component, Entity entity)
    {
        foreach ((Type type, Action<Entity> add, EditorContext owner) in _companions.ToArray())
        {
            if (type == component)
            {
                GuardExtension(owner, "AddCompanions", () => add(entity));
            }
        }
    }

    internal void AddDrawer(DrawerRegistration drawer)
    {
        _drawers.Add(drawer);
        ++DrawersVersion;
        drawer.Owner.OnStop(() =>
        {
            _drawers.Remove(drawer);
            ++DrawersVersion;
        });
    }

    /// <summary>The drawer for a component's section, if one is registered (the last wins).</summary>
    internal DrawerRegistration? ComponentDrawer(Type component) =>
        _drawers.LastOrDefault(drawer => drawer.Target == DrawerTarget.Component && drawer.Type == component);

    /// <summary>The drawer for a field: its [Drawer] name's, else its type's; null for the generated editor.</summary>
    internal DrawerRegistration? FieldDrawer(SerializedField field)
    {
        if (field.Drawer is { } name)
        {
            if (_drawers.LastOrDefault(drawer => drawer.Target == DrawerTarget.Named && drawer.Name == name) is { } named)
            {
                return named;
            }
        }
        if (field.Kind != FieldKind.Serialized)
        {
            return null;
        }
        IReadOnlyList<SerializedField> table = field.Fields;
        return _drawers.LastOrDefault(drawer => drawer.Target == DrawerTarget.FieldType && ReferenceEquals(drawer.Table, table));
    }

    // A drawer's own code throwing: logged, and the generated fields shown instead.
    internal bool GuardDrawer(DrawerRegistration drawer, string what, Action run)
    {
        try
        {
            run();
            return true;
        }
        catch (Exception exception)
        {
            LogError($"{drawer.Owner.Extension}: {drawer.Type.Name}'s drawer: {what} failed: {Message(exception)}");
            return false;
        }
    }
}
