using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NexusAndroid;

/// <summary>Helper files the engine needs on this PC, outside the binary: Google's Platform Tools (adb) when none is
/// installed, and the pinned scrcpy server (pinch zoom). Both are verified against published digests.</summary>
public static class Tools
{
    public const string Repository = "https://dl.google.com/android/repository/";
    public const string Manifest = Repository + "repository2-3.xml";  // read by sdkmanager: version, size, SHA-1
    public const string ScrcpyVersion = "5.1";
    public const string ScrcpySha256 = "7ADB82C9634E015DF3B34D7EEF44A2A0FDE4CD2A5D302A886E438E47F15C1739";
    private const long ManifestMax = 8L * 1024 * 1024, ArchiveMax = 64L * 1024 * 1024;

    public static string Home => Environment.GetEnvironmentVariable("USERPROFILE") is { Length: > 0 } home ? home : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static string Folder => Path.Join(Home, ".nexus", "nexus-android", "tools");
    public static string Scrcpy => Path.Join(Folder, "scrcpy-server-v" + ScrcpyVersion);

    /// <summary>Removes the files of <paramref name="folder"/> matching a pattern, but the one to keep. A file held open
    /// goes at a later use.</summary>
    internal static void DeleteUnused(string folder, string pattern, string keep = "")
    {
        foreach (var file in Directory.EnumerateFiles(folder, pattern).Where(f => !f.Equals(keep, StringComparison.OrdinalIgnoreCase)).ToList())
            try
            {
                File.Delete(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* in use: next time */ }
    }

    /// <summary>adb downloaded by this tool earlier (tools\platform-tools-&lt;version&gt;), newest version first.</summary>
    public static string? Downloaded()
    {
        if (!Directory.Exists(Folder))
            return null;
        return Directory.EnumerateDirectories(Folder, "platform-tools*")
            .Select(d => (Dir: d, Version: VersionOf(Path.GetFileName(d))))
            .OrderByDescending(d => d.Version)
            .Select(d => Path.Join(d.Dir, "adb.exe")).FirstOrDefault(File.Exists);
    }

    private static Version VersionOf(string name) =>
        Version.TryParse(name.Replace("platform-tools-", "", StringComparison.Ordinal), out var v) ? v : new Version(0, 0);

    /// <summary>(url, sha1, size, version) of the stable Windows Platform Tools archive in Google's SDK manifest.</summary>
    public static (string Url, string Sha1, long Size, string Version) Latest(string manifest)
    {
        var root = XDocument.Parse(manifest);
        foreach (var package in root.Descendants().Where(e => e.Name.LocalName == "remotePackage" && (string?)e.Attribute("path") == "platform-tools"))
        {
            var channel = package.Elements().FirstOrDefault(e => e.Name.LocalName == "channelRef");
            if (channel is not null && (string?)channel.Attribute("ref") != "channel-0")
                continue;
            var revision = package.Elements().FirstOrDefault(e => e.Name.LocalName == "revision");
            string Part(string name) => revision?.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() is { Length: > 0 } v ? v : "0";
            var version = revision is null ? "0" : $"{Part("major")}.{Part("minor")}.{Part("micro")}";
            foreach (var archive in package.Descendants().Where(e => e.Name.LocalName == "archive" && e.Elements().FirstOrDefault(h => h.Name.LocalName == "host-os")?.Value.Trim() == "windows"))
            {
                var complete = archive.Elements().FirstOrDefault(e => e.Name.LocalName == "complete");
                string? Field(string name) => complete?.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim();
                var (url, sha1, size) = (Field("url"), Field("checksum"), Field("size"));
                if (url is { Length: > 0 } && sha1 is { Length: 40 } && long.TryParse(size, out var bytes) && !url.Contains('/') && url.EndsWith(".zip", StringComparison.Ordinal))
                    return (Repository + url, sha1.ToLowerInvariant(), bytes, version);
            }
        }
        throw new InvalidDataException("No stable Windows Platform Tools archive in the SDK repository manifest");
    }

    /// <summary>How long a download may bring nothing: the client's own timeout ends with the headers (settable for tests).</summary>
    internal static TimeSpan Stall { get; set; } = TimeSpan.FromSeconds(30);

    internal static byte[] Get(HttpClient http, string url, long limit)
    {
        using var response = http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > limit)
            throw new InvalidDataException($"{url}: larger than expected");
        using var stream = response.Content.ReadAsStream();
        using var copy = new MemoryStream();
        var chunk = new byte[81920];
        using var stalled = new CancellationTokenSource();
        try
        {
            while (true)
            {
                stalled.CancelAfter(Stall);
                var read = stream.ReadAsync(chunk, stalled.Token).AsTask().GetAwaiter().GetResult();
                if (read == 0)
                    return copy.ToArray();
                copy.Write(chunk, 0, read);
                if (copy.Length > limit)
                    throw new InvalidDataException($"{url}: larger than expected");
            }
        }
        catch (OperationCanceledException)
        {
            throw new IOException($"{url}: no data for {Stall.TotalSeconds:0} s");
        }
    }

    private static HttpClient Client() => new(new SocketsHttpHandler { AllowAutoRedirect = true }) { Timeout = TimeSpan.FromSeconds(120), DefaultRequestHeaders = { { "User-Agent", "NexusAndroid/" + Program.Version } } };

    /// <summary>adb already on this PC (NEXUS_ANDROID_ADB, PATH, SDK, winget, earlier download), else Google's
    /// official Platform Tools, downloaded with their published size and SHA-1 checked (NEXUS_ANDROID_ADB_DOWNLOAD=0:
    /// never).</summary>
    public static string FindOrFetchAdb(Action<string> say)
    {
        if (Environment.GetEnvironmentVariable("NEXUS_ANDROID_ADB") is { Length: > 0 } set && File.Exists(set))
            return set;
        if (AdbClient.FindAdb() is { } found)
            return found;
        if (Environment.GetEnvironmentVariable("NEXUS_ANDROID_ADB_DOWNLOAD")?.Trim().ToLowerInvariant() is "0" or "off" or "false" or "no")
            throw new IOException("adb not found and NEXUS_ANDROID_ADB_DOWNLOAD=0: install Google's Platform Tools (winget install Google.PlatformTools), then run setup again.");
        using var http = Client();
        return FetchAdb(http, say);
    }

