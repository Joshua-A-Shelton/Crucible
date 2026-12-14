using System.Text;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// What a UI layout's tab edits (ADR 0167): the element tree its
/// <c>.crui</c> holds, with an undo history of its own. Every edit is a step
/// holding the whole file's text before and after; layouts are small.
/// Saving writes the file, which the import then checks.
/// </summary>
internal sealed class UILayoutDocument
{
    private readonly Shell _shell;
    private TextStep? _last;
    private long _lastTicks;

    public UILayoutDocument(Shell shell, AssetId asset, string path, UILayoutNode root, string text)
    {
        _shell = shell;
        Asset = asset;
        Path = path;
        Root = root;
        SavedText = text;
        History.Changed += _ => Changed?.Invoke();
    }

    public AssetId Asset { get; }

    /// <summary>Its file under Assets.</summary>
    public string Path { get; }

    public string Title => System.IO.Path.GetFileName(Path);

    /// <summary>The top element.</summary>
    public UILayoutNode Root { get; private set; }

    public UndoHistory History { get; } = new();

    public bool IsDirty => History.IsDirty;

    /// <summary>The file as it was read or last saved: a change on disk to something else reloads it while nothing is unsaved.</summary>
    public string SavedText { get; private set; }

    /// <summary>After any change: an edit, an undo or redo, a save, or a reload.</summary>
    public event Action? Changed;

    /// <summary>
    /// Changes it as one undo step. Edits of the same <paramref name="key"/>
    /// within a second join the last step (a number scrubbed, an element
    /// dragged), so one undo takes them all back.
    /// </summary>
    public void Edit(string title, string key, Action<UILayoutNode> change)
    {
        string before = Root.Write();
        change(Root);
        string after = Root.Write();
        if (before == after)
        {
            return;
        }
        long now = Environment.TickCount64;
        if (_last is not null && _last.Key == key && key.Length > 0 && now - _lastTicks < 1000 && History.NextUndo == _last)
        {
            _last.After = after;
            _lastTicks = now;
            History.MarkUnsaved();
            Changed?.Invoke();
            return;
        }
        _last = new TextStep(this, title, key, before, after);
        _lastTicks = now;
        History.Push(_last);
    }

    public bool Undo() => History.Undo(_shell.World);

    public bool Redo() => History.Redo(_shell.World);

    /// <summary>Writes the file; false (and logged) if it can't.</summary>
    public bool Save()
    {
        string text = Root.Write();
        if (!_shell.SaveUILayout(this, text))
        {
            return false;
        }
        SavedText = text;
        History.MarkSaved();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Reads the file again (changed on disk, nothing unsaved): what's there now, the history cleared.</summary>
    public void Reload(UILayoutNode root, string text)
    {
        Root = root;
        SavedText = text;
        History.Clear();
        _last = null;
        Changed?.Invoke();
    }

    /// <summary>The element at a path of child indexes from the top; null if there's none.</summary>
    public UILayoutNode? At(IReadOnlyList<int> path)
    {
        UILayoutNode node = Root;
        foreach (int index in path)
        {
            if (index < 0 || index >= node.Children.Count)
            {
                return null;
            }
            node = node.Children[index];
        }
        return node;
    }

    private void Restore(string text)
    {
        Root = UILayoutNode.Parse(Encoding.UTF8.GetBytes(text));
        Changed?.Invoke();
    }

    // An edit: the whole file before and after.
    private sealed class TextStep(UILayoutDocument document, string title, string key, string before, string after) : UndoStep(title)
    {
        public string Key { get; } = key;

        public string After { get; set; } = after;

        // In the tab's own history the layout is what's saved, so its edits
        // count as unsaved work as a scene's do in the editor's.
        public override bool ChangesScene => true;

        public override void Undo(World world) => document.Restore(before);

        public override void Redo(World world) => document.Restore(After);
    }
}
