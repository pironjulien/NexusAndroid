using System.Globalization;
using System.Text.Json.Nodes;

namespace NexusAndroid;

/// <summary>Work out of sight: an app opened on a hidden screen of the phone (phone/HiddenScreen.java), one per session,
/// while the user keeps their own. look and act follow the session there until it is closed; every guard, mask and accord
/// judges that screen exactly as it judges the user's.</summary>
public sealed partial class NativeEngine
{
    /// <summary>The call works on the hidden screen of its session, never on the user's (set under the gate, for one call).</summary>
    private bool hidden;
    /// <summary>Which one, when the conversations of an AI app may share one session (<see cref="Shared"/>). Empty otherwise.</summary>
    private string hiddenId = "";
    /// <summary>The call opens an app and does nothing else; its caller wants it on a screen of its own, whoever has it; the name of that
    /// screen was drawn by this call.</summary>
    private bool hiddenOpens, hiddenAny, hiddenDrawn;
    /// <summary>Names drawn for a launch that was refused.</summary>
    private readonly HashSet<string> hiddenEmpty = [];
    [ThreadStatic] private static string? hiddenAgain;
    internal double HeldAppSeconds { get; init; } = 40;
    /// <summary>An app another conversation is at work in is waited for, the phone left to that one meanwhile: it comes once closed there,
    /// or left alone for the 30 s after which the phone gives it.</summary>
    /// <remarks>The user holding their phone is waited for the same way, as long as nothing of the call has left.</remarks>
    private JsonObject RunOnceFree(string name, JsonObject args)
    {
        var held = System.Diagnostics.Stopwatch.StartNew();
        System.Diagnostics.Stopwatch? owner = null;
        void Wait(TimeSpan pause, System.Diagnostics.Stopwatch since)
        {
            NativeSafety.StopGuard();
            NativeSafety.Cancellation.Value.WaitHandle.WaitOne(pause);
            NativeSafety.StopGuard();
            if (NativeJournal.Current.Value is { } call)
                call.WaitedMs = since.Elapsed.TotalMilliseconds;
        }
        try
        {
            while (true)
                try
                {
                    NativeSafety.NoAccordSpent();
                    begun = false;
                    return Run(name, args.DeepClone().AsObject());
                }
                catch (HiddenElsewhereException e) when (held.Elapsed.TotalSeconds < HeldAppSeconds)
                {
                    hiddenAgain = e.Asker;
                    Wait(TimeSpan.FromSeconds(1), held);
                }
                catch (OwnerHoldsException e)
                {
                    // The user's yes to this very call still stands: it has done nothing.
                    NativeSafety.GiveAccordBack();
                    Wait(TimeSpan.FromMilliseconds(Math.Clamp(e.Next.TotalMilliseconds, 160, 1000)), owner ??= System.Diagnostics.Stopwatch.StartNew());
                }
        }
        finally
        {
            hiddenAgain = null;
            if (ownerUntil is not null)
                Interlocked.Decrement(ref ownerAwaited);
            ownerUntil = null;
        }
    }
    /// <summary>The control the step was judged on: asleep, the phone takes its accessibility action in place of the touch.</summary>
    private UiElement? pressing;
    // The hidden screens opened, by session and phone, and when each was last used. Kept in a file too: the engine is replaced while the
    // AI apps go on, and a session that lost its hidden screen must not find itself on the user's.
    private Dictionary<string, DateTimeOffset>? hiddenKept;
    // Written down for long: an entry only makes a session that comes back hear that its screen is closed.
    private static readonly TimeSpan HiddenRemembered = TimeSpan.FromDays(7), HiddenRecent = TimeSpan.FromMinutes(30);
    private readonly Dictionary<string, DateTimeOffset> hiddenWritten = [];
    // An app started while the phone sleeps takes longer to draw its first page.
    private const int HiddenArrivalSeconds = 10;
    /// <summary>The slider of the system's brightness: Android gives each screen its own, so there it moves that of the screen nobody
    /// sees, starting from 0 %. The phone stayed as it was while the drag was told done (Android 14 and the Fold, 01/01/2027).</summary>
    private static UiElement? BrightnessBar(List<UiElement> elements) =>
        elements.FirstOrDefault(e => e.PackageName is "com.android.systemui" or "com.android.settings" && e.ClassName.EndsWith("SeekBar", StringComparison.Ordinal)
            && (e.ResourceId == "com.android.systemui:id/slider" || e.ResourceId.Contains("brightness", StringComparison.OrdinalIgnoreCase)));
    private const string PhoneBrightness = "use settings(name=\"brightness\", value=...), or launch with screen=\"phone\"";
    private string HiddenNoteFor(List<UiElement> elements) => HiddenNote + (BrightnessBar(elements) is null ? "" : " · ⚠ the brightness slider here is that of this background screen, not of the phone: " + PhoneBrightness);
    private string HiddenNote => hiddenId.Length > 0 ? $" · background screen {hiddenId} (the user does not see it): give screen=\"{hiddenId}\" to every look, act, launch, draft, web and map of this work" : " · background screen (the user does not see it)";
    /// <summary>The same, in the words of an answer that may come without a view.</summary>
    private string HiddenGiven => hidden && hiddenId.Length > 0 ? $" Give screen=\"{hiddenId}\" to every look, act, launch, draft, web and map of this work." : "";
    /// <summary>The session may be that of several conversations: a client without sessions (stateless HTTP) has one per AI app, and
    /// Antigravity opens one for all of its own. A call that says whose it is counts as such.</summary>
    private static bool Shared => NativeSafety.Session.Value?.StartsWith("stateless-", StringComparison.Ordinal) == true || Caller.Value is not null;
    private string HiddenBase => (NativeSafety.Session.Value ?? "stdio") + "\0" + stateDevice;
    private string HiddenKey => HiddenBase + (hiddenId.Length > 0 ? "\0" + hiddenId : "");
    // Says nothing of the session to the phone.
    private string HiddenName => HiddenNameOf(HiddenKey);
    private static string HiddenNameOf(string key) => Hash(key)[..16];
    /// <summary>What was last known of the site shown by a browser holds for one screen: the user's bank and the page of an agent are two
    /// windows of the same app.</summary>
    private string SiteScope => hidden ? stateDevice + "\0" + HiddenName : stateDevice;
    private string HiddenFile => Path.Join(stateRoot, "hidden-screens.json");
    private Dictionary<string, DateTimeOffset> HiddenOpen() => hiddenKept ??= HiddenWritten();
    private Dictionary<string, DateTimeOffset> HiddenWritten()
    {
        var written = new Dictionary<string, DateTimeOffset>();
        try
        {
            if (File.Exists(HiddenFile) && JsonNode.Parse(File.ReadAllText(HiddenFile)) is JsonObject saved)
                foreach (var (key, used) in saved)
                    if (DateTimeOffset.FromUnixTimeSeconds(used!.GetValue<long>()) is var at && DateTimeOffset.UtcNow - at < HiddenRemembered)
                        written[key] = at;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or FormatException) { NativeJournal.EngineOnce("background screens of another engine unknown", e); }
        return written;
    }
    private void KeepHidden(string key, bool open)
    {
        var known = HiddenOpen();
        var fresh = known.ContainsKey(key) && hiddenWritten.TryGetValue(key, out var at) && DateTimeOffset.UtcNow - at < TimeSpan.FromMinutes(1);
        if (open)
            known[key] = DateTimeOffset.UtcNow;
        else
            known.Remove(key);
        if (open && fresh)
            return;
        // Shared by every engine of the PC: read again, one key changed, replaced as a whole.
        var written = HiddenWritten();
        if (open)
            written[key] = known[key];
        else
            written.Remove(key);
        var temporary = HiddenFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, new JsonObject(written.Select(k => KeyValuePair.Create(k.Key, (JsonNode?)JsonValue.Create(k.Value.ToUnixTimeSeconds())))).ToJsonString());
            File.Move(temporary, HiddenFile, true);
            hiddenWritten[key] = DateTimeOffset.UtcNow;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            NativeJournal.EngineOnce("background screens not written down", e);
            File.Delete(temporary);
        }
    }
    private bool OnHidden(string tool, JsonObject args)
    {
        // map(action="open") opens a page as launch does; web reads the page of the app one works in.
        var opens = tool is "launch" or "draft" || tool is "map" or "phone_map" && Str(args, "action") == "open";
        (hiddenOpens, hiddenAny, hiddenDrawn) = (opens, opens && Str(args, "screen") == "background", false);
        // map(action="note") keeps the page the agent is showing. A tab named by its number, or the list of tabs, is on no screen.
        var notes = tool is "map" or "phone_map" && Str(args, "action") == "note";
        if (!opens && !notes && tool is not ("look" or "act" or "web") || tool == "web" && (Str(args, "action") == "tabs" || args["tab"] is not null))
            return false;
        var asked = Str(args, "screen");
        if (asked is not ("" or "background" or "phone") && !System.Text.RegularExpressions.Regex.IsMatch(asked, @"^b[a-z0-9]{6}\z"))
            throw new ArgumentException("screen: background, phone, or the name of a background screen as launch gave it");
        if (Shared && asked.StartsWith('b') && asked != "background")
        {
            TakeUp(asked);
            hiddenId = asked;
        }
        // Left aside, the call would go to the screen of this session, or to the user's.
        if (!Shared && asked is not ("" or "background" or "phone"))
            throw new InvalidOperationException("A name of a background screen is for clients without sessions: this session has one background screen and gives no name. Leave screen out: launch(app) opens it, the other calls follow it there");
        if (opens)
        {
            if (asked != "phone")
            {
                hiddenDrawn = Shared && hiddenId.Length == 0 && query.HasHidden;
                if (hiddenDrawn)
                {
                    hiddenId = hiddenAgain is { Length: > 0 } drawn ? drawn : "b" + System.Security.Cryptography.RandomNumberGenerator.GetString("cdfghjkmnpqrstvwxz", 6);  // no digit: it would pass for a code, and be masked
                    TakeUp(hiddenId);
                }
                // Before anything can refuse it: the steps meant for an app that did not open must not go to the user's screen.
                if (query.HasHidden)
                    KeepHidden(HiddenKey, open: true);
                return query.HasHidden;
            }
            // The work moves to the user's screen: look and act follow it there.
            if (!Shared && HiddenOpen().ContainsKey(HiddenKey))
                CloseHidden();
            return false;
        }
        if (asked == "phone")
            return false;
        if ((hiddenId.Length > 0 || !Shared) && HiddenOpen().ContainsKey(HiddenKey))
        {
            KeepHidden(HiddenKey, open: true);
            return true;
        }
        if (hiddenId.Length > 0)
            throw new HiddenClosedException();
        var mine = Shared ? HiddenOpen().Where(k => k.Key.StartsWith(HiddenBase + "\0", StringComparison.Ordinal) && DateTimeOffset.UtcNow - k.Value < HiddenRecent).Select(k => k.Key.Split('\0')[^1]).Where(name => !OfAnother(name)).ToList() : [];
        if (mine.Count > 0 && mine.All(hiddenEmpty.Contains))
            throw new InvalidOperationException("Nothing sent: the last launch opened nothing. Launch the app again, or give screen=\"phone\" for the user's own");
        if (mine.Count > 0)
            throw new InvalidOperationException($"Which screen? Give screen=\"{string.Join("\" or \"", mine.Where(m => !hiddenEmpty.Contains(m)))}\" (the background screen your launch named; others belong to other conversations), or screen=\"phone\" for the user's own");
        // Opened without a name by an engine that did not tell the conversations of this session apart: perhaps by this one, which still
        // believes it is there.
        if (Shared && HiddenOpen().TryGetValue(HiddenBase, out var unnamed) && DateTimeOffset.UtcNow - unnamed < HiddenRecent)
            throw new HiddenClosedException();
        if (asked == "background")
            throw new InvalidOperationException("Nothing is open in the background in this session: launch(app) opens it there first");
        // A session that has seen nothing yet may follow one that worked in the background: a client opens a new one by itself when the
        // service has restarted, and its next step would go to the user's screen.
        if (tool == "act" && query.HasHidden && !sessions.ContainsKey(HiddenBase))
            throw new InvalidOperationException("This session has no screen yet: nothing sent. launch(app) opens one in the background; look, or screen=\"phone\", is for the user's own");
        return false;
    }
    /// <summary>A hidden screen that went away stays the one of its session: every call says so until launch opens another or
    /// screen="phone" is asked for. Falling back to the user's screen would press there what was aimed at the other.</summary>
    private NativeScreen Shot(bool image) => hidden ? query.HiddenScreen(HiddenName, image) : query.Screen(image);
    /// <summary>A page that slides in on the hidden screen is first read where nobody could press it, outside. On the user's screen
    /// most of its elements may have no size yet; one without any (a game) has nothing to place.</summary>
    private bool Placed(NativeScreen screen) => !HasTree(screen) || ScreenParser.ParseXml(screen.Xml) is var all
        && all.Count(e => e.Right > e.Left && e.Bottom > e.Top) is var placed && (hidden ? placed > 0 : placed * 2 >= all.Count);
    /// <summary>What there is to say besides the result, said once.</summary>
    private string Warning()
    {
        var said = presenceWarning.Length > 0 ? " ⚠" + presenceWarning : "";
        presenceWarning = "";
        return said;
    }
    private void CloseHidden()
    {
        query.HiddenClose(HiddenName);
        KeepHidden(HiddenKey, open: false);
        ForgetScreen(hiddenId);
        leavesUnsent = leavesAsked = null;
    }
    /// <summary>The conversation is over: its apps go back behind the user's screen. On the phone in use alone; another one, or one that
    /// does not answer, closes them after its 20 minutes. Its entry stays: an expired session can come back under the same id, and must
    /// hear that its screen is closed.</summary>
    private void CloseHiddenOf(string session) => CloseScreens(k => k.StartsWith(session + "\0", StringComparison.Ordinal));
    private void CloseScreens(Func<string, bool> which)
    {
        foreach (var key in HiddenOpen().Keys.Where(which).ToList())
        {
            try
            {
                query.HiddenClose(HiddenNameOf(key));
            }
            catch (Exception e) when (NativeSafety.Recoverable(e)) { NativeJournal.Engine("background screen left to close by itself", e); }
        }
    }
    /// <summary>The name given to an agent of this client for a screen of the phone, null when it is not one of theirs.</summary>
    private string? MineAt(string holder) => Shared ? HiddenOpen().Keys.Where(k => k.StartsWith(HiddenBase + "\0", StringComparison.Ordinal) && HiddenNameOf(k) == holder).Select(k => k.Split('\0')[^1]).FirstOrDefault(name => !OfAnother(name)) : null;
    /// <summary>Starts an activity where the call works. On the user's screen: once they have left the phone, its trusted lock
    /// lifted; Held says that a lock screen stayed. Unseen: none of that matters, and a phone that has no hidden screen
    /// falls back to the user's.</summary>
    /// <param name="command">am start -W and its arguments.</param>
    private (string Output, bool Held, NativeScreen Screen) StartActivity(List<string> command, string package)
    {
        var fallback = "";
        if (hidden)
            try
            {
                NativeSafety.StopGuard();
                NativeJournal.Via("helper:hidden");
                var said = StartHidden(package, [.. command.Skip(2)]);
                return (said, false, new("mWakefulness=Awake\nisKeyguardShowing=false", "<hierarchy/>", 0, 0, null));
            }
            catch (HiddenElsewhereException e)
            {
                if (hiddenOpens)
                    NativeSafety.GiveAccordBack();
                if (hiddenAny || MineAt(e.Holder) is not { } name)
                {
                    e.Asker = hiddenId;
                    throw;
                }
                // Still written down, which keeps the next steps off the user's screen; never offered, since nothing is under it.
                if (hiddenDrawn)
                    hiddenEmpty.Add(hiddenId);
                // These conversations share a session: which of them opened it, only the agent knows.
                throw new InvalidOperationException($"This app is already open on the background screen {name}{HiddenElsewhereException.Since(e.Unused)}: nothing started. If this conversation opened it, go on there with screen=\"{name}\"; else launch with screen=\"background\", which waits for the app");
            }
            catch (HiddenUnsupportedException e)
            {
                KeepHidden(HiddenKey, open: false);
                hidden = false;
                NativeJournal.Engine("no background screen on this phone, the user's is used", e);
                fallback = " This phone has no background screen (Android 14 or later needed): opened on the user's screen.";
            }
        var screen = Read();
        WaitForOwner(screen);
        begun = true;
        screen = LiftTrustedLock(screen);
        KeepScreenAwake(screen);
        // Behind a lock screen that stays, no window is drawn: `am start -W` would hold the call until Android gives up,
        // and every later wait would add its own. The intent leaves without waiting and the answer comes at once.
        var held = Locked(screen);
        if (held)
            command.Remove("-W");
        var output = Shell(command.ToArray());
        lastInput = DateTimeOffset.UtcNow;
        presenceWarning += fallback;
        return (output, held, screen);
    }
    /// <summary>A gesture on the hidden screen. Asleep, the phone drops touches: the helper then presses, holds and scrolls by
    /// accessibility actions; for the rest (a swipe, a drag, a pinch, a button that has no such action) the phone is woken, and
    /// its lock screen lights up without anything else changing for the user.</summary>
    private void HiddenGesture(string[] gesture)
    {
        NativeSafety.StopGuard();
        NativeJournal.Via("helper:hidden");
        if (gesture[0] is "tap" or "swipe" && pressing is { IsOcr: false, Web: < 0 } control)
            gesture = [.. gesture, "|", .. new[] { control.Left, control.Top, control.Right, control.Bottom }.Select(n => n.ToString(CultureInfo.InvariantCulture)), control.ClassName, control.ResourceId];
        try
        {
            SendUnseen(() => SendHidden(gesture));
        }
        catch (Exception e) when (e is TimeoutException or IOException and not AndroidQuery.HelperUnreachableException)
        {
            NativeSafety.Cancellation.Value.ThrowIfCancellationRequested();
            throw new NativeSafety.LinkLost(e.Message, e);
        }
    }
    private void SendHidden(string[] gesture)
    {
        if (query.HiddenInput(HiddenName, gesture))
            return;
        adb.Shell("input keyevent KEYCODE_WAKEUP");
        for (var until = DateTime.UtcNow.AddSeconds(2); DateTime.UtcNow < until;)
        {
            NativeSafety.StopGuard();
            Thread.Sleep(120);
            if (!query.HiddenInput(HiddenName, gesture))
                continue;
            presenceWarning += " This gesture needs the phone awake: its screen was turned on.";
            return;
        }
        throw new InvalidOperationException("The phone sleeps, drops this gesture and did not wake: nothing sent");
    }
    /// <summary>A paste goes through the clipboard of the phone, the user's: not while they are using it. Their last touch cannot be
    /// told from ours on an awake phone, so any recent one counts.</summary>
    private void WaitForClipboard()
    {
        bool InUse() => System.Text.RegularExpressions.Regex.IsMatch(Shell("sh", "-c", "dumpsys power | grep mWakefulness="), "mWakefulness=Awake") && Idle() is { } idle && idle < OwnerActiveSeconds;
        for (var until = DateTime.UtcNow.AddSeconds(20); InUse(); Thread.Sleep(300))
        {
            NativeSafety.StopGuard();
            if (DateTime.UtcNow >= until)
                throw new NativeSafety.UserActive("This field only takes a paste, which needs the clipboard, and the user is using the phone: nothing typed");
        }
    }
    /// <summary>False: this field takes no text this way (it already holds some, or it is drawn by a web page), nothing written.</summary>
    private bool TypeHidden(string text, UiElement field)
    {
        NativeSafety.StopGuard();
        NativeJournal.Via("helper:hidden");
        try
        {
            return query.HiddenType(HiddenName, field.PackageName, field.RawText, text);
        }
        catch (Exception e) when (e is IOException or TimeoutException)
        {
            throw new NativeSafety.LinkLost("Typing interrupted; effect unknown, observe before any new decision. " + e.Message, e);
        }
    }

    /// <summary>Checks or unchecks several items in one step (photos, mails, boxes). Every item is judged before the first press,
    /// found again in its place before its own, and read back at the end: only what shows on or off can be named, so that no
    /// press of the row opens, sends or deletes anything.</summary>
    private bool TapEach(JsonObject step, ActRun run, System.Diagnostics.Stopwatch began, NativeScreen screen, List<UiElement> elements)
    {
        if (step["target"] is not null)
            throw new ArgumentException("Use either target or targets");
        run.UnstableTarget = true;
        run.Package = Foreground(screen);
        var items = new List<(string Name, UiElement Element)>();
        var wrong = new List<string>();
        foreach (var target in step["targets"]!.AsArray())
        {
            (int X, int Y, UiElement? Element) found;
            try
            {
                found = Resolve(target, elements, screen: screen);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                wrong.Add($"{target}: {e.Message}");
                continue;
            }
            var (x, y, element) = found;
            // On a web page, what is really under the finger is what gets judged.
            element = OnPage(target, x, y, element, elements, moving: false, confirmed: Bool(step, "confirm"));
            if (Unseen(screen, elements, x, y))
                throw new NativeSafety.GuardRefusal($"{target}: this web page could not be read on its image: nothing pressed", "unread_page");
            if (element is not { Checkable: true })
                throw new InvalidOperationException($"{target} shows neither on nor off: targets only checks or unchecks. Nothing pressed (a long_press on the first photo or mail usually starts a selection)");
            if (Keyboard(screen) is { } keys && y >= keys.Top && y < keys.Bottom && x >= keys.Left && x < keys.Right)
                throw new InvalidOperationException($"{target} is under the keyboard: nothing pressed; close it first (key back)");
            if (items.Any(i => ReferenceEquals(i.Element, element)))
                throw new ArgumentException($"{target} is named twice: nothing pressed");
            Guard(screen, elements, step, element, "tap");
            items.Add((target!.ToString(), element));
        }
        // All of them at once, so that one more call is enough.
        if (wrong.Count > 0)
            throw new InvalidOperationException($"nothing pressed, {wrong.Count} of {step["targets"]!.AsArray().Count} cannot be: {string.Join("; ", wrong)}. Check the others first, then scroll");
        if (items.Count == 0)
            throw new ArgumentException("targets is empty");
        var now = elements;
        var view = screen;
        for (var i = 0; i < items.Count; i++)
        {
            var (name, element) = items[i];
            if (i > 0)
            {
                try
                {
                    NativeSafety.StopGuard();
                }
                catch (NativeSafety.EmergencyStop)
                {
                    run.Reports.Add($"Pressed {i} of {items.Count} before the emergency stop");
                    throw;
                }
                // As between two notches of a scroll: a finger must have had the time to come after our own touch, to be told from it.
                if (!hidden && lastInput.AddMilliseconds(3 * Tuning.OwnInputMs) - DateTimeOffset.UtcNow is { Ticks: > 0 } early)
                    Thread.Sleep(early);
                view = Read(ocr: false);
                now = Elements(view);
                try
                {
                    StillOurs(view, run.Package);
                }
                catch (NativeSafety.UserActive) { throw new NativeSafety.UserActive($"The user touched the phone meanwhile: stopped after {i} of {items.Count}"); }
            }
            // The first items checked may bring a bar over the last ones, or move the page.
            var still = Foreground(view) == run.Package && Same(element, now) is { } same && SamePlace(same, element) && same.Checked == element.Checked ? same : null;
            if (still is null || ClearPoint(still, now, out _) is not { } at)
                throw new InvalidOperationException($"{name} moved or was covered after {i} of {items.Count}: stopped there; the list below says what is on");
            if (i > 0)
            {
                Guard(view, now, step, still, "tap");
                if (OnPage(JsonValue.Create($"{at.X},{at.Y}"), at.X, at.Y, still, now, moving: false, confirmed: Bool(step, "confirm")) is not { } under || !SamePlace(under, still) || !SameNode(under, still))
                    throw new InvalidOperationException($"{name} was covered after {i} of {items.Count}: stopped there; the list below says what is on");
            }
            run.Sending = true;
            pressing = still;
            NativeJournal.Via("adb:input");
            Shell("input", "tap", at.X.ToString(CultureInfo.InvariantCulture), at.Y.ToString(CultureInfo.InvariantCulture));
            run.Sent = true;
            lastInput = DateTimeOffset.UtcNow;
            KeepScreenAwake(view);
        }
        // Found again by its place, its row must still say the same: a list that moved by one row puts another item there. Once pressed,
        // its own words may tell its state ("OFF", "ON"): the rest of the row then speaks for it, when it has any.
        UiElement? Same(UiElement item, List<UiElement> page, bool pressed = false)
        {
            if (FollowTarget(item, page) is not { } found)
                return null;
            var (was, now) = (RowWords(item, elements), RowWords(found, page));
            return was == now && (was.Length > 0 && pressed || found.RawText == item.RawText && found.RawDescription == item.RawDescription) ? found : null;
        }
        static string RowWords(UiElement item, List<UiElement> page)
        {
            // The row: what the list holds directly, down to the item; without a list, what holds the item.
            var list = ListOf(item, page)?.ZPath;
            var next = list is null ? -1 : item.ZPath.IndexOf('/', list.Length + 1);
            var row = next > 0 ? item.ZPath[..next] : item.ZPath.LastIndexOf('/') is > 0 and var cut && list is null ? item.ZPath[..cut] : item.ZPath;
            return string.Join('\n', page.Where(e => !SamePlace(e, item) && e.Window == item.Window && !e.Checkable && e.CenterY >= item.Top && e.CenterY < item.Bottom && (e.RawText + e.RawDescription).Length > 0 && e.ZPath.StartsWith(row + "/", StringComparison.Ordinal)).Select(e => e.RawText + "\t" + e.RawDescription));
        }
        List<string> Left(NativeScreen shown)
        {
            var after = Elements(shown);
            return items.Where(i => Same(i.Element, after, pressed: true) is not { } same || same.Checked == i.Element.Checked).Select(i => i.Name).ToList();
        }
        var settled = SettleAfter(view, shown => Left(shown).Count == 0, more: true);
        var missed = Left(settled);
        var done = missed.Count == 0;
        run.Reports.Add(done ? $"✓ tap: {items.Count} of {items.Count} changed" : $"~ tap: {items.Count - missed.Count} of {items.Count} changed, not read back: {string.Join(", ", missed)}; do not repeat without looking");
        NativeJournal.Write("tap", Foreground(settled), done ? "✓" : "~", began.Elapsed.TotalMilliseconds);
        run.AllVerified &= done;
        run.ImageWanted = !done;
        return done;
    }
}
