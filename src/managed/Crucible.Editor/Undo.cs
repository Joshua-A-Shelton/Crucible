using Crucible.Ecs;

namespace Crucible.Editor;

/// <summary>
/// One undoable change (ADR 0068), recorded after it's made. Steps name
/// what they change by scene ID, never by entity handle: undoing a delete
/// brings entities back as new handles with their old IDs, so steps after
/// it still find them.
/// </summary>
public abstract class UndoStep
{
    protected UndoStep(string title) => Title = title;

    /// <summary>What the Edit menu says: "Undo Move".</summary>
    public string Title { get; }

    /// <summary>
    /// Whether it changes the scene, so the scene needs saving; false for a
    /// change saved as it's made, like a chain's points (ADR 0095).
    /// </summary>
    public virtual bool ChangesScene => true;

    public abstract void Undo(World world);

    public abstract void Redo(World world);

    // As Undo and Redo; false if it couldn't be, saying why, and nothing was
    // changed: it stays to be tried again (ADR 0186).
    internal virtual bool TryUndo(World world)
    {
        Undo(world);
        return true;
    }

    internal virtual bool TryRedo(World world)
    {
        Redo(world);
        return true;
    }

    /// <summary>
    /// The project's sorting layers took other places in their list, by a
    /// step in another document's history (ADR 0186): what this one keeps
    /// follows, so it still means the layers it did.
    /// </summary>
    internal virtual void ChangeSortingLayers(SortingLayerRewrite rewrite)
    {
    }

    /// <summary>
    /// Inside a group, folds a later step into this one (a drag's many moves
    /// of one entity becoming one); false keeps both.
    /// </summary>
    internal virtual bool TryMerge(UndoStep later) => false;

    /// <summary>
    /// Whether a later step touches nothing this one does, so in a group it
    /// can merge with a step before this one (several entities dragged, ADR 0149).
    /// </summary>
    internal virtual bool IsIndependentOf(UndoStep later) => false;
}

/// <summary>
/// The editor's undo and redo (ADR 0068): steps in the order made, and
/// those undone, which a new step clears. <see cref="BeginGroup"/> and
/// <see cref="EndGroup"/> make the steps between them one (a handle drag);
/// groups nest, and only the outermost counts. It also knows whether the
/// scene differs from when it was last saved.
/// </summary>
public sealed class UndoHistory
{
    /// <summary>Steps kept; the oldest go first.</summary>
    public const int Limit = 500;

    private readonly List<UndoStep> _done = [];
    private readonly List<UndoStep> _undone = [];
    private Group? _open;
    private int _depth;
    private UndoStep? _saved; // the newest step done when saved; null for none
    private bool _savedLost;  // saved with nothing done, and the oldest steps since dropped

    public bool CanUndo => _done.Count > 0 && _open is null;

    public bool CanRedo => _undone.Count > 0 && _open is null;

    /// <summary>The step undo would undo, or null.</summary>
    public UndoStep? NextUndo => _done.Count > 0 ? _done[^1] : null;

    public UndoStep? NextRedo => _undone.Count > 0 ? _undone[^1] : null;

    public int UndoCount => _done.Count;

    public int RedoCount => _undone.Count;

    /// <summary>Whether what's done differs from when <see cref="MarkSaved"/> was last called.</summary>
    public bool IsDirty =>
        _savedLost || (_open is not null && _open.Steps.Exists(step => step.ChangesScene)) || NewestSceneStep() != _saved;

    /// <summary>A step was recorded, undone, or redone, or the history was cleared or saved.</summary>
    public event Action<UndoHistory>? Changed;

    /// <summary>Records a change already made.</summary>
    public void Push(UndoStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (_open is not null)
        {
            // Back past steps it's independent of, so a drag of several
            // entities keeps one step each, not one each a frame.
            bool merged = false;
            for (int i = _open.Steps.Count - 1; i >= 0 && !merged; --i)
            {
                merged = _open.Steps[i].TryMerge(step);
                if (!merged && !_open.Steps[i].IsIndependentOf(step))
                {
                    break;
                }
            }
            if (!merged)
            {
                _open.Steps.Add(step);
            }
            Changed?.Invoke(this);
            return;
        }
        Record(step);
    }

