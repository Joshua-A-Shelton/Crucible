using System.Diagnostics;
using Crucible.Assets;
using Crucible.Assets.Importers;
using Crucible.Platform;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// A shader edited as text (ADR 0177): its tab, opened from a <c>.slang</c>,
/// one per shader. The text fills it in a <see cref="CodeEditor"/> speaking
/// <see cref="SlangLanguage"/>; a pause in typing compiles it in the
/// background as importing it would, its first error marked on its line and
/// said in the toolbar (a warning if it has no error). Saving writes the
/// file, which reimports it.
/// </summary>
internal sealed class ShaderWorkspace : Workspace
{
    /// <summary>The workspace's ID, as registered.</summary>
    internal const string WorkspaceKey = "Shader";

    /// <summary>How long typing pauses before the text is compiled.</summary>
    internal static readonly TimeSpan CompileDelay = TimeSpan.FromMilliseconds(400);

    private readonly Shell _shell;
    private readonly Label _problem = new() { VerticalAlignment = VerticalAlignment.Center, Trimming = TextTrimming.End };
    private readonly string _file = "";
    private readonly string[] _assets = [];
    private readonly Stopwatch _sinceChange = Stopwatch.StartNew();
    private Task<(string Errors, string Warnings)>? _compiling;
    private string _compilingText = "";
    private string _compiledText = "\0";

