using System.Diagnostics;
using System.Formats.Tar;
using System.Text;
using System.Text.Json;
using Crucible.Assets;

namespace Crucible.Editor;

/// <summary>
/// A package built on the other machine (ADR 0146): the project sent there,
/// only what changed since the last time; Build run there by its Crucible,
/// which must be this same build (<see cref="CrucibleVersion.Build"/>),
/// without a GPU; and the package brought back where Build would have put
/// it here. The machine is reached with the user's own OpenSSH and keys
/// (or WSL, or this machine for the checks); what crosses is tar streams,
/// which Linux, Windows 10+, and macOS all have (macOS's is bsdtar, which
/// reads the pax archives sent), and the Crucible editor there does the
/// rest.
/// </summary>
/// <remarks>
/// There, each project has a folder of its own in the machine's
/// <see cref="RemoteMachine.Folder"/>, named after it and where it is here,
/// whose Cache (imports done once) stays between builds. <c>Sync.json</c>
/// in it lists what was sent, by hash; Cache and Build are never sent.
/// </remarks>
internal sealed class RemoteBuild(RemoteMachine machine, Action<string> log)
{
    /// <summary>What was sent last, in the project's folder there.</summary>
    public const string SyncFile = "Sync.json";

    /// <summary>What a send carries beside the files: the new list, and what to delete. The editor there applies it.</summary>
    public const string SyncFolder = ".crucible-sync";

    private bool _windows; // the other machine's

    /// <summary>The other machine's Crucible build and platform, or why it can't be reached.</summary>
    public (string? Build, PackagePlatform Platform, string? Problem) Identify()
    {
        if (machine.Host.Length == 0 || machine.Editor.Length == 0)
        {
            return (null, default, "the other machine isn't set: its host, and its Crucible editor there");
        }
        (int code, byte[] output, string error) = Run($"{machine.Editor} --no-gpu --game-arg identify=1");
        string text = Encoding.UTF8.GetString(output);
        string? line = text.Split('\n').Select(part => part.Trim()).FirstOrDefault(part => part.StartsWith("crucible-build ", StringComparison.Ordinal));
        string[] parts = line?.Split(' ') ?? [];
        if (parts.Length < 3 || !Enum.TryParse(parts[2], out PackagePlatform platform))
        {
            string why = (error + text).Trim().Split('\n').LastOrDefault()?.Trim() ?? "";
            return (null, default, $"its Crucible didn't answer ({(code == 0 ? "no build identity" : $"exit code {code}")}" +
                                   $"{(why.Length > 0 ? ": " + why : "")})");
        }
        _windows = platform == PackagePlatform.Windows;
        return (parts[1], platform, null);
    }