    /// <summary>Makes a change (its <see cref="UndoStep.Redo"/>) and records it.</summary>
    public void Do(UndoStep step, World world)
    {
        ArgumentNullException.ThrowIfNull(step);
        step.Redo(world);
        Push(step);
    }

    /// <summary>Starts a group of steps that undo as one, titled <paramref name="title"/>.</summary>
    public void BeginGroup(string title)
    {
        if (_depth++ == 0)
        {
            _open = new Group(title);
        }
    }

    /// <summary>Ends a group: its steps are recorded as one (none, if it had none).</summary>
    public void EndGroup()
    {
        if (_depth == 0)
        {
            throw new InvalidOperationException("EndGroup without BeginGroup");
        }
        if (--_depth > 0)
        {
            return;
        }
        Group group = _open!;
        _open = null;
        if (group.Steps.Count > 0)
        {
            Record(group);
        }
        else
        {
            Changed?.Invoke(this);
        }
    }

    public bool Undo(World world)
    {
        if (!CanUndo)
        {
            return false;
        }
        UndoStep step = _done[^1];
        if (!step.TryUndo(world))
        {
            return false;
        }
        _done.RemoveAt(_done.Count - 1);
        _undone.Add(step);
        Changed?.Invoke(this);
        return true;
    }

    public bool Redo(World world)
    {
        if (!CanRedo)
        {
            return false;
        }
        UndoStep step = _undone[^1];
        if (!step.TryRedo(world))
        {
            return false;
        }
        _undone.RemoveAt(_undone.Count - 1);
        _done.Add(step);
        Changed?.Invoke(this);
        return true;
    }

    // Every step kept, done or undone (ADR 0186).
    internal void ChangeSortingLayers(SortingLayerRewrite rewrite)
    {
        foreach (UndoStep step in (UndoStep[])[.. _done, .. _undone])
        {
            step.ChangeSortingLayers(rewrite);
        }
    }

    /// <summary>What's done now is what's saved.</summary>
    /// <summary>Unsaved until the next <see cref="MarkSaved"/>, whatever is done or undone (a restored recovery copy, ADR 0148).</summary>
    public void MarkUnsaved()
    {
        _savedLost = true;
        Changed?.Invoke(this);
    }

    public void MarkSaved()
    {
        _saved = NewestSceneStep();
        _savedLost = false;
        Changed?.Invoke(this);
    }

    // Play mode (ADR 0072): the history as it was at Play, put back at Stop
    // with the scene, dropping what was recorded while playing.
    internal sealed record Saved(UndoStep[] Done, UndoStep[] Undone, UndoStep? SavedAt, bool SavedLost);

    internal Saved Save() => new([.. _done], [.. _undone], _saved, _savedLost);

    internal void Restore(Saved saved)
    {
        _done.Clear();
        _done.AddRange(saved.Done);
        _undone.Clear();
        _undone.AddRange(saved.Undone);
        _saved = saved.SavedAt;
        _savedLost = saved.SavedLost;
        _open = null;
        _depth = 0;
        Changed?.Invoke(this);
    }

    /// <summary>Forgets every step (a scene opened or made new); what's there counts as saved.</summary>
    public void Clear()
    {
        _done.Clear();
        _undone.Clear();
        _open = null;
        _depth = 0;
        _saved = null;
        _savedLost = false;
        Changed?.Invoke(this);
    }

    /// <summary>Takes out handlers an extension's unloading code added (ADR 0117).</summary>
    internal void RemoveHandlers(Func<Delegate, bool> remove)
    {
        foreach (Delegate handler in Changed?.GetInvocationList() ?? [])
        {
            if (remove(handler))
            {
                Changed -= (Action<UndoHistory>)handler;
            }
        }
    }

