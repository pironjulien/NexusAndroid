using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NexusAndroid;

public static class NativeJournal
{
    public static readonly AsyncLocal<string?> Agent = new();
    private static readonly object Gate = new();
    public static string? Identify(string? client)
    {
        var name = (client ?? "").ToLowerInvariant();
        return name.Contains("codex") ? "codex" : name.Contains("antigravity") || name.Contains("jetski") || name.Contains("gemini") ? "antigravity" : name.Contains("claude") ? "claude" : null;
    }
    public static void Write(string action, string? package, string outcome, double milliseconds, Exception? error = null)
    {
        if (Agent.Value is not ("codex" or "claude" or "antigravity") || Environment.GetEnvironmentVariable("NEXUS_JOURNAL") is "0" or "off" or "false" or "no")
            return;
        try
        {
            var now = DateTimeOffset.UtcNow;
            outcome = error switch
            {
                NativeSafety.GuardRefusal => "refus",
                NativeSafety.EmergencyStop => "arrêt",
                NativeSafety.UserActive => "différé",
                _ => outcome,
            };
            var message = error?.Message.ToLowerInvariant() ?? "";
            var cause = error is null ? null : error is NativeSafety.EmergencyStop ? "emergency stop" : error is NativeSafety.UserActive ? "user active" : error is NativeSafety.GuardRefusal ? (message.StartsWith("exact action requiring", StringComparison.Ordinal) ? "accord required" : message.StartsWith("confirmation required", StringComparison.Ordinal) ? "confirmation required" : message.StartsWith("password field", StringComparison.Ordinal) ? "password field" : "protected app") : message.Contains("no authorized android device") ? "no device" : message.Contains("phone busy") ? "phone busy" : error is ArgumentException ? "invalid arguments" : error is TimeoutException ? "timeout" : message.Contains("accord") ? "accord required" : message.Contains("confirmation") ? "confirmation required" : message.Contains("locked") ? "phone locked" : message.Contains("cancel") ? "cancelled" : message.Contains("password") ? "password field" : message.Contains("protected") ? "protected app" : message.Contains("timeout") || message.Contains("timed out") ? "timeout" : "error";
            var row = new JsonObject { ["v"] = 1, ["ts"] = now.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture), ["agent"] = Agent.Value, ["outil"] = Program.Version, ["appel"] = Guid.NewGuid().ToString("N"), ["app"] = package is not null && Regex.IsMatch(package, @"^[A-Za-z][\w]*(\.[A-Za-z_][\w]*)+$") ? package : null, ["cadre"] = null, ["action"] = action, ["technique"] = "native:adb", ["issue"] = outcome, ["ms"] = (int)Math.Round(milliseconds), ["premier_plan"] = false, ["erreur"] = cause };
            var folder = Path.Join(Environment.GetEnvironmentVariable("NEXUS_JOURNAL_HOME") ?? Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nexus", "journal"), "android", Agent.Value!);
            lock (Gate)
            {
                Directory.CreateDirectory(folder);
                File.AppendAllText(Path.Join(folder, now.ToString("yyyy-MM", CultureInfo.InvariantCulture) + ".jsonl"), row.ToJsonString() + "\n");
            }
        }
        // A read-only or denied journal file is UnauthorizedAccessException, not IOException: left uncaught, it turned
        // a gesture already sent into an error.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException) {/* Logging never repeats or blocks a phone gesture. */}
    }
}
