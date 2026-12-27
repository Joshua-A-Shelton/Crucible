using System.Diagnostics;
using Crucible.Assets;
using Crucible.UI;

namespace Crucible.Editor;

// Imports off the frame's thread (ADR 0194). What needs importing is imported
// first on a thread of its own, in a database only it uses, and then the
// project opens (or the assets refresh) as it always did and finds
// everything up to date. So nothing of the editor's is touched meanwhile, and
// frames go on; past half a second, a window says how it's going.
internal sealed partial class Shell
{
    private static readonly TimeSpan _shownAfter = TimeSpan.FromSeconds(0.5);

    private FirstImport? _importing;
    private IReadOnlyList<ImportResult> _importedFirst = [];

    /// <summary>Whether imports go first on a thread of their own: with a window to keep drawing (a check turns it on without).</summary>
    internal bool ImportsFirst { get; set; }

    /// <summary>The window an import is showing, if it is (for the checks).</summary>
    internal ImportWindow? ImportWindow => _importing?.Window;

    /// <summary>An import running on its own thread, and what follows it.</summary>
    private sealed class FirstImport
    {
        private readonly CancellationTokenSource _cancel = new();
        private readonly Task<IReadOnlyList<ImportResult>> _task;
        private readonly long _start = Stopwatch.GetTimestamp();
        private volatile Progress? _progress;

        public sealed record Progress(int Done, int Of, string Path);