    /// <summary>
    /// Builds the project's package for <paramref name="platform"/> on the
    /// other machine into <paramref name="folder"/> here, waiting for it.
    /// </summary>
    public PackageResult Package(Project project, PackagePlatform platform, string folder)
    {
        PackageResult Failed(string error) => new(false, folder, [error], null, 0);
        (string? build, PackagePlatform there, string? problem) = Identify();
        if (problem is not null)
        {
            return Failed($"can't reach the other machine ({machine.Host}): {problem}");
        }
        if (there != platform)
        {
            return Failed($"the other machine ({machine.Host}) is {there.DisplayName()}, not {platform.DisplayName()}");
        }
        if (build != CrucibleVersion.Build)
        {
            return Failed($"the other machine's Crucible is another build ({build}; this is {CrucibleVersion.Build}): " +
                          "build the same engine there");
        }
        string remote = Join(machine.Folder, $"{GameBuilder.Sanitize(project.Name)}-{ContentHash.Of(Encoding.UTF8.GetBytes(project.Root))[..8]}");
        if (Run(_windows ? $"if not exist {Quote(remote)} mkdir {Quote(remote)}" : $"mkdir -p {Quote(remote)}").Code != 0)
        {
            return Failed($"can't make {remote} on the other machine");
        }

        // What changed since the last send, by hash.
        Dictionary<string, string> sent = SentBefore(remote);
        Dictionary<string, string> now = Files(project.Root);
        List<string> changed = [.. now.Where(file => sent.GetValueOrDefault(file.Key) != file.Value).Select(file => file.Key)];
        List<string> deleted = [.. sent.Keys.Where(file => !now.ContainsKey(file))];
        log($"Sending {changed.Count} files changed since the last build to {machine.Host}{(deleted.Count > 0 ? $", {deleted.Count} deleted" : "")}…");
        (int sendCode, _, string sendError) = Run($"tar -xf - -C {Quote(remote)}", input =>
        {
            using TarWriter tar = new(input, TarEntryFormat.Pax, leaveOpen: true);
            foreach (string file in changed)
            {
                tar.WriteEntry(Path.Combine(project.Root, file.Replace('/', Path.DirectorySeparatorChar)), file);
            }
            Entry(tar, $"{SyncFolder}/{SyncFile}", JsonSerializer.SerializeToUtf8Bytes(now, SyncJson.Default.DictionaryStringString));
            Entry(tar, $"{SyncFolder}/delete.txt", Encoding.UTF8.GetBytes(string.Join("\n", deleted)));
        });
        if (sendCode != 0)
        {
            return Failed($"sending the project to {machine.Host} failed: {sendError.Trim()}");
        }

        // Built there, without a GPU.
        string package = Join(remote, "Build", "Package");
        log($"Building {project.Name} for {platform.DisplayName()} on {machine.Host}…");
        (int buildCode, byte[] built, string buildError) = Run(
            $"{machine.Editor} --no-gpu --project {Quote(Join(remote, Path.GetFileName(project.ProjectFilePath)))} --build {Quote(package)}");
        string[] lines = [.. (Encoding.UTF8.GetString(built) + buildError).Split('\n').Select(line => line.TrimEnd('\r'))
            .Where(line => line.Length > 0)];
        foreach (string line in lines)
        {
            log($"[{machine.Host}] {line}");
        }
        if (buildCode != 0)
        {
            return Failed($"the build on {machine.Host} failed: {lines.LastOrDefault(line => line.Contains("can't", StringComparison.Ordinal)) ?? lines.LastOrDefault() ?? $"exit code {buildCode}"}");
        }

        // Brought back, replacing the last.
        string staging = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + ".fetching";
        if (Directory.Exists(staging))
        {
            Directory.Delete(staging, recursive: true);
        }
        Directory.CreateDirectory(staging);
        (int fetchCode, _, string fetchError) = Run($"tar -cf - -C {Quote(package)} .", output: stream => TarFile.ExtractToDirectory(stream, staging, overwriteFiles: true));
        if (fetchCode != 0)
        {
            Directory.Delete(staging, recursive: true);
            return Failed($"bringing the package back from {machine.Host} failed: {fetchError.Trim()}");
        }
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
        Directory.Move(staging, folder);
        long size = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length);
        return new PackageResult(true, folder, [], null, size);
    }

    // What the last send listed: Sync.json in the project's folder there; none the first time.
    private Dictionary<string, string> SentBefore(string remote)
    {
        Dictionary<string, string> sent = [];
        Run($"tar -cf - -C {Quote(remote)} {SyncFile}", output: stream =>
        {
            using TarReader reader = new(stream, leaveOpen: true);
            while (reader.GetNextEntry() is { } entry)
            {
                if (entry.Name.TrimStart('.', '/') == SyncFile && entry.DataStream is { } data)
                {
                    sent = JsonSerializer.Deserialize(data, SyncJson.Default.DictionaryStringString) ?? [];
                }
            }
        });
        return sent;
    }

    /// <summary>
    /// The project's files to send, by path ("Assets/Models/Walker.gltf")
    /// and content hash: all but the Cache, Build, and hidden ones, and what
    /// a send itself leaves.
    /// </summary>
    internal static Dictionary<string, string> Files(string root)
    {
        Dictionary<string, string> files = new(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            string top = relative.Split('/')[0];
            if (top is "Cache" or "Build" or SyncFile or SyncFolder || relative.Split('/').Any(part => part.StartsWith('.')) ||
                relative.Contains(".tmp-", StringComparison.Ordinal))
            {
                continue;
            }
            files[relative] = ContentHash.OfFile(file);
        }
        return files;
    }

