using Crucible.Ecs;

namespace Crucible.Editor;

/// <summary>
/// What's selected in the editor (ADR 0067, 0149): any number of entities,
/// in the order they were picked, and the active one, the last picked,
/// shared by the viewport (picking, outlining, handles), the hierarchy, and
/// the inspector. <see cref="Selected"/> is the active one, so code that
/// works on one entity (an extension's) works on it.
/// </summary>
public sealed class Selection
{
    private readonly List<Entity> _all = [];

    /// <summary>
    /// The active entity, the last picked; <see cref="Entity.Null"/> for none.
    /// Setting it selects it alone (or nothing, for null).
    /// </summary>
    public Entity Selected
    {
        get => _all.Count > 0 ? _all[^1] : Entity.Null;
        set => Set(value.IsNull ? [] : [value]);
    }

    /// <summary>Every selected entity, in the order picked; the active last.</summary>
    public IReadOnlyList<Entity> All => _all;

    public int Count => _all.Count;

    public bool Contains(Entity entity) => _all.Exists(selected => selected.Value == entity.Value);

    /// <summary>Adds one, making it the active one (moved to the end if it's selected already).</summary>
    public void Add(Entity entity)
    {
        if (entity.IsNull || (_all.Count > 0 && _all[^1].Value == entity.Value))
        {
            return;
        }
        _all.RemoveAll(selected => selected.Value == entity.Value);
        _all.Add(entity);
        Changed?.Invoke(this);
    }

    /// <summary>Takes one out; the one picked before it becomes active.</summary>
    public void Remove(Entity entity)
    {
        if (_all.RemoveAll(selected => selected.Value == entity.Value) > 0)
        {
            Changed?.Invoke(this);
        }
    }

    /// <summary>Adds one if it isn't selected, else takes it out (Ctrl+click).</summary>
    public void Toggle(Entity entity)
    {
        if (Contains(entity))
        {
            Remove(entity);
        }
        else
        {
            Add(entity);
        }
    }

    /// <summary>Selects exactly these, in this order, the last active (each once; nulls left out).</summary>
    public void Set(IEnumerable<Entity> entities)
    {
        List<Entity> next = [];
        foreach (Entity entity in entities)
        {
            if (!entity.IsNull)
            {
                next.RemoveAll(selected => selected.Value == entity.Value);
                next.Add(entity);
            }
        }
        if (next.Count == _all.Count && next.Select(entity => entity.Value).SequenceEqual(_all.Select(entity => entity.Value)))
        {
            return;
        }
        _all.Clear();
        _all.AddRange(next);
        Changed?.Invoke(this);
    }

    /// <summary>Selects nothing.</summary>
    public void Clear() => Set([]);

    public event Action<Selection>? Changed;

    /// <summary>Takes out handlers an extension's unloading code added (ADR 0117).</summary>
    internal void RemoveHandlers(Func<Delegate, bool> remove)
    {
        foreach (Delegate handler in Changed?.GetInvocationList() ?? [])
        {
            if (remove(handler))
            {
                Changed -= (Action<Selection>)handler;
            }
        }
    }
}

/// <summary>Where the handles act from with several selected (ADR 0149).</summary>
public enum PivotMode
{
    /// <summary>The middle of the selected entities' places.</summary>
    Center,

    /// <summary>The active one, the last picked.</summary>
    Active,
}