    public ShaderWorkspace(Shell shell) : base(TitleOf(shell, Opening?.Asset ?? AssetId.None))
    {
        _shell = shell;
        Path = shell.Database?.Find(Asset)?.Path ?? "";
        if (shell.Project is { } project && Path.Length > 0)
        {
            _file = System.IO.Path.GetFullPath(project.FileOf(Path));
            _assets = [project.FileOf(AssetPaths.RootOf(Path)), .. project.Plugins.Select(plugin => plugin.AssetsFolder)];
        }
        Editor.Language = new SlangLanguage(ShaderImporter.LibraryFolder, _assets, _file.Length > 0 ? _file : null);
        _problem.Classes.Add("warning");
        Toolbar.Add(_problem);
        Commands.Add(new Command("Shader.Undo", "Undo", () => Editor.Undo()) { Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.Z) });
        Commands.Add(new Command("Shader.Redo", "Redo", () => Editor.Redo()) { Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.Y) });
        Commands.Add(new Command("Shader.RedoShift", "Redo", () => Editor.Redo())
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl | KeyModifiers.Shift, Keycode.Z),
        });
        Commands.Add(new Command("Shader.Save", "Save", () => Save()) { Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.S) });
        Arrange(null, Editor);

        if (_file.Length > 0 && ReadText(_file) is { } text)
        {
            SavedText = text;
            Editor.Text = text;
            Editor.Field.Select(0, 0);
            IsLoaded = true;
        }
        else
        {
            shell.LogError($"Can't open {(Path.Length > 0 ? Path : "the shader")}: its file can't be read");
        }
        Editor.TextChanged += _ => Changed();
        Changed();
    }

    /// <summary>The file's text, edited.</summary>
    internal CodeEditor Editor { get; } = new();

    /// <summary>The file's path under Assets.</summary>
    internal string Path { get; }

    /// <summary>The text as last read or saved.</summary>
    internal string SavedText { get; private set; } = "";

    /// <summary>Whether its file was read (a tab that couldn't read it closes).</summary>
    internal bool IsLoaded { get; }

    /// <summary>The text differs from the file's.</summary>
    internal bool IsDirty => IsLoaded && Editor.Text != SavedText;

    /// <summary>What's wrong, in the toolbar; empty if nothing.</summary>
    internal string Problem => _problem.Text;

    /// <summary>What Slang said of the text last compiled, read into lines.</summary>
    internal IReadOnlyList<ShaderDiagnostic> Diagnostics { get; private set; } = [];

    /// <summary>The text the diagnostics are for; they're current when it's the editor's.</summary>
    internal string CompiledText => _compiledText;

    /// <summary>One tab per shader.</summary>
    public override bool AllowsSeveral => true;

    public override bool KeepOpen() => IsLoaded && base.KeepOpen();

    protected internal override UnsavedWork? Unsaved => IsDirty ? new(System.IO.Path.GetFileName(Path), Save) : null;

    /// <summary>Writes the text to the file as it is (which reimports it). False (and logged) if it can't be written.</summary>
    internal bool Save()
    {
        if (!IsLoaded)
        {
            return false;
        }
        string text = Editor.Text;
        if (!_shell.SaveShader(Path, text))
        {
            return false;
        }
        SavedText = text;
        ShowUnsaved(false);
        return true;
    }

    public override void Tick()
    {
        // Changed on disk (in another editor, or undone in Assets) while nothing here is unsaved: read again.
        if (IsLoaded && !IsDirty && ReadText(_file) is { } text && text != SavedText)
        {
            SavedText = text;
            Editor.Text = text;
        }
        Compile();
    }

    public override void Closed()
    {
        Editor.CloseHelpers();
        base.Closed();
    }

    private void Changed()
    {
        ShowUnsaved(IsDirty);
        _sinceChange.Restart();
    }

    // Once typing has paused, compiles the text on another thread; shows what it says when it's done.
    private void Compile()
    {
        if (_compiling is { IsCompleted: true } done)
        {
            (string errors, string warnings) = done.IsCompletedSuccessfully ? done.Result : (done.Exception?.InnerException?.Message ?? "", "");
            _compiling = null;
            _compiledText = _compilingText;
            Diagnostics = ShaderDiagnostic.Read(errors, warnings, _file);
            Show();
        }
        string text = Editor.Text;
        if (!IsLoaded || _compiling is not null || text == _compiledText || _sinceChange.Elapsed < CompileDelay)
        {
            return;
        }
        _compilingText = text;
        string file = _file;
        string[] assets = _assets;
        _compiling = Task.Run(() => ShaderImporter.Check(file, text, assets));
    }

    // The first error (else warning) on its line and in the toolbar; nothing if the text compiles cleanly.
    private void Show()
    {
        ShaderDiagnostic? first = Diagnostics.FirstOrDefault(each => each.IsError) ?? Diagnostics.FirstOrDefault();
        Editor.ErrorLine = first is { IsError: true, Line: { } line } ? line : null;
        string shown = first is null ? ""
            : first.Line is { } at ? $"Line {at + 1}: {(first.IsError ? "" : "warning: ")}{first.Message}"
            : first.Message;
        _problem.Text = shown;
        _problem.ToolTip = string.Join('\n', Diagnostics.Select(each => each.Message));
    }

    private static string TitleOf(Shell shell, AssetId asset) => System.IO.Path.GetFileName(shell.Database?.Find(asset)?.Path ?? "?");

    private static string? ReadText(string file)
    {
        try
        {
            return File.Exists(file) ? File.ReadAllText(file) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>One thing Slang said: an error or warning, on a 0-based line of the file (null if elsewhere, or none).</summary>
internal sealed record ShaderDiagnostic(bool IsError, int? Line, string Message)
{
    /// <summary>
    /// Reads Slang's diagnostics: a heading (<c>error[E30015]: undefined
    /// identifier</c>), then where (<c>--&gt; path:14:9</c>) and the source
    /// quoted with a label under its carets, which is the message when there
    /// is one (it names what's wrong). Slang's older one-line form
    /// (<c>path(14): error 30015: …</c>) is read too. A diagnostic in another
    /// file (a module it imports) keeps that file's name and has no line here;
    /// text with no diagnostic in it (the compiler's own complaints) is one error.
    /// </summary>
    internal static IReadOnlyList<ShaderDiagnostic> Read(string errors, string warnings, string file)
    {
        List<ShaderDiagnostic> read = [];
        foreach ((string text, bool fromErrors) in new[] { (errors, true), (warnings, false) })
        {
            int found = read.Count;
            Pending? pending = null;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                string trimmed = line.TrimStart();
                if (Heading(trimmed) is { } heading)
                {
                    Flush(pending, read, file);
                    pending = heading;
                }
                else if (pending is not null && trimmed.StartsWith("--> ", StringComparison.Ordinal))
                {
                    (pending.Path, pending.Number) = Where(trimmed[4..]);
                }
                else if (pending is not null && pending.Label is null && trimmed.StartsWith('|') && trimmed.TrimStart('|', ' ').StartsWith('^'))
                {
                    string label = trimmed.TrimStart('|', ' ').TrimStart('^', '-', '~').Trim();
                    pending.Label = label.Length > 0 ? label : null;
                }
                else if (OneLine(line) is { } old)
                {
                    Flush(pending, read, file);
                    pending = null;
                    Flush(old, read, file);
                }
            }
            Flush(pending, read, file);
            if (read.Count == found && fromErrors && text.Trim().Length > 0)
            {
                read.Add(new ShaderDiagnostic(true, null, text.Trim().Split('\n')[^1].Trim()));
            }
        }
        return read;
    }

    private sealed class Pending(bool isError, string message)
    {
        public bool IsError { get; } = isError;
        public string Message { get; } = message;
        public string? Label { get; set; }
        public string? Path { get; set; }
        public int Number { get; set; }
    }

    // "error[E30015]: undefined identifier", "fatal error[E40003]: …", "warning[E…]: …".
    private static Pending? Heading(string line)
    {
        bool fatal = line.StartsWith("fatal ", StringComparison.Ordinal);
        string rest = fatal ? line[6..] : line;
        bool isError = rest.StartsWith("error[", StringComparison.Ordinal);
        if (!isError && !rest.StartsWith("warning[", StringComparison.Ordinal))
        {
            return null;
        }
        int colon = rest.IndexOf("]: ", StringComparison.Ordinal);
        return colon < 0 ? null : new Pending(isError, rest[(colon + 3)..].Trim());
    }

    // "path:14:9" (the path may have a drive's colon): the path and the 1-based line.
    private static (string? Path, int Number) Where(string at)
    {
        string[] parts = at.Trim().Split(':');
        for (int numbers = Math.Min(2, parts.Length - 1); numbers >= 1; --numbers)
        {
            if (int.TryParse(parts[^numbers], out int number) && (numbers == 1 || int.TryParse(parts[^1], out _)))
            {
                return (string.Join(':', parts[..^numbers]), number);
            }
        }
        return (null, 0);
    }

    // "path(14): error 30015: …" or "path(14,9): warning …".
    private static Pending? OneLine(string line)
    {
        int close = line.IndexOf("): ", StringComparison.Ordinal);
        int open = close < 0 ? -1 : line.LastIndexOf('(', close);
        if (open < 0 || !int.TryParse(line[(open + 1)..close].Split(',')[0], out int number))
        {
            return null;
        }
        string rest = line[(close + 3)..];
        bool isError = rest.StartsWith("error", StringComparison.Ordinal) || rest.StartsWith("fatal", StringComparison.Ordinal);
        if (!isError && !rest.StartsWith("warning", StringComparison.Ordinal))
        {
            return null; // a note
        }
        int colon = rest.IndexOf(": ", StringComparison.Ordinal);
        return new Pending(isError, colon < 0 ? rest : rest[(colon + 2)..]) { Path = line[..open], Number = number };
    }

    private static void Flush(Pending? pending, List<ShaderDiagnostic> read, string file)
    {
        if (pending is null)
        {
            return;
        }
        string message = pending.Label ?? pending.Message;
        if (pending.Path is not { } path)
        {
            read.Add(new ShaderDiagnostic(pending.IsError, null, message));
            return;
        }
        bool here = file.Length > 0 && (SamePath(path, file) || System.IO.Path.GetFileName(path) == System.IO.Path.GetFileName(file));
        read.Add(new ShaderDiagnostic(pending.IsError, here ? pending.Number - 1 : null,
            here ? message : $"{System.IO.Path.GetFileName(path)} line {pending.Number}: {message}"));
    }

    private static bool SamePath(string a, string b)
    {
        try
        {
            return string.Equals(System.IO.Path.GetFullPath(a), System.IO.Path.GetFullPath(b),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