    /// <summary>
    /// The other machine's side of a send, as its editor opens the project
    /// (<see cref="NoGpuBuild"/>): the files the send lists as deleted
    /// deleted, and its list kept as <see cref="SyncFile"/>.
    /// </summary>
    internal static void Apply(string projectFolder)
    {
        string sync = Path.Combine(projectFolder, SyncFolder);
        if (!Directory.Exists(sync))
        {
            return;
        }
        string root = Path.GetFullPath(projectFolder);
        string deleted = Path.Combine(sync, "delete.txt");
        foreach (string relative in File.Exists(deleted) ? File.ReadAllLines(deleted) : [])
        {
            string file = Path.GetFullPath(Path.Combine(root, relative.Trim()));
            if (relative.Trim().Length > 0 && file.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(file))
            {
                File.Delete(file);
            }
        }
        string list = Path.Combine(sync, SyncFile);
        if (File.Exists(list))
        {
            File.Move(list, Path.Combine(root, SyncFile), overwrite: true);
        }
        Directory.Delete(sync, recursive: true);
    }

    private static void Entry(TarWriter tar, string name, byte[] bytes)
    {
        PaxTarEntry entry = new(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(bytes) };
        tar.WriteEntry(entry);
    }

    private string Join(params string[] parts) => string.Join(_windows ? "\\" : "/", parts.Select(part => part.TrimEnd('/', '\\')));

    // Quoted for the shell there: cmd and sh both take double quotes.
    private static string Quote(string path) => $"\"{path}\"";

    /// <summary>
    /// Runs a command on the other machine: through ssh, wsl.exe, or this
    /// machine's shell. <paramref name="input"/> writes its standard input;
    /// <paramref name="output"/> reads its standard output (else it's returned).
    /// </summary>
    private (int Code, byte[] Output, string Error) Run(string command, Action<Stream>? input = null, Action<Stream>? output = null)
    {
        ProcessStartInfo start = machine.Host switch
        {
            "local" when OperatingSystem.IsWindows() => new ProcessStartInfo("cmd.exe") { Arguments = $"/d /s /c \"{command}\"" },
            "local" => new ProcessStartInfo("sh") { ArgumentList = { "-c", command } },
            "wsl" => new ProcessStartInfo("wsl.exe") { ArgumentList = { "-e", "sh", "-c", command } },
            _ => new ProcessStartInfo("ssh") { ArgumentList = { "-o", "BatchMode=yes", machine.Host, command } },
        };
        start.RedirectStandardInput = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        Process process;
        try
        {
            process = Process.Start(start) ?? throw new InvalidOperationException($"{start.FileName} didn't start");
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return (-1, [], $"{start.FileName} can't be run: {exception.Message}");
        }
        using (process)
        {
            Task<string> error = process.StandardError.ReadToEndAsync();
            Task<byte[]> read = Task.Run(() =>
            {
                if (output is not null)
                {
                    try
                    {
                        output(process.StandardOutput.BaseStream);
                    }
                    catch (Exception exception) when (exception is IOException or InvalidDataException or JsonException)
                    {
                        // A broken stream: the exit code says so.
                    }
                    // The rest read, so the command never waits on a full pipe.
                    try
                    {
                        process.StandardOutput.BaseStream.CopyTo(Stream.Null);
                    }
                    catch (Exception exception) when (exception is IOException or ObjectDisposedException)
                    {
                        // Closed already.
                    }
                    return Array.Empty<byte>();
                }
                using MemoryStream all = new();
                process.StandardOutput.BaseStream.CopyTo(all);
                return all.ToArray();
            });
            try
            {
                input?.Invoke(process.StandardInput.BaseStream);
            }
            catch (IOException)
            {
                // It stopped reading: its exit code and errors say why.
            }
            process.StandardInput.Close();
            process.WaitForExit();
            return (process.ExitCode, read.Result, error.Result);
        }
    }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class SyncJson : System.Text.Json.Serialization.JsonSerializerContext;
