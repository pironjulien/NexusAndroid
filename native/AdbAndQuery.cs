using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NexusAndroid;

public sealed record DeviceInfo(string Serial, string State, string Model, bool IsUsb);

/// <summary>adb ended with an error. Its own words may hold text of the phone or the agent's arguments, which no journal
/// keeps; <see cref="Cause"/> comes from a closed list and can be written as it is.</summary>
public interface IAdbFailure
{
    string Cause { get; }
}
/// <summary>An adb command ended with an error.</summary>
public sealed class AdbFailure(int exitCode, string words) : InvalidOperationException($"ADB failed (exit {exitCode}): {NativeSafety.Mask(words)}"), IAdbFailure
{
    public string Cause { get; } = Classify(exitCode, words);

    /// <summary>The cause of an ADB failure, also when another error wraps it; null for any other error.</summary>
    public static string? CauseOf(Exception? error)
    {
        for (; error is not null; error = error.InnerException)
            if (error is IAdbFailure failure)
                return failure.Cause;
        return null;
    }
    /// <summary>One of a fixed list of causes and the exit code, never adb's words.</summary>
    internal static string Classify(int exitCode, string words)
    {
        bool Says(string pattern) => Regex.IsMatch(words, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var exit = "exit " + exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var cause = Says(@"device unauthorized") ? "unauthorized"
            : Says(@"device offline") ? "offline"
            : Says(@"device [^\r\n]*not found|no devices") ? "device not found"
            : Says(@"more than one device") ? "several devices"
            : Says(@"cannot connect to daemon|failed to start daemon|failed to check server version") ? "adb server unreachable"
            : Says(@"protocol fault|connection reset|transport[^\r\n]*closed|error: closed") ? "link closed"
            : Says(@"can't find service") ? "unknown service"
            : Says(@"permission denied|permission denial|securityexception|operation not permitted") ? "permission denied"
            : Says(@"no space left") ? "no space"
            : Says(@"no such file or directory") ? "no such file"
            : null;
        return cause is null ? exit : cause + ", " + exit;
    }
    // "[ 4%] /sdcard/DCIM/photo.jpg": the progress adb prints, on the channel its error comes on too.
    private static readonly Regex Progress = new(@"^\s*\[\s*\d{1,3}%\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    /// <summary>What adb said went wrong: its error text, else its output, without transfer progress.</summary>
    internal static string Words(string error, string output)
    {
        static string Clean(string text) => string.Join('\n', text.Split('\r', '\n').Where(line => line.Trim().Length > 0 && !Progress.IsMatch(line)));
        return Clean(error) is { Length: > 0 } said ? said : Clean(output) is { Length: > 0 } printed ? printed : "adb gave no reason";
    }
}
/// <summary>Reading bytes through adb (exec-out) ended with an error.</summary>
public sealed class AdbReadFailure(int exitCode, string words) : IOException("ADB binary read failed: " + NativeSafety.Mask(words)), IAdbFailure
{
    public string Cause { get; } = AdbFailure.Classify(exitCode, words);
}

public partial class AdbClient
{
    private static readonly Regex DeviceLineRegex = new(@"^([a-zA-Z0-9_\.\:\-]+)\s+(device|offline|unauthorized|no permissions)\b([^\r\n]*)", RegexOptions.Multiline | RegexOptions.Compiled);

    /// <summary>adb the caller or NEXUS_ANDROID_ADB named: used as it is, never replaced by another copy.</summary>
    private readonly string? chosenAdb;
    private string? foundAdb;
    /// <summary>adb in use: the one given, NEXUS_ANDROID_ADB, else the one found (FindAdb). Looked up again while none is
    /// found (a copy downloaded after start is used at once) and when the copy in use has gone (its program was updated or
    /// removed while the engine runs).</summary>
    public string AdbPath
    {
        get
        {
            if (chosenAdb is not null)
                return chosenAdb;
            var known = foundAdb;
            return known is not null && File.Exists(known) ? known : (foundAdb = FindAdb()) ?? "adb.exe";
        }
    }
    public string? SelectedSerial
    {
        get;
        set
        {
            field = value;
            dropped &= value is null;
        }
    }
    // The phone in use was lost and none has been selected since: left to itself, adb.exe would hand the rest of the call to whichever
    // other device is plugged in.
    private bool dropped;
    private void NotToAnother()
    {
        if (dropped && string.IsNullOrEmpty(SelectedSerial))
            throw new IOException("Link to the phone lost: nothing sent");
    }
    public string ConnectionStatePath { get; }
    /// <summary>The adb server spoken to directly, null to run adb.exe for everything. Never set for an adb given by the
    /// caller, nor for a NEXUS_ANDROID_ADB that is not a Platform Tools copy sharing that server: such a program is
    /// the only one meant to answer.</summary>
    internal AdbServer? Server { get; init; }

    public AdbClient(string? customAdbPath = null, string? connectionStatePath = null)
    {
        chosenAdb = customAdbPath ?? (Environment.GetEnvironmentVariable("NEXUS_ANDROID_ADB") is { Length: > 0 } set ? set : null);
        ConnectionStatePath = connectionStatePath ?? Path.Join(Tools.Home, ".nexus", "nexus-android", "wifi.json");
        if (customAdbPath is null && (chosenAdb is null || PlatformToolsVersion(chosenAdb) is { Major: >= SharedServerMajor }))
            Server = AdbServer.FromEnvironment();
    }

    /// <summary>adb of this PC: the first Platform Tools copy (PATH, SDK, winget, the one `setup` or the server
    /// downloaded), else the first copy of any kind. scrcpy and other programs bundle an adb of their own, updated with
    /// them and not with Android's fixes, and put it on the PATH.</summary>
    public static string? FindAdb() => Preferred(InstalledAdbs());

    // Every adb since Platform Tools 30 speaks the same server protocol (1.0.41): the copies share one server. An older
    // one would stop the server of a newer copy, and have its own stopped in turn: it is not preferred to a bundled copy.
    private const int SharedServerMajor = 30;
    internal static string? Preferred(IEnumerable<string> installed)
    {
        string? first = null;
        foreach (var adb in installed)
        {
            if (PlatformToolsVersion(adb) is { } version && version.Major >= SharedServerMajor)
                return adb;
            first ??= adb;
        }
        return first;
    }
    /// <summary>Version of the Platform Tools an adb comes from (source.properties next to it, links followed); null for
    /// a copy bundled with another program.</summary>
    internal static Version? PlatformToolsVersion(string adb)
    {
        try
        {
            var file = File.ResolveLinkTarget(adb, returnFinalTarget: true)?.FullName ?? adb;
            var properties = Path.Join(Path.GetDirectoryName(file), "source.properties");
            return File.Exists(properties) && Version.TryParse(Regex.Match(File.ReadAllText(properties), @"(?m)^Pkg\.Revision\s*=\s*(\d+(?:\.\d+){1,3})").Groups[1].Value, out var version) ? version : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; /* unreadable: judged like a bundled copy */ }
    }
    /// <summary>The newest Platform Tools adb of this PC when it is newer than <paramref name="inUse"/>, the version the
    /// adb in use gives; null when there is none, or when the caller or NEXUS_ANDROID_ADB chose the copy.</summary>
    public (string Path, Version Version)? NewerAdb(Version inUse) => chosenAdb is null ? Newer(InstalledAdbs(), inUse) : null;
    internal static (string Path, Version Version)? Newer(IEnumerable<string> installed, Version inUse)
    {
        (string Path, Version Version)? newest = null;
        foreach (var adb in installed)
            if (PlatformToolsVersion(adb) is { } version && version > (newest?.Version ?? inUse))
                newest = (adb, version);
        return newest;
    }
    private static IEnumerable<string> InstalledAdbs()
    {
        // 1. PATH
        string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var p in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            // An entry with invalid characters does not exist either.
            string cand = Path.Join(p.Trim(), OperatingSystem.IsWindows() ? "adb.exe" : "adb");
            if (File.Exists(cand))
                yield return cand;
        }

        // 2. Standard Android SDK locations
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] candidates =
        {
            Path.Join(localAppData, "Android", "Sdk", "platform-tools", "adb.exe"),
            @"C:\Android\platform-tools\adb.exe",
            @"C:\platform-tools\adb.exe",
            @"D:\Android\Sdk\platform-tools\adb.exe",
        };

        foreach (var c in candidates)
        {
            if (File.Exists(c))
                yield return c;
        }

        var winget = Path.Join(localAppData, "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(winget) && Directory.EnumerateDirectories(winget, "Google.PlatformTools*").Select(dir => Path.Join(dir, "platform-tools", "adb.exe")).FirstOrDefault(File.Exists) is { } wingetAdb)
            yield return wingetAdb;
        // 3. Google's Platform Tools downloaded by `setup` (~\.nexus\nexus-android\tools\platform-tools-<version>)
        if (Tools.Downloaded() is { } downloaded)
            yield return downloaded;
    }

    public virtual List<DeviceInfo> GetDevices()
    {
        const int timeoutMs = 5000;
        var stdout = (Server is { } server ? OnServer(server.DevicesAsync, timeoutMs) : null) ?? RunHost("devices -l", timeoutMs).Stdout;
        var list = new List<DeviceInfo>();

        foreach (Match m in DeviceLineRegex.Matches(stdout))
        {
            string serial = m.Groups[1].Value;
            string state = m.Groups[2].Value;
            var modelMatch = Regex.Match(m.Groups[3].Value, @"(?:^|\s)model:(\S+)");
            string model = modelMatch.Success ? modelMatch.Groups[1].Value.Replace('_', ' ') : "Android";
            bool isUsb = !IsWirelessSerial(serial);
            list.Add(new DeviceInfo(serial, state, model, isUsb));
        }

        return list;
    }

    public virtual DeviceInfo? PickDevice() => ConnectRemembered();

    public virtual (string Stdout, string Stderr) RunAdb(string arguments, int timeoutMs = 15000)
    {
        string fullArgs = arguments;
        if (!string.IsNullOrEmpty(SelectedSerial) && !arguments.StartsWith("devices", StringComparison.Ordinal) && !arguments.StartsWith("-s", StringComparison.Ordinal))
        {
            fullArgs = $"-s {SelectedSerial} {arguments}";
        }

        return NotingLoss(() => RunProcess(fullArgs, timeoutMs));
    }
    /// <summary>One command to the selected device: a link lost meanwhile unselects it.</summary>
    private T NotingLoss<T>(Func<T> command)
    {
        var selected = SelectedSerial;
        try
        {
            return command();
        }
        catch (TimeoutException)
        {
            ConnectionLost(selected);
            throw;
        }
        catch (InvalidOperationException e) when (LinkLost(e.Message))
        {
            ConnectionLost(selected);
            throw;
        }
    }
    /// <summary>adb's own words for a device that is no longer reachable.</summary>
    public static bool LinkLost(string message) => Regex.IsMatch(message, @"(?im)(?:device .*not found|device offline|no devices|protocol fault|connection reset|transport.*closed)");
    public virtual (string Stdout, string Stderr) RunHost(string arguments, int timeoutMs = 15000) => RunProcess(arguments, timeoutMs);
    public virtual (string Stdout, string Stderr) RunAdbArgs(IReadOnlyList<string> arguments, int timeoutMs = 15000)
    {
        var psi = new ProcessStartInfo(AdbPath);
        if ((CopySerial.Value ?? SelectedSerial) is { Length: > 0 } serial)
        {
            psi.ArgumentList.Add("-s");
            psi.ArgumentList.Add(serial);
        }
        foreach (var argument in arguments)
            psi.ArgumentList.Add(argument);
        return NotingLoss(() => RunProcess(psi, timeoutMs));
    }
    private (string Stdout, string Stderr) RunProcess(string fullArgs, int timeoutMs)
        => RunProcess(new ProcessStartInfo(AdbPath, fullArgs), timeoutMs);
    /// <summary>The one way adb.exe is started: no window, and an input that ends at once. Otherwise "adb shell" reads the
    /// server's own input, where a stdio client's next requests arrive.</summary>
    private static Process StartAdb(ProcessStartInfo psi)
    {
        psi.RedirectStandardInput = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start ADB process");
        try
        {
            proc.StandardInput.Close();
        }
        catch (IOException) { /* adb has already ended */ }
        return proc;
    }
    /// <summary>A command of the selected phone that goes on beside the calls (screenrecord, scrcpy).</summary>
    internal Process StartShell(string command)
    {
        var psi = new ProcessStartInfo(AdbPath);
        foreach (var argument in new[] { "-s", SelectedSerial ?? throw new IOException("No phone selected"), "shell", command })
            psi.ArgumentList.Add(argument);
        return StartAdb(psi);
    }
    private static (string Stdout, string Stderr) RunProcess(ProcessStartInfo psi, int timeoutMs)
    {
        psi.StandardOutputEncoding = Encoding.UTF8;
        psi.StandardErrorEncoding = Encoding.UTF8;

        using var proc = StartAdb(psi);
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();

        using var timeout = new CancellationTokenSource(timeoutMs);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, NativeSafety.Cancellation.Value);
        try
        {
            proc.WaitForExitAsync(cancellation.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            try
            {
                proc.Kill();
                proc.WaitForExit(2000);  // it holds the file it was copying until it has really ended
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { /* best-effort: the process may already be gone */ }
            throw Interrupted(timeoutMs);
        }

        var output = stdoutTask.GetAwaiter().GetResult();
        var error = stderrTask.GetAwaiter().GetResult();
        if (proc.ExitCode != 0)
            throw new AdbFailure(proc.ExitCode, AdbFailure.Words(error, output));
        return (output, error);
    }
    private static Exception Interrupted(int timeoutMs) => NativeSafety.Cancellation.Value.IsCancellationRequested
        ? new IOException("ADB call cancelled during transport; input outcome may be unknown, observe before any new decision")
        : new TimeoutException($"ADB command timed out after {timeoutMs}ms; input outcome may be unknown");

    /// <summary>A call to the adb server within the time and cancellation of adb.exe calls; giving up closes its socket,
    /// which ends the command as killing adb.exe does.</summary>
    private static T OnServer<T>(Func<CancellationToken, Task<T>> call, int timeoutMs)
    {
        using var timeout = new CancellationTokenSource(timeoutMs);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, NativeSafety.Cancellation.Value);
        try
        {
            return Task.Run(() => call(cancellation.Token), cancellation.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) { throw Interrupted(timeoutMs); }
    }
    /// <summary>Output of a shell command run through the adb server, the same as adb.exe gives; null when it was not
    /// sent and adb.exe must run it.</summary>
    private string? ServerShell(string? serial, string command, int timeoutMs)
    {
        if (Server is not { } server || string.IsNullOrEmpty(serial) || !AdbServer.Takes(command)
            || OnServer(token => server.ShellAsync(serial, command, token), timeoutMs) is not { } answer)
            return null;
        var output = ConsoleText(answer.Output);
        return answer.ExitCode == 0 ? output : throw new AdbFailure(answer.ExitCode, AdbFailure.Words(ConsoleText(answer.Error), output));
    }
    /// <summary>Text as read from adb.exe, which writes each line feed of the phone as a Windows line end.</summary>
    private static string ConsoleText(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8);
        return reader.ReadToEnd().Replace("\n", "\r\n", StringComparison.Ordinal);
    }

    public byte[] CaptureScreenPng(int timeoutMs = 10000)
    {
        var physical = CaptureDisplayId();
        return ExecOut("screencap -p" + (physical is not null ? " -d " + physical : ""), timeoutMs);
    }
    public string? CaptureDisplayId()
    {
        var displays = Shell("dumpsys SurfaceFlinger --display-id");
        if (Regex.Count(displays, @"(?m)^Display \d+") <= 1)
            return null;
        return ParseLogicalDisplay(Shell("dumpsys display")) ?? throw new IOException("Multiple displays exist but the active logical display cannot be identified; no arbitrary display captured");
    }
    public static string? ParseLogicalDisplay(string dump)
    {
        var match = System.Text.RegularExpressions.Regex.Match(dump, @"mDisplayId=0\s*\n\s*mPrimaryDisplayDevice=[^\n]*\(local:(\d+)\)");
        if (!match.Success)
        {
            match = System.Text.RegularExpressions.Regex.Match(dump, "mDisplayId=0\\s*\\n\\s*mBaseDisplayInfo=DisplayInfo\\{[^\\r\\n]*?uniqueId \\\"local:(\\d+)\\\"");
        }
        return match.Success ? match.Groups[1].Value : null;
    }

    public virtual byte[] ExecOut(string command, int timeoutMs = 15000)
    {
        NotToAnother();
        if (Server is { } server && SelectedSerial is { Length: > 0 } serial && AdbServer.Takes(command)
            && NotingLoss(() => OnServer(token => server.ExecAsync(serial, command, token), timeoutMs)) is { } answer)
            return answer.ExitCode == 0 ? answer.Output : throw new AdbReadFailure(answer.ExitCode, Encoding.UTF8.GetString(answer.Error));

        string fullArgs = "exec-out " + command;
        if (!string.IsNullOrEmpty(SelectedSerial))
        {
            fullArgs = $"-s {SelectedSerial} {fullArgs}";
        }

        using var proc = StartAdb(new ProcessStartInfo(AdbPath, fullArgs));
        using var ms = new MemoryStream();
        var output = proc.StandardOutput.BaseStream.CopyToAsync(ms);
        var errors = proc.StandardError.ReadToEndAsync();

        if (!proc.WaitForExit(timeoutMs))
        {
            try
            {
                proc.Kill();
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { /* best-effort: the process may already be gone */ }
            ConnectionLost(SelectedSerial);
            throw new TimeoutException($"ADB screencap timed out after {timeoutMs}ms");
        }

        output.GetAwaiter().GetResult();
        var error = errors.GetAwaiter().GetResult();
        if (proc.ExitCode != 0)
            throw new AdbReadFailure(proc.ExitCode, error);
        return ms.ToArray();
    }

    public virtual string Shell(string command, int timeoutMs = 15000)
    {
        NotToAnother();
        if (NotingLoss(() => ServerShell(SelectedSerial, command, timeoutMs)) is { } answer)
            return answer;
        // One argument, escaped for Windows by the runtime: adb.exe hands the phone's shell the command as written. Passed
        // as a raw command line, adb.exe parsed it again with Windows rules first: every " was dropped and runs of
        // spaces or tabs became one space, inside the phone-side quotes too (a draft saying "yes", a file name with
        // two spaces, the JSON parameters of an app function).
        var (stdout, _) = RunAdbArgs(["shell", command], timeoutMs);
        return stdout;
    }
}
