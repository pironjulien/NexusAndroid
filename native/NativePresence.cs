using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NexusAndroid;

public sealed class PhoneLease : IDisposable
{
    private readonly FileStream file;
    public PhoneLease(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
        var until = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            NativeSafety.Cancellation.Value.ThrowIfCancellationRequested();
            try
            {
                file.Lock(0, 1);
                break;
            }
            catch (IOException)
            {
                if (DateTime.UtcNow >= until)
                {
                    file.Dispose();
                    throw new IOException("Phone busy with another process; no action sent");
                }

                Thread.Sleep(80);
            }
        }
    }
    public void Dispose()
    {
        using (file)
        {
            file.Unlock(0, 1);
        }
    }
}

public sealed partial class NativeEngine
{
    // Last input the agents sent, per phone (stateDevice): an input on one phone never passes for the echo of a touch
    // the user made on another.
    private readonly Dictionary<string, DateTimeOffset> inputs = [];
    private DateTimeOffset lastInput
    {
        get => inputs.GetValueOrDefault(stateDevice, DateTimeOffset.MinValue);
        set
        {
            // A gesture on a hidden screen is no echo to look for on the user's: a real touch must never pass for it.
            if (!hidden)
                inputs[stateDevice] = value;
        }
    }
    private readonly string phoneLockPath;
    private readonly string awakePath;
    private Timer? awakeTimer;
    // When each phone's own screen timeout was last read (see KeepScreenAwake).
    private readonly Dictionary<string, DateTime> timeoutRead = [];
    private string presenceWarning = "";
    // Seconds without a gesture or a look of any agent before the original screen timeout is restored
    // (NEXUS_ANDROID_AWAKE_IDLE, default 120); the raised timeout always outlasts it by a minute, 5 minutes at least.
    internal static double AwakeIdleSeconds(string? value) => double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds) && seconds > 0 && double.IsFinite(seconds) ? Math.Min(seconds, 24 * 3600) : 120;
    private static readonly double AwakeIdle = AwakeIdleSeconds(Environment.GetEnvironmentVariable("NEXUS_ANDROID_AWAKE_IDLE"));
    internal static int RaisedTimeoutMs(double idle) => Math.Max(300000, (int)(idle + 60) * 1000);
    private static readonly int RaisedTimeout = RaisedTimeoutMs(AwakeIdle);
    /// <summary>The value on the phone is the one a server put there, whatever its NEXUS_ANDROID_AWAKE_IDLE. A state left by an
    /// older version does not say which.</summary>
    private static bool OurTimeout(JsonObject state, int value) => state["raised"]?.GetValue<int>() is { } raised ? value == raised || value == state["raising"]?.GetValue<int>() : value == RaisedTimeout || value is 300000 or 1800000;
    private JsonObject ReadAwakeState()
    {
        try
        {
            return File.Exists(awakePath) ? JsonNode.Parse(File.ReadAllText(awakePath))?.AsObject() ?? new() : new();
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException)
        {
            presenceWarning += " Saved screen-timeout state unreadable; no unknown value restored.";
            return new();
        }
    }
    private void WriteAwakeState(JsonObject state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(awakePath)!);
        var temporary = awakePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, state.ToJsonString());
            File.Move(temporary, awakePath, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    private string OperationHardwareIdentity() => verifiedHardwareForOperation.Length > 0 ? verifiedHardwareForOperation : Shell("getprop", "ro.serialno").Trim();
    private bool AwakeMatches(JsonObject state) => Str(state, "phone") is { Length: > 0 } phone ? phone == OperationHardwareIdentity() : Str(state, "serial") == adb.SelectedSerial;
    private static bool Awake(NativeScreen screen) => Regex.IsMatch(screen.State, @"(?:mWakefulness=Awake|mInteractive=true|mScreenOn=true|mAwake=true)");
    private double? Idle()
    {
        var output = Shell("sh", "-c", "dumpsys power | grep lastUserActivityTime= || true");
        var match = Regex.Match(output, @"lastUserActivityTime=\d+ \((\d+) ms ago\)");
        return match.Success ? double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) / 1000 : null;
    }
    // A touch that is not ours less than 15 s ago, on a screen the agent has not looked at since, means the user has the
    // phone in hand (reading a conversation between two scrolls counts): wait up to 20 s, then refuse. 3 s alone let an
    // agent open an app over a conversation the user was reading (2026-11-06); after a look, 3 s keeps hand-overs fast.
    internal const double OwnerQuietSeconds = 15;
    internal const double OwnerActiveSeconds = 3;
    /// <summary>The user is holding the phone and nothing of the call has left: RunOnceFree waits for them without the locks, then
    /// runs the whole call again. Next: when they may have left it at the earliest.</summary>
    private sealed class OwnerHoldsException(TimeSpan next) : Exception("The user is using the phone right now; no action sent")
    {
        public TimeSpan Next => next;
    }
    /// <summary>Something of this call has left for the phone, or a step of it is over: never run again from its start. Of the
    /// call, not of the engine: another one that comes at the door says nothing of this one.</summary>
    [ThreadStatic] private static bool begun;
    /// <summary>When the wait of this call for the user ends, whatever the number of its tries; null before it waits.</summary>
    [ThreadStatic] private static DateTime? ownerUntil;
    /// <summary>The last look of the session as that wait began: what another conversation of the same client looks at meanwhile was not
    /// seen by this one.</summary>
    [ThreadStatic] private static DateTime ownerSeen;
    /// <summary>Calls waiting for the user without the locks.</summary>
    private int ownerAwaited;
    // The phone dates a gesture on a background screen like a touch of the user's. While a call waits for them: when the last of
    // those gestures went, and the last touch that was not one.
    private readonly Dictionary<string, (DateTimeOffset From, DateTimeOffset To)> unseenInput = [];
    private readonly Dictionary<string, DateTimeOffset> ownerTouch = [];
    /// <summary>A moment of activity that a gesture on a background screen explains. The user's own touch just before it was read
    /// before it left, and one that follows it shows at the next read.</summary>
    private bool OfUnseenInput(DateTimeOffset touched) => unseenInput.TryGetValue(stateDevice, out var sent) && touched >= sent.From.AddMilliseconds(-Tuning.OwnInputMs) && touched <= sent.To.AddMilliseconds(2);  // the phone counts in milliseconds
    private void SendUnseen(Action gesture)
    {
        if (Volatile.Read(ref ownerAwaited) == 0 || Idle() is not { } idle)
        {
            unseenInput.Remove(stateDevice);
            gesture();
            return;
        }
        var from = DateTimeOffset.UtcNow;
        if (from.AddSeconds(-idle) is var touched && !OfUnseenInput(touched))
            ownerTouch[stateDevice] = touched;
        try
        {
            gesture();
        }
        finally { unseenInput[stateDevice] = (from, DateTimeOffset.UtcNow); }
    }
    /// <summary>True when it had to wait: the screen read before is then the user's past, not what a gesture may aim at.</summary>
    private bool WaitForOwner(NativeScreen screen)
    {
        if (hidden || !Awake(screen))
            return false;
        var held = System.Diagnostics.Stopwatch.StartNew();
        var waited = false;
        try
        {
            HoldForOwner(screen, ref waited);
            return waited;
        }
        finally
        {
            if (waited && NativeJournal.Current.Value is { } call)
                call.WaitedMs += held.Elapsed.TotalMilliseconds;
        }
    }
    private void HoldForOwner(NativeScreen screen, ref bool waited)
    {
        var until = !begun && ownerUntil is { } ends ? ends : DateTime.UtcNow.AddSeconds(20);
        var fresh = screen.Idle is not null;
        while (true)
        {
            // The screen just read says when the phone was last touched; asked again only while waiting.
            var asked = fresh ? screen.ReadAt : DateTimeOffset.UtcNow;
            var idle = fresh ? screen.Idle : Idle();
            fresh = false;
            if (idle is null)
            {
                presenceWarning = "Phone does not report last touch; user-presence check unavailable on this device.";
                return;
            }
            var own = lastInput;
            var state = ReadAwakeState();
            if (AwakeMatches(state) && state["input"]?.GetValue<double>() is double lastSeconds)
                own = DateTimeOffset.FromUnixTimeMilliseconds((long)(lastSeconds * 1000)) > own ? DateTimeOffset.FromUnixTimeMilliseconds((long)(lastSeconds * 1000)) : own;
            // The agent looked at the screen after the user's last touch: it acts on what it saw, so only a live touch
            // (3 s) holds it. Otherwise the user may be reading what the agent has not seen: 15 s.
            var touched = asked.AddSeconds(-idle.Value);
            if (!OfUnseenInput(touched))
                ownerTouch[stateDevice] = touched;
            else if (ownerTouch.TryGetValue(stateDevice, out var theirs) && theirs < touched)
                (touched, idle) = (theirs, (asked - theirs).TotalSeconds);
            var quiet = new DateTimeOffset(!begun && ownerUntil is not null ? ownerSeen : lastSeen, TimeSpan.Zero) > touched ? OwnerActiveSeconds : OwnerQuietSeconds;
            if (idle >= quiet || touched <= own.AddSeconds(1))
                return;
            if (DateTime.UtcNow >= until)
            {
                if (!begun)
                    NativeSafety.GiveAccordBack();
                throw new NativeSafety.UserActive("The user is using the phone right now; no action sent");
            }
            NativeSafety.StopGuard();
            if (!begun)
            {
                if (ownerUntil is null)
                {
                    Interlocked.Increment(ref ownerAwaited);
                    ownerSeen = lastSeen;
                }
                ownerUntil = until;
                throw new OwnerHoldsException(TimeSpan.FromSeconds(quiet - idle.Value));
            }
            waited = true;
            Thread.Sleep(160);
        }
    }
    private NativeScreen LiftTrustedLock(NativeScreen screen)
    {
        if (!Locked(screen))
            return screen;
        bool Trusted() => Regex.IsMatch(Shell("dumpsys", "trust"), @"\(current\):[^\r\n]*\bdeviceLocked=0\b");
        if (!Trusted())
        {
            // A dozing phone (screen off, always-on display) can report its trusted place or Extend Unlock only once
            // awake: wake it, then ask again. A phone that still needs its code keeps its lock screen, untouched.
            if (Awake(screen))
                return screen;
            NativeSafety.StopGuard();
            Shell("input", "keyevent", "KEYCODE_WAKEUP");
            lastInput = DateTimeOffset.UtcNow;
            var settle = DateTime.UtcNow.AddSeconds(1.5);
            var regained = Trusted();
            while (!regained && DateTime.UtcNow < settle)
            {
                Thread.Sleep(120);
                regained = Trusted();
            }
            if (!regained)
                return Read();
        }
        NativeSafety.StopGuard();
        Shell("input", "keyevent", "KEYCODE_WAKEUP");
        Shell("wm", "dismiss-keyguard");
        lastInput = DateTimeOffset.UtcNow;
        // Waking from a long doze can swallow the first dismissal: it is sent again while the lock screen stays.
        var until = DateTime.UtcNow.AddSeconds(4);
        var again = DateTime.UtcNow.AddMilliseconds(700);
        do
        {
            screen = Read();
            if (!Locked(screen))
            {
                KeepScreenAwake(screen);
                return screen;
            }

            Thread.Sleep(80);
            if (DateTime.UtcNow >= again)
            {
                NativeSafety.StopGuard();
                Shell("wm", "dismiss-keyguard");
                again = DateTime.UtcNow.AddMilliseconds(700);
            }
        } while (DateTime.UtcNow < until);
        return screen;
    }
    /// <summary>Samsung's protection against accidental touches (phone in a pocket, face down or covered): it stays over the
    /// lock screen, whatever is sent, until the phone is uncovered.</summary>
    private static bool Covered(NativeScreen screen) => Locked(screen) && screen.Xml.Contains("com.android.systemui:id/unintentional_", StringComparison.Ordinal);
    private const string CoveredReason = "The phone is in a pocket, face down or covered: its protection against accidental touches hides the screen. Ask the user to uncover it";
    /// <summary>When an input was last really sent, for the other engines of the PC: a look keeps the screen on too, but is no touch that
    /// the phone would tell, and must not hide one of the user's.</summary>
    private void NoteInput(JsonObject state)
    {
        var sent = lastInput.ToUnixTimeMilliseconds() / 1000.0;
        if (sent > (state["input"]?.GetValue<double>() ?? 0))
            state["input"] = sent;
    }
    private void KeepScreenAwake(NativeScreen screen)
    {
        if (hidden || Environment.GetEnvironmentVariable("NEXUS_ANDROID_KEEP_AWAKE") == "0" || Locked(screen))
            return;
        try
        {
            var state = ReadAwakeState();
            // The phone's own setting is read on the first gesture, then once a minute, not around every one.
            var active = state["active"]?.GetValue<bool>() == true && AwakeMatches(state);
            if (active && state["pid"]?.GetValue<int>() == Environment.ProcessId && timeoutRead.TryGetValue(stateDevice, out var read) && DateTime.UtcNow - read < TimeSpan.FromMinutes(1))
            {
                var used = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
                state[nameof(last)] = used;
                NoteInput(state);
                state["poked"] = used;
                WriteAwakeState(state);
                awakeTimer?.Change(TimeSpan.FromSeconds(AwakeIdle), Timeout.InfiniteTimeSpan);
                return;
            }
            var currentText = Shell("settings", "get", "system", "screen_off_timeout").Trim();
            if (!int.TryParse(currentText, out var current))
            {
                presenceWarning += " Screen timeout unavailable; it was not changed.";
                return;
            }
            if (state["active"]?.GetValue<bool>() == true && !AwakeMatches(state))
            {
                presenceWarning += " Another phone owns the saved screen timeout; it was not replaced.";
                return;
            }
            // A raised value is ours only while a saved one is waiting to be put back (this process or one that died);
            // otherwise the user chose it.
            var original = active && OurTimeout(state, current) ? state["original"]?.GetValue<int>() ?? current : current;
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
            state["active"] = true;
            state["original"] = original;
            // Until the phone has taken the new value, it may hold either one.
            state["raised"] = current;
            state["raising"] = RaisedTimeout;
            state[nameof(last)] = now;
            NoteInput(state);
            state["poked"] = now;
            state["pid"] = Environment.ProcessId;
            state["serial"] = adb.SelectedSerial;
            state["phone"] = OperationHardwareIdentity();
            WriteAwakeState(state);
            // Before the phone is asked: it may take the value although the link drops before its answer.
            awakeTimer ??= new Timer(_ => RestoreAwake(), null, TimeSpan.FromSeconds(AwakeIdle), Timeout.InfiniteTimeSpan);
            awakeTimer.Change(TimeSpan.FromSeconds(AwakeIdle), Timeout.InfiniteTimeSpan);
            if (current != RaisedTimeout)
                Shell("settings", "put", "system", "screen_off_timeout", RaisedTimeout.ToString(System.Globalization.CultureInfo.InvariantCulture));
            state["raised"] = RaisedTimeout;
            state.Remove("raising");
            WriteAwakeState(state);
            timeoutRead[stateDevice] = DateTime.UtcNow;
        }
        catch (Exception e) when (e is IOException or InvalidOperationException) { presenceWarning += " Could not keep screen awake: " + NativeSafety.Mask(e.Message); }
    }
    private const string NotRestored = "screen timeout not restored by the idle timer (retried later)";
    /// <summary>Server start: a server that died left the phone's screen timeout raised, and only a timer puts it back
    /// without a call. The first pass reads the saved state (inactive: nothing more; a server still at work: waits for
    /// its idle delay).</summary>
    internal void ResumeAwake()
    {
        if (!File.Exists(awakePath))
            return;
        lock (gate)
            awakeTimer ??= new Timer(_ => RestoreAwake(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        // Outside the lock: the first pass would find it held and wait for the idle delay.
        awakeTimer.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }
    internal void RestoreAwake()
    {
        if (!Monitor.TryEnter(gate))
        {
            // A call is running, maybe on another phone: it does not always re-arm the timer itself.
            try
            {
                awakeTimer?.Change(TimeSpan.FromSeconds(AwakeIdle), Timeout.InfiniteTimeSpan);
            }
            catch (ObjectDisposedException) { /* the server is stopping */ }
            return;
        }
        // The timer thread has no call deadline of its own: every adb step it runs is bounded here, well under the time a
        // call waits for the phone lock.
        var previous = NativeSafety.Cancellation.Value;
        using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        NativeSafety.Cancellation.Value = bound.Token;
        try
        {
            using var lease = new PhoneLease(phoneLockPath);
            if (SelectAwakeOwner() && RestoreExpiredAwake())
                NativeJournal.EngineSettled(NotRestored);
            else
                RetryAwakeLater();
        }
        catch (Exception error) when (NativeSafety.Recoverable(error))
        {
            NativeJournal.EngineOnce(NotRestored, error); /* Timer callback boundary: never crash the host; transport failure must not fabricate a restored state. */
            RetryAwakeLater();
        }
        finally
        {
            adb.RequestedSerial = null;
            NativeSafety.Cancellation.Value = previous;
            Monitor.Exit(gate);
        }
    }
    // The phone holding the raised timeout is away (or busy recording another): tried again later, not only when a
    // call happens to target it. Each failure doubles the wait, up to 15 minutes: a phone may stay away for days.
    private void RetryAwakeLater()
    {
        var wait = TimeSpan.FromSeconds(AwakeRetrySeconds(AwakeIdle, AwakeRetries++));
        awakeTimer?.Change(wait, Timeout.InfiniteTimeSpan);
    }
    internal int AwakeRetries { get; private set; }
    internal bool AwakeTimerSet => awakeTimer is not null;
    internal static double AwakeRetrySeconds(double idle, int failed) => Math.Max(idle, Math.Min(900, idle * Math.Pow(2, failed)));
    /// <summary>A restore RestoreExpiredAwake would run now: active, expired (or this process's own at shutdown).</summary>
    private static bool AwakeDue(JsonObject state, bool forceOwn) => state["active"]?.GetValue<bool>() == true
        && (forceOwn ? state["pid"]?.GetValue<int>() == Environment.ProcessId
            : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0 - (state[nameof(last)]?.GetValue<double>() ?? 0) >= AwakeIdle);
    /// <summary>Outside a call (idle timer, shutdown), selects the phone whose screen timeout was raised: it may not be
    /// the one the last call used (device argument). False when that phone is not connected, or when the selection
    /// would move under a running video (its foreground watch reads the selected phone): restored later.</summary>
    private bool SelectAwakeOwner(bool forceOwn = false)
    {
        var state = ReadAwakeState();
        // Nothing to restore now: no selection, no connection (RestoreExpiredAwake re-arms the timer).
        if (!AwakeDue(state, forceOwn))
            return true;
        string registered;
        try
        {
            registered = adb.RegisteredIdentity();
        }
        // Registration unreadable: no phone is switched to; AwakeMatches still checks the identity before restoring.
        catch (IOException) { return adb.SelectedSerial is not null; }
        var phone = Str(state, "phone");
        var other = phone.Length > 0 && phone != registered;
        // A server that just started has selected no phone: adb alone would then answer with whichever is plugged in.
        if (adb.SelectedSerial is not null && !(other ? phone != adb.VerifiedSelectedHardwareIdentity : adb.SelectedExplicitly))
            return true;
        if (video is not null)
            return false;
        // Named by its serial, as ADB lists it. A Wi-Fi link does not outlive the adb server or a drop: one attempt at the
        // phone's last address, never a search from a timer holding the phone lock (nor any attempt at shutdown).
        var serial = adb.Phones().Where(p => other ? p.Identity == phone : p.Registered).OrderBy(p => !p.IsUsb).FirstOrDefault()?.Serial
            ?? (forceOwn ? null : adb.Relink(phone.Length > 0 ? phone : registered, Str(state, "serial")));
        if (serial is null)
            return false;
        adb.RequestedSerial = serial;
        return adb.EnsureDevice();
    }
    // Caller holds both the in-process and shared phone leases. A restarted daemon
    // must complete an expired keep-awake period rather than leaving it indefinitely.
    // False when it is still owed: the selected phone is not the one whose timeout was raised.
    private bool RestoreExpiredAwake(bool forceOwn = false)
    {
        var state = ReadAwakeState();
        if (state["active"]?.GetValue<bool>() != true)
        {
            // Restored by another server since: this one's failed attempts no longer count.
            AwakeRetries = 0;
            return true;
        }
        if (forceOwn && state["pid"]?.GetValue<int>() != Environment.ProcessId)
            return true;
        var elapsed = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0 - (state[nameof(last)]?.GetValue<double>() ?? 0);
        if (elapsed < AwakeIdle && !forceOwn)
        {
            AwakeRetries = 0;
            awakeTimer ??= new Timer(_ => RestoreAwake(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            awakeTimer.Change(TimeSpan.FromSeconds(AwakeIdle - elapsed), Timeout.InfiniteTimeSpan);
            return true;
        }
        if (!AwakeMatches(state))
            return false;
        var current = Shell("settings", "get", "system", "screen_off_timeout").Trim();
        if (int.TryParse(current, out var raised) && OurTimeout(state, raised))
        {
            Shell("settings", "put", "system", "screen_off_timeout", state["original"]!.ToString());
        }
        state["active"] = false;
        state.Remove("original");
        state.Remove("raised");
        state.Remove("raising");
        timeoutRead.Clear();
        WriteAwakeState(state);
        AwakeRetries = 0;
        return true;
    }
    private void ExtendAwake(NativeScreen screen)
    {
        if (hidden || Environment.GetEnvironmentVariable("NEXUS_ANDROID_KEEP_AWAKE") == "0" || !Awake(screen) || Locked(screen))
            return;
        var state = ReadAwakeState();
        if (state["active"]?.GetValue<bool>() != true || !AwakeMatches(state))
            return;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
        if (now - (state["poked"]?.GetValue<double>() ?? 0) > 60)
        {
            Shell("input", "keyevent", "KEYCODE_WAKEUP");
            lastInput = DateTimeOffset.UtcNow;
            NoteInput(state);
            state["poked"] = now;
        }
        state[nameof(last)] = now;
        WriteAwakeState(state);
        awakeTimer ??= new Timer(_ => RestoreAwake(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        awakeTimer.Change(TimeSpan.FromSeconds(AwakeIdle), Timeout.InfiniteTimeSpan);
    }
}