    /// <summary>Every failure of the download (manifest, archive, extraction) is an IOException that says what to do.</summary>
    internal static string FetchAdb(HttpClient http, Action<string> say)
    {
        try
        {
            return Download(http, say);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or System.Xml.XmlException or TaskCanceledException or UnauthorizedAccessException)
        {
            throw new IOException($"adb not found and the automatic download failed ({e.Message}): install Google's Platform Tools (winget install Google.PlatformTools), then run setup again.", e);
        }
    }

    private static string Download(HttpClient http, Action<string> say)
    {
        var (url, sha1, size, version) = Latest(Encoding.UTF8.GetString(Get(http, Manifest, ManifestMax)));
        var target = Path.Join(Folder, "platform-tools-" + version);
        if (File.Exists(Path.Join(target, "adb.exe")))
            return Path.Join(target, "adb.exe");
        say($"Downloading Google's Android Platform Tools {version} ({size / 1_000_000} MB) from {url} ...");
        var data = Get(http, url, ArchiveMax);
        // Google's repository manifest publishes only SHA-1 (with the size) for this archive: it is the checksum we can check.
#pragma warning disable CA5350
        if (data.LongLength != size || Convert.ToHexStringLower(SHA1.HashData(data)) != sha1)
#pragma warning restore CA5350
            throw new IOException("archive rejected: it does not match the size and SHA-1 published by Google");
        var part = Path.Join(Folder, $"platform-tools.{Environment.ProcessId}.part");
        try
        {
            if (Directory.Exists(part))
                Directory.Delete(part, true);
            Directory.CreateDirectory(part);
            using (var archive = new ZipArchive(new MemoryStream(data)))
                archive.ExtractToDirectory(part);  // rejects entries outside the folder
            var inner = Path.Join(part, "platform-tools");
            if (!File.Exists(Path.Join(inner, "adb.exe")))
                throw new InvalidDataException("adb.exe missing from the archive");
            if (!File.Exists(Path.Join(target, "adb.exe")))
            {
                if (Directory.Exists(target))
                    Directory.Delete(target, true);
                Directory.Move(inner, target);
            }
        }
        finally
        {
            try
            {
                if (Directory.Exists(part))
                    Directory.Delete(part, true);
            }
            catch (IOException) { /* best-effort cleanup of the partial download */ }
        }
        say($"Platform Tools {version} installed in {target}.");
        return Path.Join(target, "adb.exe");
    }

    /// <summary>Pinned scrcpy server (Genymobile, Apache 2.0): kept only when its SHA-256 is the published one.</summary>
    public static bool EnsureScrcpy(Action<string> say)
    {
        if (File.Exists(Scrcpy) && Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Scrcpy))) == ScrcpySha256)
            return true;
        try
        {
            using var http = Client();
            var data = Get(http, $"https://github.com/Genymobile/scrcpy/releases/download/v{ScrcpyVersion}/scrcpy-server-v{ScrcpyVersion}", 4L * 1024 * 1024);
            if (Convert.ToHexString(SHA256.HashData(data)) != ScrcpySha256)
            {
                say("scrcpy server: unexpected SHA-256, file rejected (pinch zoom unavailable).");
                return false;
            }
            Directory.CreateDirectory(Folder);
            var temporary = Scrcpy + ".download";
            File.WriteAllBytes(temporary, data);
            File.Move(temporary, Scrcpy, true);
            say($"scrcpy server v{ScrcpyVersion} verified.");
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or TaskCanceledException or UnauthorizedAccessException)
        {
            say($"scrcpy server not downloaded ({e.Message}); pinch zoom stays unavailable until setup runs again.");
            return false;
        }
    }
}

/// <summary>Declares the server to the AI apps found on this PC: an stdio entry running the stable launcher
/// (~\.nexus\nexus-android\NexusAndroid.exe, a copy of this executable put in place by setup) with --mcp.
/// Claude Code: nothing when a nexus-android plugin is enabled, else `claude mcp add --scope user` (or ~/.claude.json).
/// Claude Desktop: claude_desktop_config.json (classic and Store installs). Codex: [mcp_servers.nexus-android] of
/// config.toml, unless a nexus-android plugin is enabled. Antigravity: the ~/.gemini/config/plugins/nexus-android
/// plugin (guide and server), never an entry in the global mcp_config.json (an old entry of ours is removed there).
/// An entry of ours (NexusAndroid.exe, or the former uvx nexus-android) is replaced; one written otherwise is kept.
/// Each file is backed up to ~/.nexus/nexus-android/backups first, then written atomically.</summary>
public static class Register
{
    public const string Name = "nexus-android";
    public const string Kept = "kept (an entry of yours already exists)";
    public const string Plugin = "provided by the nexus-android plugin";
    public static readonly string[] Apps = ["claude-code", "claude-desktop", "codex", "antigravity"];

    public static string Home { get; set; } = Tools.Home;  // settable for tests
    public static string Executable { get; set; } = Installed(Environment.ProcessPath ?? "NexusAndroid.exe");
    /// <summary>The stable launcher (~\.nexus\nexus-android\NexusAndroid.exe) is a copy of the program alone, without the files installed
    /// beside it: started from there, setup works for the version that engine.txt names.</summary>
    internal static string Installed(string running)
    {
        var state = Path.GetDirectoryName(Path.GetFullPath(running))!;
        var pointer = Path.Join(state, "engine.txt");
        if (!Path.GetFileName(state).Equals("nexus-android", StringComparison.OrdinalIgnoreCase) || !File.Exists(pointer))
            return running;
        var named = File.ReadAllText(pointer).Trim();
        var full = named.Length == 0 ? "" : Path.GetFullPath(named, state);
        if (File.Exists(full) && !full.Equals(Path.GetFullPath(running), StringComparison.OrdinalIgnoreCase))
            return full;
        // A pointer that an earlier setup left on the launcher itself: the newest version installed there.
        return OldVersions.Roots.Select(root => Path.Join(state, root)).Where(Directory.Exists).SelectMany(root => Directory.EnumerateDirectories(root))
            .Select(folder => Path.Join(folder, "NexusAndroid.exe")).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() ?? running;
    }
    /// <summary>Antigravity plugin files (plugin.json, logo, skill), shipped next to the executable.</summary>
    public static string PluginSource { get; set; } = Path.Join(Executable == Environment.ProcessPath ? AppContext.BaseDirectory : Path.GetDirectoryName(Executable), "plugin");

