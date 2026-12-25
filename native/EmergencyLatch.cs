using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;

namespace NexusAndroid;

/// <summary>The user's emergency stop (Ctrl+Alt+Shift+Esc), the same protocol as NexusWindows and NexusBrowser: a new version
/// of the file `stop` (write time and content) younger than 120 s stops every gesture for the time left. The stop is held in
/// memory on a monotonic clock: deleting the file, making it unreadable or moving the clock of Windows never lifts it, only
/// time does, and a new press starts it again.</summary>
public sealed class EmergencyLatch(string? file = null, Func<double>? clock = null)
{
    public const double HoldSeconds = 120;
    private const int WatchMs = 200;
    private readonly object gate = new();
    private readonly Func<double> now = clock ?? (() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
    private double latchedUntil = double.NegativeInfinity;
    private string? seen;
    private Timer? watcher;

    /// <summary>~\.nexus\stop. NEXUS_SHARED_HOME is for tests only, as in the other two products.</summary>
    private static string SharedFile => Path.Join(
        Environment.GetEnvironmentVariable("NEXUS_SHARED_HOME") is { Length: > 0 } shared ? shared
            : Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nexus"), "stop");

    /// <summary>Seconds left before gestures are allowed again, 0 when nothing is stopped.</summary>
    public double RemainingSeconds()
    {
        lock (gate)
        {
            Read();
            return Math.Clamp(latchedUntil - now(), 0, HoldSeconds);
        }
    }

    private void Read()
    {
        try
        {
            var path = file ?? SharedFile;
            if (!File.Exists(path))
                return;
            var written = File.GetLastWriteTimeUtc(path);
            var version = written.Ticks.ToString(CultureInfo.InvariantCulture) + ":" + Content(path);
            if (version == seen)
                return;
            seen = version;
            var left = Math.Clamp(HoldSeconds - (DateTime.UtcNow - written).TotalSeconds, 0, HoldSeconds);
            if (left > 0)
                latchedUntil = Math.Max(latchedUntil, now() + left);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* gone or unreadable: a stop already held stays held */ }
    }

    /// <summary>What tells two presses of the same instant apart. A file that is there but cannot be opened (held by a scanner,
    /// access denied) still stops: its date alone counts.</summary>
    private static string Content(string path)
    {
        try
        {
            using var content = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(content));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "unreadable"; }
    }

    /// <summary>Reads the file every 0.2 s, idle included: a press is held even when its file is gone before the next gesture.</summary>
    public void Watch()
    {
        lock (gate)
            watcher ??= new Timer(_ => RemainingSeconds(), null, 0, WatchMs);
    }

    public void ThrowIfStopped()
    {
        var left = RemainingSeconds();
        if (left > 0)
            throw new NativeSafety.EmergencyStop(string.Create(CultureInfo.InvariantCulture,
                $"Emergency stop requested by the user (Ctrl+Alt+Shift+Esc): no more actions for another {Math.Ceiling(left):0} s; do not bypass. Wait for the user's instructions."));
    }
}