    /// <summary>
    /// Drops the steps <paramref name="old"/> picks (a reloaded extension's own,
    /// ADR 0117) and every step that can only be reached through them: those
    /// done before the newest of them, those to redo after the oldest. Returns
    /// how many went, and the newest picked step's title.
    /// </summary>
    internal (int Dropped, string? Title) DropSteps(Func<UndoStep, bool> old)
    {
        bool savedUndone = _saved is not null && _undone.Contains(_saved);
        (int done, string? title) = Cut(_done, old);
        (int undone, string? undoneTitle) = Cut(_undone, old);
        if (done + undone == 0)
        {
            return (0, null);
        }
        if (_saved is not null && !_done.Contains(_saved) && !_undone.Contains(_saved))
        {
            // Saved at a step dropped. Done: what's left was done after it,
            // so with no scene step left, the scene is as saved. Undone: the
            // scene went back past it, so it differs.
            _saved = null;
            _savedLost = savedUndone;
        }
        _open = null;
        _depth = 0;
        Changed?.Invoke(this);
        return (done + undone, title ?? undoneTitle);
    }

    /// <summary>The same for the history kept at Play.</summary>
    internal static Saved DropSteps(Saved saved, Func<UndoStep, bool> old)
    {
        List<UndoStep> done = [.. saved.Done], undone = [.. saved.Undone];
        if (Cut(done, old).Dropped + Cut(undone, old).Dropped == 0)
        {
            return saved;
        }
        UndoStep? savedAt = saved.SavedAt is { } at && (done.Contains(at) || undone.Contains(at)) ? at : null;
        return new Saved([.. done], [.. undone], savedAt, saved.SavedLost);
    }

    // The picked step nearest the end (where undo, or redo, starts) and
    // everything before it, which can only be reached through it.
    private static (int Dropped, string? Title) Cut(List<UndoStep> steps, Func<UndoStep, bool> old)
    {
        int newest = steps.FindLastIndex(step => Picked(step, old));
        if (newest < 0)
        {
            return (0, null);
        }
        string title = steps[newest].Title;
        steps.RemoveRange(0, newest + 1);
        return (newest + 1, title);
    }

    private static bool Picked(UndoStep step, Func<UndoStep, bool> old) =>
        old(step) || (step is Group group && group.Steps.Exists(inner => Picked(inner, old)));

    private void Record(UndoStep step)
    {
        // A saved step cleared from the redo steps never comes back to the
        // top, so the scene stays dirty without anything more.
        _undone.Clear();
        _done.Add(step);
        if (_done.Count > Limit)
        {
            // Saved with nothing done: undoing all that's kept no longer gets back there.
            _savedLost |= _saved is null && _done[0].ChangesScene;
            _done.RemoveAt(0);
        }
        Changed?.Invoke(this);
    }

    // Steps that don't change the scene are left out of whether it's saved.
    private UndoStep? NewestSceneStep()
    {
        for (int i = _done.Count - 1; i >= 0; --i)
        {
            if (_done[i].ChangesScene)
            {
                return _done[i];
            }
        }
        return null;
    }

    // Steps undone and redone as one: undone newest first.
    private sealed class Group(string title) : UndoStep(title)
    {
        public readonly List<UndoStep> Steps = [];

        public override bool ChangesScene => Steps.Exists(step => step.ChangesScene);

        internal override void ChangeSortingLayers(SortingLayerRewrite rewrite)
        {
            foreach (UndoStep step in Steps)
            {
                step.ChangeSortingLayers(rewrite);
            }
        }

        public override void Undo(World world)
        {
            for (int i = Steps.Count - 1; i >= 0; --i)
            {
                Steps[i].Undo(world);
            }
        }

        public override void Redo(World world)
        {
            foreach (UndoStep step in Steps)
            {
                step.Redo(world);
            }
        }
    }
}