    /// <summary>The stable launcher setup put in place (InstallLauncher), or null: declarations then name Executable.</summary>
    public static string? Launcher { get; set; }

    /// <summary>The command written for the AI apps: the stable launcher when setup put it in place, else this executable.</summary>
    public static string Command => Launcher ?? Executable;

    public static JsonObject Entry() => new() { ["command"] = Command, ["args"] = new JsonArray("--mcp") };

    /// <summary>~\.nexus\nexus-android\NexusAndroid.exe: the path the AI apps' stdio entries name, the same across
    /// versions. A declaration naming releases\&lt;version&gt; (get.ps1) or native\&lt;fingerprint&gt; (install.ps1)
    /// broke once that folder was removed and an app kept the old entry (Claude Desktop's moved configuration,
    /// 16/12/2026: "nexus-android could not start").</summary>
    public static string StableLauncher => Path.Join(Home, ".nexus", "nexus-android", "NexusAndroid.exe");

    /// <summary>Copies this executable to the stable launcher when it runs from a version folder of
    /// ~\.nexus\nexus-android (releases\&lt;version&gt;, native\&lt;fingerprint&gt;), and returns the path to declare:
    /// the launcher, or this executable when it lives elsewhere (a portable copy keeps its own path). A running copy
    /// cannot be overwritten but can be renamed: the new one is staged beside it, then swapped in by ReplaceFile, the
    /// running one set aside as NexusAndroid.exe.old-&lt;guid&gt; and removed by a later setup once its session has
    /// ended. Sessions already started keep their engine.</summary>
    public static string InstallLauncher()
    {
        var state = Path.GetFullPath(Path.Join(Home, ".nexus", "nexus-android"));
        var source = Path.GetFullPath(Executable);
        var stable = StableLauncher;
        var relative = Path.GetRelativePath(state, source).Split(Path.DirectorySeparatorChar);
        if (relative.Length != 3 || !(relative[0].Equals("releases", StringComparison.OrdinalIgnoreCase) || relative[0].Equals("native", StringComparison.OrdinalIgnoreCase)))
            return source;
        if (!File.Exists(stable) || !SameContent(stable, source))
        {
            var staged = $"{stable}.{Guid.NewGuid():N}.new";
            try
            {
                File.Copy(source, staged);
                PastScanner(() =>
                {
                    if (File.Exists(stable))
                        File.Replace(staged, stable, Path.Join(state, $"NexusAndroid.exe.old-{Guid.NewGuid():N}"), true);
                    else
                        File.Move(staged, stable);
                });
            }
            finally
            {
                if (File.Exists(staged))
                    File.Delete(staged);
            }
        }
        foreach (var aside in Directory.EnumerateFiles(state, "NexusAndroid.exe.old-*"))
        {
            try
            {
                File.Delete(aside);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* its session still runs: a later setup */ }
        }
        return stable;
    }

    private static bool SameContent(string a, string b)
    {
        if (new FileInfo(a).Length != new FileInfo(b).Length)
            return false;
        using var first = File.OpenRead(a);
        using var second = File.OpenRead(b);
        return SHA256.HashData(first).AsSpan().SequenceEqual(SHA256.HashData(second));
    }

