using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NexusAndroid;

public static class NativeJournal
{
    public static readonly AsyncLocal<string?> Agent = new();
    /// <summary>The tool call in progress: its one id, shared by the call's line and the lines of its steps, the way
    /// the phone was reached, and the step that ended an act on a failure or a refusal.</summary>
    public sealed class Call
    {
        public string Id { get; } = Guid.NewGuid().ToString("N")[..16];
        /// <summary>The way the current step reached the phone; null until something is sent.</summary>
        public string? Step { get; set; }
        /// <summary>The last way anything reached the phone during the call.</summary>
        public string? Last { get; set; }
        /// <summary>The error that stopped an act on a failed or refused step (link lost excluded: effect unknown).</summary>
        public Exception? StepError { get; set; }
        /// <summary>The call sent something whose effect was not read back (an act step, a launch that did not arrive).</summary>
        public bool Unverified { get; set; }
        /// <summary>Time the call was held because the user had the phone in hand, in milliseconds (added up by the
        /// engine). The call's line gives the total, each step's line its own share.</summary>
        public double WaitedMs { get; set; }
        internal double WaitedWritten { get; set; }
    }
    public static readonly AsyncLocal<Call?> Current = new();
    private static readonly object Gate = new();
    /// <summary>Engine log bound: past it, engine.log becomes engine.log.1 (the previous one is dropped).</summary>
    internal static long EngineLogLimit = 1024 * 1024;
    public static string? Identify(string? client)
    {
        var name = (client ?? "").ToLowerInvariant();
        return name.Contains("codex") ? "codex" : name.Contains("antigravity") || name.Contains("jetski") || name.Contains("gemini") ? "antigravity" : name.Contains("claude") ? "claude" : null;
    }
    /// <summary>The way the current step reaches the phone (adb:input, helper:paste, scrcpy...).</summary>
    public static void Via(string technique)
    {
        if (Current.Value is { } call)
            call.Step = call.Last = technique;
    }
    /// <summary>A generic way (adb:shell), kept only when the step named no more precise one.</summary>
    public static void ViaDefault(string technique)
    {
        if (Current.Value is { Step: null })
            Via(technique);
    }
    private static bool Off => Environment.GetEnvironmentVariable("NEXUS_JOURNAL") is "0" or "off" or "false" or "no";
    public static string Home => Environment.GetEnvironmentVariable("NEXUS_JOURNAL_HOME") ?? Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nexus", "journal");
    /// <summary>The outcome an error gives a line: refusals, stops and a user holding the phone have their own.</summary>
    public static string Outcome(Exception? error, string outcome) => error switch
    {
        NativeSafety.GuardRefusal => "refus",
        NativeSafety.EmergencyStop => "arrêt",
        NativeSafety.UserActive => "différé",
        _ => outcome,
    };
    /// <summary>The start of an error message that can be kept: cut at the first quote, colon, bracket or equals sign
    /// (what follows may come from the screen, the phone or the agent's arguments), masked, 80 characters at most.</summary>
    internal static string? Detail(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return null;
        var text = message.Replace('\r', ' ').Replace('\n', ' ');
        var cut = text.Length;
        for (var i = 0; i < text.Length && cut == text.Length; i++)
        {
            var c = text[i];
            if (c is '"' or ':' or '(' or '[' or '{' or '<' or '=' or '`' or '«' or '“' or '‘')
                cut = i;
            // An apostrophe inside a word ("user's") is not a quote.
            else if (c is '\'' or '’' && !(i > 0 && char.IsLetter(text[i - 1]) && i + 1 < text.Length && char.IsLetter(text[i + 1])))
                cut = i;
        }
        text = Regex.Replace(NativeSafety.Mask(text[..cut], personal: true), @"\b\d{1,3}(?:\.\d{1,3}){3}\b", "[address]").Trim();
        if (text.Length > 80)
            text = text[..80].TrimEnd();
        text = text.TrimEnd('.', ',', ';', ' ', '-');
        return text.Length == 0 ? null : text;
    }
    /// <summary>Same for an error: what adb said is cut with the rest, so its cause from a closed list is added back.</summary>
    internal static string? Detail(Exception error)
    {
        var start = Detail(error.Message);
        return AdbFailure.CauseOf(error) is { } cause ? (start is null ? "" : start + ": ") + cause : start;
    }
    public static void Write(string action, string? package, string outcome, double milliseconds, Exception? error = null)
    {
        var waited = 0.0;
        if (Current.Value is { } call)
        {
            waited = call.WaitedMs - call.WaitedWritten;
            call.WaitedWritten = call.WaitedMs;
        }
        WriteRow(action, package, outcome, milliseconds, error, waited);
    }
    private static void WriteRow(string action, string? package, string outcome, double milliseconds, Exception? error, double waited)
    {
        if (Off)
            return;
        // A client the journal does not know (another AI app, a test client) still leaves its lines, under "unknown".
        var agent = Agent.Value is "codex" or "claude" or "antigravity" ? Agent.Value : "unknown";
        try
        {
            var now = DateTimeOffset.UtcNow;
            outcome = Outcome(error, outcome);
            var message = error?.Message.ToLowerInvariant() ?? "";
            var cause = error is null ? null : error is NativeSafety.EmergencyStop ? "emergency stop" : error is NativeSafety.UserActive ? "user active" : error is NativeSafety.GuardRefusal ? (message.StartsWith("exact action requiring", StringComparison.Ordinal) ? "accord required" : message.StartsWith("confirmation required", StringComparison.Ordinal) ? "confirmation required" : message.StartsWith("password field", StringComparison.Ordinal) ? "password field" : message.StartsWith("safety policy", StringComparison.Ordinal) ? "safety policy" : "protected app") : message.Contains("no authorized android device") ? "no device" : message.Contains("phone busy") ? "phone busy" : error is ArgumentException ? "invalid arguments" : error is TimeoutException ? "timeout" : message.Contains("accord") ? "accord required" : message.Contains("confirmation") ? "confirmation required" : message.Contains("locked") ? "phone locked" : message.Contains("cancel") ? "cancelled" : message.Contains("password") ? "password field" : message.Contains("protected") ? "protected app" : message.Contains("timeout") || message.Contains("timed out") ? "timeout" : "error";
            var call = Current.Value;
            var row = new JsonObject { ["v"] = 1, ["ts"] = now.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture), ["agent"] = agent, ["outil"] = Program.Version, ["appel"] = call?.Id, ["app"] = package is not null && Regex.IsMatch(package, @"^[A-Za-z][\w]*(\.[A-Za-z_][\w]*)+$") ? package : null, ["cadre"] = null, ["action"] = action, ["technique"] = call?.Step, ["issue"] = outcome, ["ms"] = (int)Math.Round(milliseconds), ["premier_plan"] = false, ["erreur"] = cause };
            // The stable cause above groups lines for the review; the exception type and the start of its message
            // (masked, cut before anything that may come from the screen) say which failure it was.
            if (error is not null)
            {
                row["exception"] = error.GetType().Name;
                row["detail"] = Detail(error);
                // Closed lists, never text of the screen or the phone: what adb failed on, which rule refused.
                if (AdbFailure.CauseOf(error) is { } adb)
                    row["adb"] = adb;
                if (error is NativeSafety.GuardRefusal { Motif: { } motif })
                    row["motif"] = motif;
            }
            if (waited >= 1)
                row["attente_ms"] = (int)Math.Round(waited);
            var folder = Path.Join(Home, "android", agent);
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
    /// <summary>The call line's way: the last one used during the call (a refused last step sent nothing).</summary>
    public static void WriteCall(string action, string? package, string outcome, double milliseconds, Exception? error = null)
    {
        if (Current.Value is { } call)
            call.Step = call.Last;
        WriteRow(action, package, outcome, milliseconds, error, Current.Value?.WaitedMs ?? 0);
    }
    /// <summary>The engine's own log, ~\.nexus\nexus-android\engine.log: start-up, restarts, clean-ups and the errors
    /// the engine keeps going after, which used to reach stderr only (lost with the AI app's console). Bounded: one
    /// megabyte, then the file becomes engine.log.1. An error keeps its type and the start of its message only.</summary>
    public static string EngineLogPath => Path.Join(Tools.Home, ".nexus", "nexus-android", "engine.log");
    public static void Engine(string what, Exception? error = null)
    {
        if (Off)
            return;
        try
        {
            var line = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture) + " " + Program.Version + " pid " + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + " " + NativeSafety.Mask(what.Replace('\r', ' ').Replace('\n', ' '), personal: true) + (error is null ? "" : " · " + error.GetType().Name + (Detail(error) is { } detail ? " " + detail : ""));
            if (line.Length > 400)
                line = line[..400];
            var path = EngineLogPath;
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (File.Exists(path) && new FileInfo(path).Length > EngineLogLimit)
                    File.Move(path, path + ".1", true);
                File.AppendAllText(path, line + "\n");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException) {/* Logging never stops the engine. */}
    }
    private static readonly Dictionary<string, string> repeated = new(StringComparer.Ordinal);
    /// <summary>A failure met again at each retry (idle timer): one line per cause, and another only once the cause
    /// changes or after <see cref="EngineSettled"/>.</summary>
    public static void EngineOnce(string what, Exception error)
    {
        var cause = error.GetType().Name + " " + Detail(error);
        lock (Gate)
        {
            if (repeated.TryGetValue(what, out var last) && last == cause)
                return;
            repeated[what] = cause;
        }
        Engine(what, error);
    }
    /// <summary>What <see cref="EngineOnce"/> reported works again: its next failure is a new one.</summary>
    public static void EngineSettled(string what)
    {
        lock (Gate)
            repeated.Remove(what);
    }
    /// <summary>A server message: on stderr as before, and in engine.log.</summary>
    public static void Notice(string message)
    {
        Console.Error.WriteLine("nexus-android: " + message);
        Engine(message);
    }
}