        public FirstImport(Project project, Importer[] importers, ImportExtension[] extensions, AssetId forced, Action then)
        {
            Then = then;
            _task = Task.Factory.StartNew(() =>
                AssetDatabase.Open(project, importers, extensions).ImportStale(
                    (done, of, path) => _progress = new Progress(done, of, path), _cancel.Token, forced),
                CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        public Action Then { get; }
        public ImportWindow? Window { get; set; }
        public Progress? Now => _progress;
        public bool IsDone => _task.IsCompleted;
        public TimeSpan Elapsed => Stopwatch.GetElapsedTime(_start);

        // What it couldn't do (a folder it can't read, say) is tried again,
        // and said, by what follows.
        public IReadOnlyList<ImportResult> Results => _task.IsCompletedSuccessfully ? _task.Result : [];

        public bool Wait(TimeSpan most) => Task.WaitAny([_task], most) == 0;

        public void Stop()
        {
            _cancel.Cancel();
            Task.WaitAny(_task);
        }
    }

    // Imports first, then does the rest, now or a few frames on.
    private void ImportFirst(Project project, AssetId forced, TimeSpan wait, Action then)
    {
        if (_importing is not null)
        {
            WaitForImport();
            FinishImport();
        }
        project.EditorAssetsFolder = Thumbnails.EditorAssetsFolder();
        _importing = new FirstImport(project, [.. BuiltInImporters(), .. PluginImporters(project)],
            [.. PluginImportExtensions(project)], forced, then);
        if (_importing.Wait(wait))
        {
            FinishImport();
        }
    }

    /// <summary>
    /// Opens a project once its assets are imported: what was there stays
    /// until then, and <paramref name="opened"/> follows if it opens, then
    /// <paramref name="after"/> either way.
    /// </summary>
    internal void OpenProjectImportedFirst(string projectFile, Action opened, Action? after = null)
    {
        void Open()
        {
            if (OpenProject(projectFile))
            {
                opened();
            }
            after?.Invoke();
        }
        if (!ImportsFirst || ProjectToImport(projectFile) is not { } project)
        {
            Open(); // and says what's wrong with it
            return;
        }
        // An up to date project opens at once, as there's nothing to show meanwhile.
        ImportFirst(project, default, _shownAfter, Open);
    }

    /// <summary><see cref="RefreshAssets"/>, importing first; then <paramref name="then"/>.</summary>
    internal void RefreshImportedFirst(Action? then = null) => RefreshImportedFirst(default, then);

    /// <summary>An asset imported again by the person, even if it's up to date.</summary>
    internal void ReimportImportedFirst(AssetId id)
    {
        if (!ImportsFirst)
        {
            Reimport(id);
            return;
        }
        RefreshImportedFirst(id, null);
    }

    private void RefreshImportedFirst(AssetId forced, Action? then)
    {
        void Refresh()
        {
            RefreshAssets();
            then?.Invoke();
        }
        if (!ImportsFirst || Database is null || Project is null || ProjectToImport(Project.ProjectFilePath) is not { } project)
        {
            Refresh();
            return;
        }
        ImportFirst(project, forced, TimeSpan.Zero, Refresh);
    }

    // The import's own reading of the project; null if it can't be read.
    private static Project? ProjectToImport(string projectFile)
    {
        try
        {
            return Project.Open(projectFile);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException
                                              or System.Text.Json.JsonException or ArgumentException)
        {
            return null;
        }
    }

    // Before the editor changes or imports assets itself: the import stops
    // after the file it's at, so two never write the same project at once.
    // What it left is imported by what follows.
    private void WaitForImport() => _importing?.Stop();

    // Each frame: how it's going, and what follows it.
    private void PollImport()
    {
        if (_importing is not { } importing)
        {
            return;
        }
        if (importing.IsDone)
        {
            FinishImport();
            return;
        }
        if (importing.Now is { } now && importing.Elapsed >= _shownAfter)
        {
            if (importing.Window is null && Main.Root is { } root)
            {
                importing.Window = new ImportWindow();
                importing.Window.Open(root);
                Main.IsDimmed = true;
            }
            importing.Window?.Show(now.Done, now.Of, now.Path);
        }
    }

    private void FinishImport()
    {
        FirstImport importing = _importing!;
        _importing = null;
        importing.Window?.Close();
        Main.IsDimmed = false;
        _importedFirst = importing.Results;
        // The open project's database (another's is opened anew) learns of it.
        Database?.ReadRecords();
        try
        {
            importing.Then();
        }
        finally
        {
            _importedFirst = [];
        }
    }

    // What a database finds up to date because it was imported first is
    // reported as the import it was: counted, logged, and reloaded.
    private IEnumerable<ImportResult> WithImportedFirst(IReadOnlyList<ImportResult> results)
    {
        if (_importedFirst.Count == 0)
        {
            return results;
        }
        Dictionary<AssetId, ImportResult> first = _importedFirst.ToDictionary(result => result.Id);
        return results.Select(result => result.Outcome == ImportOutcome.UpToDate &&
            first.TryGetValue(result.Id, out ImportResult? was) && was.Outcome == ImportOutcome.Imported ? was : result);
    }
}

/// <summary>How an import is going (ADR 0194): a bar, how many of how many, and the file it's at. It closes itself.</summary>
internal sealed class ImportWindow : Popup
{
    private readonly ProgressBar _bar = new() { Width = 300, VerticalAlignment = VerticalAlignment.Center };
    private readonly Label _count = new();
    private readonly Label _file = new() { Width = 380, Trimming = TextTrimming.Path };

    public ImportWindow()
    {
        IsModal = true;
        IsFocusable = true; // with nothing in it to focus, keys would go on to what's behind
        StackPanel row = new() { Orientation = Orientation.Horizontal, Spacing = 12 };
        row.Add(_bar);
        row.Add(_count);
        _file.Classes.Add("import-file");
        StackPanel body = new() { Spacing = 10 };
        body.Classes.Add("dialog");
        body.Add(new Label("Importing assets"));
        body.Add(row);
        body.Add(_file);
        Content = body;
    }

    public ProgressBar Bar => _bar;
    public string Count => _count.Text;
    public string File => _file.Text;

    public void Show(int done, int of, string path)
    {
        _bar.Value = of == 0 ? 0 : done / (float)of;
        _count.Text = $"{done + 1} of {of}";
        _file.Text = path;
    }

    // There's nothing to cancel: Escape doesn't close it.
    protected override void OnCancel(UIEvent e) => e.Handled = true;
}