    /// <summary>A file just written is opened for a moment by antivirus and indexing services: a sharing or lock
    /// violation is waited out, at most 10 s; any other error, or a longer hold, fails.</summary>
    private static void PastScanner(Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (IOException e) when (attempt < 40 && (e.HResult & 0xFFFF) is 32 or 33)
            {
                Thread.Sleep(250);
            }
        }
    }

    /// <summary>~\.nexus\nexus-android\engine.txt: this install's executable, for the launcher of the Antigravity
    /// Marketplace plugin (scripts\start.cmd runs it with --bridge), which can only name its own folder and the user
    /// profile. Relative to ~\.nexus\nexus-android when the executable is inside (releases\&lt;version&gt; of get.ps1,
    /// native\&lt;fingerprint&gt; of install.ps1): plain ASCII that cmd.exe reads in any code page. Returns the file.</summary>
    public static string WriteEnginePointer()
    {
        var state = Path.Join(Home, ".nexus", "nexus-android");
        var file = Path.Join(state, "engine.txt");
        var relative = Path.GetRelativePath(state, Executable);
        var text = (Path.IsPathRooted(relative) || relative.StartsWith("..", StringComparison.Ordinal) ? Executable : relative) + "\r\n";
        if (!File.Exists(file) || File.ReadAllText(file) != text)
        {
            Directory.CreateDirectory(state);
            var temporary = file + ".nexus-tmp";
            File.WriteAllText(temporary, text, new UTF8Encoding(false));
            File.Move(temporary, file, true);
        }
        return file;
    }

    public static bool Ours(JsonNode? existing)
    {
        if (existing is null)
            return true;
        if (existing is not JsonObject entry)
            return false;
        var command = Path.GetFileName(entry["command"]?.ToString() ?? "").ToLowerInvariant();
        var args = entry["args"] is JsonArray a ? a.Select(x => x?.ToString() ?? "").ToList() : [];
        if (command == "nexusandroid.exe")
            return true;
        return command is "uvx" or "uvx.exe" && args.Any(x => Regex.IsMatch(x, @"\Anexus-android(==[\w.]+)?\z"));
    }

    /// <summary>An entry exactly as setup writes it: only command and args, args ["--mcp"], command this setup's own
    /// (Command), the stable launcher, or a former install of ~\.nexus\nexus-android (releases\&lt;version&gt;,
    /// native\&lt;fingerprint&gt;). Removal only touches that one: an entry the user customized (env, other args,
    /// disabled, a NexusAndroid.exe elsewhere) is kept.</summary>
    public static bool OwnExactEntry(JsonNode? existing)
    {
        if (existing is not JsonObject entry || entry.Count != 2 || entry["command"] is not JsonValue c || !c.TryGetValue<string>(out var command)
            || entry["args"] is not JsonArray { Count: 1 } args || args[0] is not JsonValue a || !a.TryGetValue<string>(out var arg) || arg != "--mcp"
            || !Path.IsPathFullyQualified(command))
            return false;
        string full, state;
        try
        {
            full = Path.GetFullPath(command);
            state = Path.GetFullPath(Path.Join(Home, ".nexus", "nexus-android"));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
        if (full.Equals(Path.GetFullPath(Command), StringComparison.OrdinalIgnoreCase) || full.Equals(Path.GetFullPath(StableLauncher), StringComparison.OrdinalIgnoreCase))
            return true;
        var relative = Path.GetRelativePath(state, full).Split(Path.DirectorySeparatorChar);
        return relative.Length == 3 && relative[0] is var folder && (folder.Equals("releases", StringComparison.OrdinalIgnoreCase) || folder.Equals("native", StringComparison.OrdinalIgnoreCase))
            && relative[2].Equals("NexusAndroid.exe", StringComparison.OrdinalIgnoreCase);
    }

    public static ISet<string> ParseApps(string text)
    {
        var names = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(n => n.ToLowerInvariant()).ToHashSet();
        var unknown = names.Except(Apps).Order().ToList();
        if (unknown.Count > 0)
            throw new ArgumentException($"unknown AI app {string.Join(", ", unknown)} (known: {string.Join(", ", Apps)})");
        return names;
    }

    private static void Backup(string path)
    {
        if (!File.Exists(path))
            return;
        var folder = Path.Join(Home, ".nexus", "nexus-android", "backups");
        Directory.CreateDirectory(folder);
        File.Copy(path, Path.Join(folder, $"{Path.GetFileName(Path.GetDirectoryName(path))}-{Path.GetFileName(path)}-{DateTime.Now:yyyyMMdd-HHmmss}"), true);
    }

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".nexus-tmp";
        File.WriteAllText(temporary, text.ReplaceLineEndings("\n"), new UTF8Encoding(false));
        File.Move(temporary, path, true);
    }

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static JsonObject ReadJson(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length == 0)
            return [];
        return JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8).TrimStart('﻿')) as JsonObject ?? throw new InvalidDataException($"{path}: not a JSON object");
    }

    /// <summary>Our entry brought up to date: the command and its arguments are setup's, what the user added beside them (env, disabled,
    /// a timeout) stays. An entry of the former Python package is replaced.</summary>
    private static JsonObject Merged(JsonNode? existing, JsonObject value)
    {
        if (existing is not JsonObject current || !Path.GetFileName(current["command"]?.ToString() ?? "").Equals("NexusAndroid.exe", StringComparison.OrdinalIgnoreCase))
            return value.DeepClone().AsObject();
        var merged = current.DeepClone().AsObject();
        foreach (var (key, wanted) in value)
            merged[key] = wanted?.DeepClone();
        return merged;
    }

    public static string SetJsonServer(string path, JsonObject value)
    {
        var data = ReadJson(path);
        if (data["mcpServers"] is not JsonObject servers)
            data["mcpServers"] = servers = [];
        if (!Ours(servers[Name]))
            return Kept;
        var entry = Merged(servers[Name], value);
        if (JsonNode.DeepEquals(servers[Name], entry))
            return "already declared";
        Backup(path);
        servers[Name] = entry;
        Write(path, data.ToJsonString(Indented) + "\n");
        return "declared";
    }

    private static string? OnPath(string name)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            foreach (var ext in new[] { ".exe", ".cmd", "" })
                try
                {
                    var candidate = Path.Join(dir.Trim(), name + ext);
                    if (File.Exists(candidate))
                        return candidate;
                }
                catch (ArgumentException) { /* PATH entry with invalid characters: skip it */ }
        return null;
    }

    public static bool ClaudePluginEnabled()
    {
        try
        {
            return ReadJson(Path.Join(Home, ".claude", "settings.json"))["enabledPlugins"] is JsonObject enabled
                && enabled.Any(p => p.Key.Split('@')[0] == Name && p.Value is JsonValue v && v.TryGetValue<bool>(out var on) && on);
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidDataException) { return false; }
    }

    public static string? ClaudeCode()
    {
        if (ClaudePluginEnabled())
            return Plugin;
        var config = Path.Join(Home, ".claude.json");
        var cli = OnPath("claude");
        if (cli is not null)
        {
            var current = File.Exists(config) ? ReadJson(config)["mcpServers"]?[Name] : null;
            if (!Ours(current))
                return Kept;
            var value = Entry();
            if (current is JsonObject c && JsonNode.DeepEquals(c["command"], value["command"]) && JsonNode.DeepEquals(c["args"], value["args"]))
                return "already declared";
            // The CLI knows nothing of what the user added to the entry: edited in place then.
            if (current is JsonObject custom && custom.Any(p => p.Key is not ("type" or "command" or "args") && p.Value is not JsonObject { Count: 0 }))
                return SetJsonServer(config, value);
            Run(cli, ["mcp", "remove", Name, "--scope", "user"]);
            var (code, output) = Run(cli, ["mcp", "add", Name, "--scope", "user", "--", Command, "--mcp"]);
            return code == 0 ? "declared" : "failed: " + output.Trim()[..Math.Min(200, output.Trim().Length)];
        }
        if (File.Exists(config))
        {
            var value = Entry();
            value.Insert(0, "type", "stdio");
            return SetJsonServer(config, value);
        }
        return null;
    }

    private static (int Code, string Output) Run(string file, string[] args)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args)
            start.ArgumentList.Add(a);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, error.Length > 0 ? error : output.Result);
    }

    public static List<string> ClaudeDesktop()
    {
        var roaming = Environment.GetEnvironmentVariable("APPDATA") is { Length: > 0 } r ? r : Path.Join(Home, "AppData", "Roaming");
        var local = Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } l ? l : Path.Join(Home, "AppData", "Local");
        // Classic install; Store (MSIX): former AppData redirected into the package, then %LOCALAPPDATA%\Claude-Data\<package>.
        // A folder Claude left keeps only a `.user-data-left.<package>` marker: skipped.
        var folders = new List<string> { Path.Join(roaming, "Claude") };
        var packages = Path.Join(local, "Packages");
        if (Directory.Exists(packages))
            folders.AddRange(Directory.EnumerateDirectories(packages, "*Claude_*").Select(p => Path.Join(p, "LocalCache", "Roaming", "Claude")).Order(StringComparer.Ordinal));
        var data = Path.Join(local, "Claude-Data");
        if (Directory.Exists(data))
            folders.AddRange(Directory.EnumerateDirectories(data).Order(StringComparer.Ordinal));
        // The Claude app's Code tab loads this file AND the Claude Code plugins: with the nexus-android plugin on, an
        // entry here gave every session two servers (18/12/2026), and one the user removed came back at the next
        // update. Then our own entry is removed and none is written.
        bool plugin = ClaudePluginEnabled();
        return folders.Where(f => Directory.Exists(f) && !Directory.EnumerateFiles(f, ".user-data-left.*").Any())
            .Select(f => plugin ? RemoveOwnJsonServer(Path.Join(f, "claude_desktop_config.json")) : SetJsonServer(Path.Join(f, "claude_desktop_config.json"), Entry())).ToList();
    }

    public const string CodePlugin = "provided by the nexus-android plugin of Claude Code, which the Claude app loads";

    /// <summary>Our own entry of <paramref name="path"/> removed (backed up first); an entry written otherwise is kept.</summary>
    public static string RemoveOwnJsonServer(string path)
    {
        var data = ReadJson(path);
        if (data["mcpServers"] is not JsonObject servers || servers[Name] is not { } current)
            return CodePlugin;
        if (!OwnExactEntry(current))
            return Kept;
        Backup(path);
        servers.Remove(Name);
        Write(path, data.ToJsonString(Indented) + "\n");
        return CodePlugin + " (our own entry removed)";
    }

    // [table] and [[table]] alike, a quoted key holding brackets included: each ends the table before it.
    private static readonly Regex TableHeader = new(@"^\s*\[{1,2}(?<name>(?:""(?:[^""\\\n]|\\.)*""|'[^'\n]*'|[^\[\]""'\n])+)\]{1,2}[ \t]*(#.*)?$", RegexOptions.Multiline);

    private static string Unquote(string key)
    {
        key = key.Trim();
        return key.Length >= 2 && key[0] is '"' or '\'' && key[^1] == key[0] ? key[1..^1] : key;
    }

    /// <summary>Dotted TOML table name split into keys (quoted keys may contain dots).</summary>
    public static List<string> TableKeys(string name) =>
        Regex.Matches(name, @"\s*(""[^""]*""|'[^']*'|[A-Za-z0-9_-]+)\s*(\.|$)").Select(m => Unquote(m.Groups[1].Value)).ToList();

    private static string? TomlString(string? value)
    {
        if (value is null)
            return null;
        value = value.Trim();
        if (value.StartsWith('\'') && value.IndexOf('\'', 1) is var end and > 0)
            return value[1..end];
        if (value.StartsWith('"'))
        {
            try
            {
                using var doc = JsonDocument.Parse(Regex.Match(value, @"\A""(?:[^""\\]|\\.)*""").Value);
                return doc.RootElement.GetString();
            }
            catch (JsonException) { return null; }
        }
        return null;
    }

    private static readonly string[] RouteKeys = ["url", "serverUrl", "httpUrl"];
    private static string Toml(string text) => EngineJson.RelaxedQuoted(text);

    /// <summary>Codex config.toml: tables ([name]) with their body, in file order; text before the first table first.</summary>
    private static List<(string? Name, string Text)> Tables(string text)
    {
        var parts = new List<(string?, string)>();
        var position = 0;
        string? current = null;
        foreach (Match match in TableHeader.Matches(text))
        {
            parts.Add((current, text[position..match.Index]));
            current = match.Groups["name"].Value;
            position = match.Index;
        }
        parts.Add((current, text[position..]));
        return parts;
    }

    /// <summary>The arguments of an entry, on one line or several: up to the bracket that closes them, never one inside a text.</summary>
    private static readonly Regex ArgsLine = new(@"(?m)^[ \t]*args[ \t]*=[ \t]*\[((?:""(?:[^""\\\n]|\\.)*""|'[^'\n]*'|#[^\n]*|[^\]""'#])*)\][ \t]*(?:#[^\n]*)?$");

    public static string? Codex()
    {
        var folder = Path.Join(Home, ".codex");
        if (!Directory.Exists(folder) && OnPath("codex") is null)
            return null;
        var config = Path.Join(folder, "config.toml");
        var text = File.Exists(config) ? File.ReadAllText(config, Encoding.UTF8).TrimStart('﻿').ReplaceLineEndings("\n") : "";
        // A table header never closed (`[broken`): the file is not TOML Codex can read; reported, never rewritten.
        if (text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith('[') && !l.Contains(']')) is { } broken)
            throw new InvalidDataException($"{config}: unreadable TOML (unclosed table header \"{broken}\")");
        var tables = Tables(text);
        foreach (var (name, body) in tables)
        {
            if (name is null)
                continue;
            var keys = TableKeys(name);
            if (keys.Count == 2 && keys[0] == "plugins" && keys[1].Split('@')[0] == Name && !Regex.IsMatch(body, @"(?m)^\s*enabled\s*=\s*false\b"))
                return Plugin;
        }
        string? command = null;
        var args = new List<string>();
        bool found = false, timed = false;
        foreach (var (name, body) in tables)
        {
            if (name is null || TableKeys(name) is not ["mcp_servers", var server] || server != Name)
                continue;
            found = true;
            command = TomlString(Regex.Match(body, @"(?m)^\s*command\s*=\s*(.+)$").Groups[1].Value);
            timed = Regex.IsMatch(body, $@"(?m)^\s*{CodexLongCallKey}\s*=");
            var list = ArgsLine.Match(body).Groups[1].Value;
            args = Regex.Matches(list, @"""(?:[^""\\]|\\.)*""|'[^']*'").Select(m => TomlString(m.Value) ?? "").ToList();
        }
        // Another form (inline table, dotted keys under [mcp_servers]): left as written.
        var otherForm = Regex.IsMatch(text, @"(?m)^\s*(mcp_servers\s*\.\s*)?[""']?nexus-android[""']?\s*(\.|=)");
        if (otherForm && !found)
            return "kept (entry written in a form this installer does not edit)";
        if (found && !Ours(new JsonObject { ["command"] = command ?? "", ["args"] = new JsonArray(args.Select(a => (JsonNode?)a).ToArray()) }))
            return Kept;
        var block = $"[mcp_servers.{Name}]\ncommand = {Toml(Command)}\nargs = [{Toml("--mcp")}]\nstartup_timeout_sec = 60\n";
        var longCalls = $"{CodexLongCallKey} = {LongCallSeconds}\n";
        if (found && timed && command == Command && args.SequenceEqual(["--mcp"]))
            return "already declared";
        var mine = tables.Where(t => t.Name is not null && TableKeys(t.Name) is ["mcp_servers", var s, ..] && s == Name).ToList();
        // One by one, never as a set: a file may repeat the same table (hooks).
        var kept = tables.Where(t => t.Name is null || !(TableKeys(t.Name) is ["mcp_servers", var other, ..] && other == Name)).Select(t => t.Text);
        // What the user added stays: the other lines of our own entry, and the tables under it (env).
        if (found && Path.GetFileName(command ?? "").Equals("NexusAndroid.exe", StringComparison.OrdinalIgnoreCase))
        {
            var own = ArgsLine.Replace(mine.First(t => TableKeys(t.Name!).Count == 2).Text, "").Split('\n').Skip(1).Where(l => l.Trim().Length > 0 && !Regex.IsMatch(l, @"^\s*(?:command|args|startup_timeout_sec)\s*=")).ToList();
            block += (timed ? "" : longCalls) + string.Concat(own.Select(l => l + "\n")) + string.Concat(mine.Where(t => TableKeys(t.Name!).Count > 2).Select(t => "\n" + t.Text.Trim('\n') + "\n"));
        }
        else
            block += longCalls;
        var rest = string.Concat(kept).TrimEnd('\n');
        var updated = rest + (rest.Trim().Length > 0 ? "\n\n" : "") + block;
        Backup(config);
        Write(config, updated);
        return "declared";
    }

    /// <summary>The daemon opens Antigravity's stale session id again (its client never initializes again after a 404)
    /// only when the address says ?agent=antigravity: a local route written before that tag (31/10) gets it, so
    /// Antigravity no longer sees "session not found" after each restart of the daemon. Another agent tag is kept.</summary>
    internal static bool TagAntigravityRoute(JsonObject route)
    {
        var changed = false;
        foreach (var key in RouteKeys)
        {
            if (!Uri.TryCreate(route[key]?.ToString(), UriKind.Absolute, out var url) || !url.IsLoopback)
                continue;
            var query = url.Query.TrimStart('?');
            if (query.Split('&').Any(part => part.StartsWith("agent=", StringComparison.OrdinalIgnoreCase)))
                continue;
            route[key] = new UriBuilder(url) { Query = query.Length == 0 ? "agent=antigravity" : query + "&agent=antigravity" }.Uri.ToString();
            changed = true;
        }
        return changed;
    }

    /// <summary>A file copy takes up to ten minutes: Antigravity gives up on a call after 180 s, Codex after 300, unless told otherwise.</summary>
    private const int LongCallSeconds = 900;
    private const string LongCallKey = "timeoutSeconds", CodexLongCallKey = "tool_timeout_sec";

    public static string? Antigravity()
    {
        var gemini = Path.Join(Home, ".gemini");
        if (!Directory.Exists(Path.Join(gemini, "antigravity")) && !Directory.Exists(Path.Join(gemini, "config")))
            return null;
        var root = Path.Join(gemini, "config");
        var target = Path.Join(root, "plugins", Name);
        var mcpFile = Path.Join(target, "mcp_config.json");
        var current = File.Exists(mcpFile) ? ReadJson(mcpFile)["mcpServers"]?[Name] : null;
        // A route to a local HTTP server (the shared daemon) is kept, only tagged ?agent=antigravity if it is not yet
        // (TagAntigravityRoute); the plugin's guide is still refreshed.
        // Antigravity reads the address under any of these keys; the local installer and NexusSystem write `url`.
        var shared = current is JsonObject route && RouteKeys.Any(key => Uri.TryCreate(route[key]?.ToString(), UriKind.Absolute, out var url) && url.IsLoopback);
        if (File.Exists(mcpFile) && !Ours(current) && !shared)
            return "kept (a nexus-android plugin of yours already exists)";
        if (!Directory.Exists(PluginSource))
            return $"failed: plugin files missing next to the executable ({PluginSource})";
        var changed = false;
        foreach (var file in Directory.EnumerateFiles(PluginSource, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var destination = Path.Join(target, Path.GetRelativePath(PluginSource, file));
            if (shared && Path.GetFullPath(destination) == Path.GetFullPath(mcpFile))
                continue;
            if (!File.Exists(destination) || !File.ReadAllBytes(destination).AsSpan().SequenceEqual(File.ReadAllBytes(file)))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination, true);
                changed = true;
            }
        }
        // Files the shipped plugin no longer has (an earlier .mcp.json of Claude Code's format, for example) go away;
        // mcp_config.json is the declaration, handled below.
        var shipped = Directory.EnumerateFiles(PluginSource, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(PluginSource, file)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories).ToList())
        {
            var relative = Path.GetRelativePath(target, file);
            if (relative.Equals("mcp_config.json", StringComparison.OrdinalIgnoreCase) || shipped.Contains(relative))
                continue;
            File.Delete(file);
            changed = true;
        }
        foreach (var dir in Directory.EnumerateDirectories(target, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
            if (!Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir);
        var declared = Merged(current, Entry());
        declared.TryAdd(LongCallKey, LongCallSeconds);
        if (!shared && !JsonNode.DeepEquals(current, declared))
        {
            Backup(mcpFile);
            Write(mcpFile, new JsonObject { ["mcpServers"] = new JsonObject { [Name] = declared } }.ToJsonString(Indented) + "\n");
            changed = true;
        }
        if (shared)
        {
            var data = ReadJson(mcpFile);
            if (data["mcpServers"]?[Name] is JsonObject kept && TagAntigravityRoute(kept) | kept.TryAdd(LongCallKey, LongCallSeconds))
            {
                Backup(mcpFile);
                Write(mcpFile, data.ToJsonString(Indented) + "\n");
                changed = true;
            }
        }
        var global = Path.Join(root, "mcp_config.json");  // old global entry of ours: duplicated tools with the plugin
        if (File.Exists(global))
        {
            var data = ReadJson(global);
            if (data["mcpServers"] is JsonObject servers && servers.TryGetPropertyValue(Name, out var entry) && Ours(entry))
            {
                Backup(global);
                servers.Remove(Name);
                Write(global, data.ToJsonString(Indented) + "\n");
            }
        }
        bool disabled;
        try
        {
            disabled = ReadJson(Path.Join(root, "config.json"))["plugins"]?[Name]?["enabled"] is JsonValue v && v.TryGetValue<bool>(out var on) && !on;
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidDataException or InvalidOperationException) { disabled = false; }
        return (changed ? "plugin" : "plugin (already installed)") + (disabled ? ", turned off in Antigravity's settings" : "");
    }

    /// <summary>Result per client found (absent ones are not listed); apps: only these AI apps (null: all).</summary>
    public static Dictionary<string, string> DeclareAll(ISet<string>? apps = null)
    {
        var wanted = apps ?? Apps.ToHashSet();
        var results = new Dictionary<string, string?>();
        foreach (var (app, client, declare) in new (string, string, Func<string?>)[] { ("claude-code", "Claude Code", ClaudeCode), ("codex", "Codex", Codex), ("antigravity", "Antigravity", Antigravity) })
        {
            if (!wanted.Contains(app))
                continue;
            try
            {
                results[client] = declare();
            }
            catch (Exception e) when (e is IOException or JsonException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { results[client] = "failed: " + e.Message; }
        }
        if (wanted.Contains("claude-desktop"))
        {
            try
            {
                var list = ClaudeDesktop();
                for (var i = 0; i < list.Count; i++)
                    results["Claude Desktop" + (i > 0 ? $" ({i + 1})" : "")] = list[i];
            }
            catch (Exception e) when (e is IOException or JsonException or InvalidDataException or UnauthorizedAccessException) { results["Claude Desktop"] = "failed: " + e.Message; }
        }
        return results.Where(r => r.Value is not null).ToDictionary(r => r.Key, r => r.Value!);
    }
}

/// <summary>`NexusAndroid.exe setup`: guided first connection in a terminal. adb found or downloaded, scrcpy server
/// verified, server declared to the AI apps found (Register), then the USB debugging steps shown and followed until
/// the phone answers; the phone is then registered for this PC.
/// Nexus pack (NEXUS_PACK=1, or --no-wait): no question and no wait for the phone, and a last line
/// `NEXUS_PACK_RESULT Client=state; …`. --no-register: no AI app touched; --apps claude-code,codex (or
/// NEXUS_PACK_TARGETS of the pack): only these AI apps. Exit code: 0 all ready, 1 adb or phone not ready, 2 an AI app
/// not configured, 3 both.</summary>
public static class Setup
{
    public const int PhoneFailed = 1, AppFailed = 2;
    /// <summary>adb lookup of setup (settable for tests).</summary>
    public static Func<Action<string>, string> FindAdb { get; set; } = Tools.FindOrFetchAdb;
    public const string FirstPlug =
        "1. On the phone: Settings > About phone (Samsung: About phone > Software information) > tap \"Build number\" 7 times, until \"Developer mode has been turned on\".\n" +
        "2. Settings > Developer options (Samsung: at the bottom of Settings) > turn on \"USB debugging\".\n" +
        "3. Plug the phone into this PC with a USB data cable (some cables only charge); if the phone asks what the USB connection is for, choose \"File transfer\".\n" +
        "4. On the phone, accept \"Allow USB debugging?\" (tick \"Always allow from this computer\").";
    public const string Unauthorized = "Phone plugged in but not authorized: accept \"Allow USB debugging?\" on its screen (tick \"Always allow from this computer\"). No prompt? Unlock the phone, unplug and plug the cable again; if it still does not show, Developer options > \"Revoke USB debugging authorizations\", then plug in again.";

    private static string Short(string result) =>
        result.StartsWith("failed", StringComparison.Ordinal) ? "failed" : result.StartsWith("kept", StringComparison.Ordinal) ? "kept"
        : result.StartsWith("provided by", StringComparison.Ordinal) || result.StartsWith("plugin", StringComparison.Ordinal) ? "plugin" : "declared";

    public static ISet<string>? AppsScope(string[] args)
    {
        var index = Array.IndexOf(args, "--apps");
        if (index >= 0)
        {
            var scope = index + 1 < args.Length ? args[index + 1] : "";
            return scope.Trim().Length > 0 ? Register.ParseApps(scope) : null;
        }
        if (Environment.GetEnvironmentVariable("NEXUS_PACK_TARGETS") is { } targets)
            return Register.ParseApps(targets);
        var apps = Environment.GetEnvironmentVariable("NEXUS_PACK_APPS") ?? "";
        return apps.Trim().Length > 0 ? Register.ParseApps(apps) : null;
    }

    public static int Run(string[] args, TimeSpan? wait = null)
    {
        var pack = Environment.GetEnvironmentVariable("NEXUS_PACK")?.Trim().ToLowerInvariant() is "1" or "true" or "yes";
        var noWait = pack || args.Contains("--no-wait");
        ISet<string>? apps;
        try
        {
            apps = AppsScope(args);
        }
        catch (ArgumentException e)
        {
            Console.WriteLine("setup: " + e.Message);
            return AppFailed;
        }
        Console.WriteLine($"NexusAndroid {Program.Version}: setup on this PC" + (noWait ? "" : " (Ctrl+C to stop)") + ".\n");
        // The engine pointer first: it depends on this install only, and get.ps1 removes older versions once it names
        // this one, so a setup that stops on adb never leaves the Marketplace launcher on a deleted folder.
        try
        {
            Register.WriteEnginePointer();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"Engine location not recorded ({e.Message}): the Antigravity Marketplace plugin will not find this install.");
        }
        // The stable launcher before any declaration: the AI apps get a path that survives the next update.
        Register.Launcher = null;
        try
        {
            Register.Launcher = Register.InstallLauncher();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"Stable launcher not updated ({e.Message}): the AI apps are given this version's own path.");
        }
        string adbPath;
        try
        {
            adbPath = FindAdb(Console.WriteLine);
        }
        catch (IOException e)
        {
            Console.WriteLine(e.Message);
            if (pack)
                Console.WriteLine("NEXUS_PACK_RESULT adb=failed");
            return PhoneFailed;
        }
        Console.WriteLine($"adb: {adbPath}");
        Tools.EnsureScrcpy(Console.WriteLine);
        Console.WriteLine();
        var failed = new List<string>();
        if (!args.Contains("--no-register"))
        {
            var results = Register.DeclareAll(apps);
            foreach (var (client, result) in results)
                Console.WriteLine($"{client}: {result}");
            Console.WriteLine(results.Count > 0 ? "Restart each AI app to load nexus-android.\n" : "No AI client found (Claude, Codex, Antigravity): install one, then run setup again.\n");
            failed = results.Where(r => r.Value.StartsWith("failed", StringComparison.Ordinal)).Select(r => r.Key).ToList();
            if (pack)
                Console.WriteLine("NEXUS_PACK_RESULT " + string.Join("; ", results.Select(r => $"{r.Key}={Short(r.Value)}")));
        }
        var appsCode = failed.Count > 0 ? AppFailed : 0;
        var appsLine = $"AI apps NOT configured: {string.Join(", ", failed)} (see above); fix it, then run setup again.";
        if (noWait)
        {
            if (!pack)
            {
                Console.WriteLine("Phone not checked (--no-wait): run `NexusAndroid.exe setup` to connect it.");
                if (failed.Count > 0)
                    Console.WriteLine(appsLine);
            }
            return appsCode;
        }
        var adb = new AdbClient(adbPath);
        var deadline = DateTime.UtcNow + (wait ?? TimeSpan.FromMinutes(15));
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };
        if (WaitForPhone(adb, deadline, Console.WriteLine, stop.Token) is not { } device)
        {
            if (stop.IsCancellationRequested)
                Console.WriteLine("\nStopped: phone NOT connected." + (failed.Count > 0 ? " " + appsLine : ""));
            else
            {
                Console.WriteLine("Phone NOT connected after 15 minutes: run `NexusAndroid.exe setup` again when it is plugged in.");
                if (failed.Count > 0)
                    Console.WriteLine(appsLine);
            }
            return PhoneFailed | appsCode;
        }
        Console.WriteLine($"Phone connected: {(device.Model.Length > 0 ? device.Model : device.Serial)} ({(device.IsUsb ? "USB" : "WI-FI")}), registered on this PC.");
        if (device.IsUsb)
            Console.WriteLine($"Without the cable: Developer options > Wireless debugging > Pair device with pairing code, then \"{adbPath}\" pair <ip>:<port> with the code shown (once per PC, same Wi-Fi).");
        if (failed.Count > 0)
        {
            Console.WriteLine(appsLine);
            return appsCode;
        }
        Console.WriteLine("Ready. Now ask your AI: \"Look at my phone and tell me what is on the screen.\"");
        return 0;
    }

    /// <summary>The phone once it is connected, asked for every 2 s; null at the deadline or when stopped. adb itself may
    /// fail meanwhile (its server starts slowly the first time): said, then asked again.</summary>
    internal static DeviceInfo? WaitForPhone(AdbClient adb, DateTime deadline, Action<string> say, CancellationToken stop)
    {
        static bool Expected(Exception e) => e is IOException or InvalidOperationException or TimeoutException;
        var shown = "";
        while (true)
        {
            string message;
            try
            {
                return adb.ConnectRemembered(scan: false);
            }
            catch (Exception e) when (Expected(e))
            {
                message = e.Message;
            }
            try
            {
                var states = adb.GetDevices().Select(d => d.State).ToHashSet();
                if (states.Contains("unauthorized"))
                    message = Unauthorized;
                else if (states.Count == 0)
                    message = "Waiting for the phone. Steps, once per PC:\n" + string.Join('\n', FirstPlug.Split('\n').Select(l => "  " + l));
            }
            catch (Exception e) when (Expected(e))
            {
                message = e.Message;
            }
            if (message != shown)
            {
                say(message + "\n");
                shown = message;
            }
            if (DateTime.UtcNow > deadline || stop.WaitHandle.WaitOne(2000))
                return null;
        }
    }
}
