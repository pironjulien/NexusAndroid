using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NexusAndroid;

public sealed partial class NativeEngine
{
    private readonly AdbClient adb;
    private readonly IAndroidQuery query;
    // A read this call showed a protected (banking, identity) app: the helper's accessibility connection is handed
    // back once the call ends, not after the 45 s idle delay.
    private bool protectedScreenRead;
    private readonly Func<IPhoneControl> control;
    private readonly Func<string, int, NativeScreen, IVideoRecorder> recorder;
    private readonly object gate = new();
    private string verifiedHardwareForOperation = "";
    private sealed class SessionState
    {
        public List<UiElement> Last = [];
        public NativeScreen? Screen;
        public DateTime Seen;
        public double Scale = 1, ScaleY = 1;
        public ImageChainResult? Image;
        public int ImageWidth, ImageHeight;
        public bool CoordinatesValid = true;
        public (string Key, byte[] Thumbnail)? Sent;
        // The last whole list the agent was given, null when it was only told changes since.
        public string? Listed;
    }

    private readonly Dictionary<string, SessionState> sessions = [];
    // The other phone the last call targeted (its hardware identity, else its serial), "" for the registered phone
    // (set under the gate): keys the screen state and the last input of each phone.
    private string stateDevice = "";
    private static string PhoneKey(AdbClient.PhoneEntry? target) => target is null ? "" : target.Identity.Length > 0 ? target.Identity : target.Serial;
    // For the journal alone: the app of the last screen this call read, null until it reads one. The look the [N] refer to
    // may be of an earlier call. Its own in each call, so sessions never mix.
    private static readonly AsyncLocal<string?> CallForeground = new();
    private SessionState Current
    {
        get
        {
            // One screen state per phone: the "[N]" of a look on one phone never targets another.
            var key = HiddenBase + (hidden ? "\0hidden\0" + hiddenId : "");
            if (!sessions.TryGetValue(key, out var state))
            {
                sessions[key] = state = new();
            }

            return state;
        }
    }
    // One numbering for the user's screen and the hidden one: a "[12]" read on one never names an element of the other.
    private readonly Dictionary<string, int> numbered = [];
    private int NextId() => numbered[HiddenBase] = numbered.GetValueOrDefault(HiddenBase) + 1;
    private List<UiElement> last { get => Current.Last; set => Current.Last = value; }
    private NativeScreen? lastScreen { get => Current.Screen; set => Current.Screen = value; }
    private DateTime lastSeen { get => Current.Seen; set => Current.Seen = value; }
    private double imageScale { get => Current.Scale; set => Current.Scale = value; }
    private readonly string stateRoot;
    private static readonly HashSet<string> Gestures = ["tap", "long_press", "double_tap", "type", "clear", "key", "swipe", "scroll", "wait", "open_url", "zoom", "drag"];
    public NativeEngine(AdbClient client, IAndroidQuery? queryClient = null, string? localState = null, Func<IPhoneControl>? controller = null, Func<string, int, NativeScreen, IVideoRecorder>? videoRecorder = null)
    {
        adb = client;
        query = queryClient ?? new AndroidQuery(client);
        control = controller ?? (() => new PhoneControl(adb, query));
        recorder = videoRecorder ?? ((remote, seconds, screen) => new AdbVideoRecorder(adb, remote, seconds, screen.Width, screen.Height));
        stateRoot = localState ?? Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusAndroid", "state");
        phoneLockPath = localState is null ? Path.Join(Tools.Home, ".nexus", "android.lock") : Path.Join(localState, "android.lock");
        awakePath = localState is null ? Path.Join(Tools.Home, ".nexus", "nexus-android", "awake.json") : Path.Join(localState, "awake.json");
        Directory.CreateDirectory(stateRoot);
    }
    private static string Str(JsonObject a, string key, string fallback = "") => a[key]?.ToString() ?? fallback;
    private static bool Bool(JsonObject a, string key) => a[key]?.GetValue<bool>() == true;
    private static int Num(JsonObject a, string key, int fallback) => a[key] is null ? fallback : a[key]!.GetValue<int>();
    // Claude Code shows structuredContent alone when a tool returns it: the text report rides along in it as "text",
    // otherwise checkup and the other reports reached Claude as their bare fields.
    private static JsonObject Text(string text, JsonObject? structured = null, bool codes = false)
    {
        var masked = NativeSafety.Mask(text, codes: codes);
        var data = NativeSafety.MaskJson(structured);
        if (data is JsonObject fields && !fields.ContainsKey("text"))
            fields["text"] = masked;
        return new()
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = masked }),
            ["structuredContent"] = data
        };
    }
    /// <summary>What was read, followed by one warning line when it holds text that reads like orders to an AI.</summary>
    private static JsonObject Flagged(JsonObject result)
    {
        if (NativeSafety.InjectionNote(string.Join('\n', result["content"]!.AsArray().Select(b => b!["text"]?.ToString() ?? ""))) is { } note)
            result["content"]!.AsArray().Add((JsonNode?)new JsonObject { ["type"] = "text", ["text"] = note });
        return result;
    }
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static bool Mutating(string[] args) => args.Length > 0 && args[0] switch
    {
        "input" or "wm" or "svc" => true,
        "am" => args.Skip(1).Any(a => a is "start" or "force-stop" or "broadcast"),
        "settings" => args.Length > 1 && args[1] == "put",
        "cmd" => args.Any(a => a is "execute-app-function" or "set-location-enabled" or "set_dnd" or "--set"),
        "pm" => args.Any(a => a is "clear" or "uninstall"),
        "sh" => args.Any(a => a.Contains("input ", StringComparison.Ordinal)),
        _ => false,
    };
    // A first input of the step in progress has left: a stop between two of them (notches, a tap then its text) is no plain failure.
    private bool inputLeft;
    private string Shell(params string[] args)
    {
        if (hidden && args[0] == "input")
        {
            HiddenGesture(args[1..]);
            inputLeft = true;
            return "";
        }
        if (hidden && args[0] == "sh" && Mutating(args))
            throw new InvalidOperationException("This gesture has no way to the background screen: nothing sent");
        if (!Mutating(args))
            return adb.Shell(string.Join(' ', args.Select(NativeSafety.Quote)));
        NativeSafety.StopGuard();
        begun = true;
        NativeJournal.ViaDefault("adb:shell");
        try
        {
            var said = adb.Shell(string.Join(' ', args.Select(NativeSafety.Quote)));
            inputLeft = true;
            return said;
        }
        // The command may have reached the phone before the link dropped: its effect is unknown, not a plain failure.
        catch (Exception e) when (e is TimeoutException or IOException || e is InvalidOperationException && AdbClient.LinkLost(e.Message))
        {
            NativeSafety.Cancellation.Value.ThrowIfCancellationRequested();
            throw new NativeSafety.LinkLost(e.Message, e);
        }
    }
    /// <summary>One tool call, and its one line in the common Nexus journal whatever ends it: a result, a guard-rail
    /// refusal, or a failure before any gesture (invalid arguments, phone busy with another agent, no device).</summary>
    public JsonObject Execute(string name, JsonObject args)
    {
        var began = System.Diagnostics.Stopwatch.StartNew();
        // One id for the call and every step it runs, so a failed step is found with its act.
        var call = new NativeJournal.Call();
        var outer = NativeJournal.Current.Value;
        NativeJournal.Current.Value = call;
        CallForeground.Value = null;
        try
        {
            var result = RunOnceFree(name, args);
            // An act stopped by a failed or refused step did not do what was asked: the call says so, with the step's
            // cause, instead of "~" (not read back).
            var outcome = call.StepError is not null ? "✗" : call.Unverified ? "~" : "✓";
            NativeJournal.WriteCall(name, CallForeground.Value, outcome, began.Elapsed.TotalMilliseconds, call.StepError);
            return result;
        }
        catch (Exception e)
        {
            NativeJournal.WriteCall(name, CallForeground.Value, "✗", began.Elapsed.TotalMilliseconds, e);
            throw;
        }
        finally { NativeJournal.Current.Value = outer; }
    }
    /// <param name="work">What to do once the phone of the call is held, in place of the tool: the end of a call that left it meanwhile.</param>
    private JsonObject Run(string name, JsonObject args, Func<JsonObject>? work = null)
    {
        NativeSchemas.Validate(name == "phone_map" ? "map" : name, args);
        // The server's own journal is on the PC: read without the phone, its lock or a device.
        if (name == "logs" && Str(args, "kind") == "tool")
            return ToolLogs(args);
        if (name == "capture" && Str(args, "action") == "record")
        {
            var start = args.DeepClone().AsObject();
            start["action"] = "start";
            start["seconds"] = Num(args, "seconds", 30);
            if (Num(start, "seconds", 0) > VideoPlainSeconds)
                throw new ArgumentException($"record waits for the end of the video, {VideoPlainSeconds} s at most: nothing recorded. For a longer one, start (up to {VideoMaxSeconds} s), then stop");
            (IVideoRecorder Recorder, VideoHold Hold)? begins = null;
            Run("capture", start, () =>
            {
                var said = Capture(start);
                begins = (video!, videoHold!);
                videoHold!.Awaited = true;
                return said;
            });
            var (recording, mine) = begins!.Value;
            try
            {
                recording.WaitForExitAsync(NativeSafety.Cancellation.Value).GetAwaiter().GetResult();
                var stop = new JsonObject { ["action"] = "stop" };
                // Another conversation may share this session: its video is not this one.
                return Run("capture", stop, () => videoHold == mine ? StopVideo(stop) : throw new InvalidOperationException("This video was ended by another call, or its phone has left: nothing to collect here"));
            }
            catch (OperationCanceledException)
            {
                DiscardVideo(NativeSafety.Session.Value ?? "stdio", mine);
                throw;
            }
            finally { mine.Awaited = false; }
        }
        if (name == "files" && work is null && Str(args, "action") is "pull" or "push")
            return FileCopy(args);
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!Monitor.TryEnter(gate, 80))
        {
            NativeSafety.Cancellation.Value.ThrowIfCancellationRequested();
            if (DateTime.UtcNow >= deadline)
                throw new IOException("Phone busy with another agent, no action sent");
        }
        try
        {
            using var lease = new PhoneLease(phoneLockPath);
            if (name == "capture" && work is null && LateStop(Str(args, "action")) is { } saved)
                return saved;
            var stopping = name == "capture" && Str(args, "action") is "stop" or "discard" && video is not null;
            // Stopping a video always goes to the phone it records, whatever device says, found again by its identity:
            // its USB or Wi-Fi address may have changed since the start.
            var target = stopping ? VideoPhoneNow() : adb.ResolveDevice(args["device"]?.GetValue<string>());
            var key = PhoneKey(target);
            // The video's foreground watch reads the selected phone: switching phones mid-recording would watch the
            // wrong one. A recording whose phone left is abandoned, so that phone's absence never blocks the others.
            if (video is not null && key != videoKey)
            {
                if (!VideoPhoneConnected())
                    AbandonVideo();
                else if (!PutVideoAside())
                    throw new InvalidOperationException(VideoInTheWay() + ". Nothing done");
            }
            adb.RequestedSerial = target?.Serial;
            NativeSafety.Device.Value = target is null ? null : $"{target.Name} ({target.Serial})";
            stateDevice = key;
            callTarget = target;
            if (name is not ("checkup" or "phone") && !adb.EnsureDevice())
                throw new IOException("No authorized Android device connected; use checkup for connection details");
            // Once the phone of this call is the one selected: a screen closed here is on that phone.
            hidden = OnHidden(name, args);
            verifiedHardwareForOperation = adb.VerifiedSelectedHardwareIdentity ?? "";
            if (name is not ("checkup" or "phone"))
                RestoreExpiredAwake();
            if (work is not null)
                return work();
            return name switch
            {
                "phone" => Phone(),
                "checkup" => Checkup(args),
                "look" => Look(args),
                "act" => Act(args),
                "launch" => Launch(args),
                "messages" => Flagged(Messages(args)),
                "draft" => Draft(args),
                "notifications" => Flagged(Notifications(args)),
                "files" => Files(args),
                "capture" => Capture(args),
                "logs" => Logs(args),
                "clipboard" => Flagged(Clipboard(args)),
                "info" => Info(args),
                "settings" => Settings(args),
                "functions" => Functions(args),
                "web" => Flagged(Web(args)),
                "apps" => Apps(args),
                "phone_map" or "map" => Map(args),
                _ => throw new ArgumentException("Unknown tool: " + name)
            };
        }
        finally
        {
            if (protectedScreenRead)
            {
                protectedScreenRead = false;
                try
                {
                    query.Release();
                }
                catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException)
                {
                    // Not handed back now: the helper's own 45 s idle rule still does it. Journaled, never hidden.
                    NativeJournal.Write("release", null, "✗", 0, e);
                }
            }
            // The client dropped this call: the list it gave was never received.
            if (NativeSafety.Cancellation.Value.IsCancellationRequested)
                Current.Listed = null;
            verifiedHardwareForOperation = "";
            NoteUnsent();
            wordless = spoken = hidden = false;
            hiddenId = "";
            pressing = null;
            adb.RequestedSerial = null;
            NativeSafety.Device.Value = null;
            Monitor.Exit(gate);
        }
    }
    /// <param name="ocr">On a screen only OCR can read, take the image it needs.</param>
    private NativeScreen Read(bool image = false, bool ocr = true)
    {
        var pictured = image || ocr && OnImage;
        NativeScreen screen;
        ScreenMovingException? moved = null;
        try
        {
            screen = Shot(pictured);
        }
        catch (ScreenMovingException e) when (!image && pictured)
        {
            moved = e;
            screen = Shot(false);
        }
        CallForeground.Value = Foreground(screen);
        var packages = Packages(screen);
        if (AndroidPolicy.IsProtectedPackage(Foreground(screen)) || packages.Any(AndroidPolicy.IsProtectedPackage) || Packages(screen with { Xml = screen.Over }).Any(AndroidPolicy.IsProtectedPackage))
            protectedScreenRead = true;
        NoteSites(screen, SiteScope, packages);
        screen = WithPages(screen, ocr);
        // The image was only for its words: a tree that has its own does without. Said once the web pages are laid, since
        // the browser's bar has words whether its page is read or not.
        if (moved is not null && screen.Image is null && !TreeSpeaks(screen))
            throw moved;
        if (!hidden)
            ObserveRecording(screen);
        if (lastScreen is not null && (lastScreen.Width != screen.Width || lastScreen.Height != screen.Height))
        {
            Current.CoordinatesValid = false;
        }
        spoken = ImageSeen && TreeSpeaks(screen);
        // Back on a screen without words after one that had some: its image is read after all.
        return ocr && !pictured && OnImage && screen.Image is null ? Read() : screen;
    }
    // Set inside a batch by WithWords: the screen reached has no text of its own, only words on its image. Cleared when the
    // call ends.
    private bool wordless;
    // The last screen read in this call has words of its own, whatever the last look or the batch met before it.
    private bool spoken;
    /// <summary>Words were read on an image: at the last look, or since in this batch.</summary>
    private bool ImageSeen => wordless || last.Any(e => e.IsOcr);
    /// <summary>The words of the current screen are read on its image.</summary>
    private bool OnImage => ImageSeen && !spoken;
    /// <summary>The tree names what is on the screen, with no web page left to the image.</summary>
    private static bool TreeSpeaks(NativeScreen screen) => HasWords(screen) && DrawnPages(screen).Count == 0;
    /// <summary>The same screen with its image when its tree names nothing (a game, a drawn app), so that its words can be
    /// read. The image stays out while the screen moves or turns.</summary>
    private NativeScreen WithWords(NativeScreen screen)
    {
        if (screen.Image is null && !HasWords(screen))
            try
            {
                screen = Read(image: true);
            }
            catch (IOException) { /* moving or turning; a lost link says so at the next read */ }
        wordless = screen.Image is not null && !HasWords(screen);
        return screen;
    }
    /// <summary>Reads for a wait: the tree first, its image only when it names nothing. A screen that moves is read without
    /// its image, and the wait goes on.</summary>
    private NativeScreen ReadWords()
    {
        wordless = false;
        NativeScreen screen;
        try
        {
            screen = Read();
        }
        catch (ScreenMovingException) { screen = Read(ocr: false); }
        return WithWords(screen);
    }
    private static bool HasWords(NativeScreen screen) => ScreenParser.ParseXml(screen.Xml).Any(e => e.Text.Length > 0 || e.ContentDesc.Length > 0);
    // Windows could not read the last image given to it (no OCR language installed).
    private bool ocrFailed;
    private static List<string> Packages(NativeScreen screen) => Regex.Matches(screen.Xml, @"\bpackage=([""'])(.*?)\1").Select(m => m.Groups[2].Value).Distinct().ToList();
    // The browsers whose last address seen is a protected site, by phone. An address bar scrolled away or being edited
    // says nothing: the last verdict holds until the bar shows another address. Shared by every session, and read by the
    // recording's watch: locked on itself.
    private readonly HashSet<(string Phone, string Package)> protectedSites = [];
    private const int ProtectedSitesKept = 64;
    private void NoteSites(NativeScreen screen, string phone, List<string> packages)
    {
        var browsers = packages.Where(BrowserSites.Known).ToList();
        if (browsers.Count == 0 || BrowserSites.Tree(screen.Xml) is not { } tree)
            return;
        foreach (var browser in browsers)
            if (BrowserSites.OnProtectedSite(tree, browser) is { } isProtected)
                SetProtectedSite(browser, phone, isProtected);
    }
    private bool OnProtectedSite(string package, string phone)
    {
        lock (protectedSites)
            return protectedSites.Contains((phone, package));
    }
    /// <summary>The element belongs to the page of a protected site, not to the browser around it. In a window over the app,
    /// that window alone says it.</summary>
    private bool OnProtectedPage(NativeScreen screen, UiElement element)
    {
        if (element.Window == 0)
            return OnProtectedSite(element.PackageName, SiteScope) && !BrowserSites.OwnControl(BrowserSites.Tree(screen.Xml), element);
        if (!BrowserSites.Known(element.PackageName))
            return false;
        var window = OverWindows(screen).ElementAtOrDefault(element.Window - 1);
        return window is null || ProtectedOver(screen, window, element.PackageName, SiteScope) && !BrowserSites.OwnControl(window, element with { ZPath = string.Join('/', element.ZPath.Split('/').Skip(2).Prepend("0:0")) });
    }
    /// <summary>Each window over the app as a tree of its own, lowest first.</summary>
    private static List<XElement> OverWindows(NativeScreen screen) => screen.Over.Length == 0 ? [] : BrowserSites.Tree(screen.Over)?.Elements("node").Select(window => new XElement("hierarchy", window)).ToList() ?? [];
    /// <summary>A browser over another app whose address cannot be read is taken for a protected site; the own popup of the
    /// browser in front follows the site of its page.</summary>
    private bool ProtectedOver(NativeScreen screen, XElement window, string package, string phone) =>
        BrowserSites.OnProtectedSite(window, package) ?? (package != Packages(screen).FirstOrDefault() || OnProtectedSite(package, phone));
    /// <summary>Keys and typed text go to the active window alone, whatever a window over it marks as focused.</summary>
    private static bool HasFocus(UiElement? element) => element is { Focused: true, Window: 0 };
    /// <summary>A key goes to what has the focus: the page of a protected site, unless a field of the browser itself (its
    /// address bar) is being typed in. No focus told: the app in front.</summary>
    private bool KeyOnProtectedPage(NativeScreen screen, List<UiElement> elements)
    {
        var focused = elements.Where(HasFocus).ToList();
        if (focused.Count == 0)
            return OnProtectedSite(Foreground(screen), SiteScope);
        return focused.Any(e => OnProtectedPage(screen, e)) && !focused.Any(e => e.Editable && BrowserSites.Known(e.PackageName) && BrowserSites.OwnControl(BrowserSites.Tree(screen.Xml), e));
    }
    public void CloseSession(string session)
    {
        DiscardVideo(session);
        lock (gate)
        {
            foreach (var key in sessions.Keys.Where(k => k.StartsWith(session + "\0", StringComparison.Ordinal)).ToList())
                sessions.Remove(key);
            videosAside.Remove(session);
            CloseHiddenOf(session);
        }
        NativeSafety.ForgetSession(session);
    }
    public void Shutdown()
    {
        string? owner;
        lock (gate)
            owner = video is null ? null : videoHold?.Owner;
        if (owner is not null)
            DiscardVideo(owner);
        lock (gate)
        {
            using (pageLinkTimer)
                ClosePage();
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var previous = NativeSafety.Cancellation.Value;
            NativeSafety.Cancellation.Value = cleanup.Token;
            using (awakeTimer)
            {
                try
                {
                    using var lease = new PhoneLease(phoneLockPath);
                    if (SelectAwakeOwner(forceOwn: true))
                        RestoreExpiredAwake(forceOwn: true);
                }
                finally
                {
                    adb.RequestedSerial = null;
                    NativeSafety.Cancellation.Value = previous;
                }
            }
        }
    }
    private List<UiElement> Elements(NativeScreen screen)
    {
        var elements = ScreenParser.ParseXml(screen.Xml, screen.Over);
        // A web page that only the image shows: its words are read there, the rest of the screen stays the tree's.
        var drawn = DrawnPages(screen);
        if (drawn.Count == 0 && Named(elements) || screen.Image is null)
            return elements;
        try
        {
            var lines = WordsOf(screen.Image);
            ocrFailed = false;
            var all = string.Join(' ', lines.Select(l => l.Text));
            var (codeContext, asked) = (NativeSafety.HasCodeKeyword(all), NativeSafety.NamesCode(all) || ScreenParser.AsksCode(elements));
            var sourceOnly = codeContext && !NativeSafety.HasCodeKeyword(string.Join(' ', lines.Select(l => NativeSafety.WithoutSourceCode(l.Text))));
            var references = ScreenParser.References(elements, lines);
            var over = elements.Where(e => e.Window > 0).ToList();
            foreach (var line in lines)
            {
                var (midX, midY) = ((line.Left + line.Right) / 2, (line.Top + line.Bottom) / 2);
                // In a window over the app: that window's, unless its tree already says these words there.
                var there = over.Where(e => midX >= e.Left && midX < e.Right && midY >= e.Top && midY < e.Bottom).ToList();
                var words = NativeSafety.Comparable(line.Text);
                if (words.Length > 0 && there.Any(e => (NativeSafety.Comparable(e.RawText) + "\n" + NativeSafety.Comparable(e.RawDescription)).Contains(words, StringComparison.Ordinal)))
                    continue;
                var window = there.MaxBy(e => e.ZPath, StringComparer.Ordinal);
                var page = window?.PackageName ?? DrawnAt(screen, drawn, elements, midX, midY);
                if (drawn.Count > 0 && page is null)
                    continue;
                var masked = NativeSafety.MaskCodes(NativeSafety.Mask(line.Text), codeContext || window is not null, asked, window is not null ? NativeSafety.NoReference : references, sourceOnly && window is null);
                elements.Add(new("e" + (elements.Count + 1), masked, "", "OCR", page ?? Foreground(screen), line.Left, line.Top, line.Right, line.Bottom, (line.Left + line.Right) / 2, (line.Top + line.Bottom) / 2, true, false, true, false, false, false, false, false, line.Text, "ocr:" + (elements.Count + 1), "", true, Window: window?.Window ?? 0, Other: window?.Other ?? ""));
            }
        }
        catch (Exception e) when (e is IOException or System.Runtime.InteropServices.COMException)
        {
            ocrFailed = true;
            // Once per answer: a wait reads the image many times.
            if (!presenceWarning.Contains("Windows OCR unavailable", StringComparison.Ordinal))
                presenceWarning += " Windows OCR unavailable: " + e.Message;
        }
        return elements;
    }
    private static bool NoWindow(NativeScreen screen) => screen.Error.Contains("null root node", StringComparison.Ordinal);
    /// <summary>Why the screen could not be read, in words that say what to do.</summary>
    private string Unreadable(NativeScreen screen) => NoWindow(screen) ? hidden ? "The background screen shows no app (it closed, is still opening, or was taken by the user or by another conversation): look again, or launch it." : "No window can be read at this moment (an app opening, the phone waking): look again." : NativeSafety.Mask(screen.Error);
    /// <summary>The active window names something: words of a notification over it say nothing of it.</summary>
    private static bool Named(List<UiElement> elements) => elements.Any(e => e.Window == 0 && (e.Text.Length > 0 || e.ContentDesc.Length > 0));
    /// <summary>What a gesture on these ends is judged on: their own windows, the active one when there is no target.</summary>
    private static List<UiElement> JudgedOn(List<UiElement> elements, params UiElement?[] ends)
    {
        var windows = ends.OfType<UiElement>().Select(e => e.Window).DefaultIfEmpty(0).ToHashSet();
        return elements.Where(e => windows.Contains(e.Window)).ToList();
    }
    /// <summary>Whether the active window goes from one side of the screen to the other: a page on its way in or out does not yet.</summary>
    private static bool FillsWidth(NativeScreen screen) =>
        Regex.Match(screen.Xml, @"\bbounds=[""']\[(-?\d+),-?\d+\]\[(-?\d+),") is { Success: true } outer
        && int.Parse(outer.Groups[1].Value, CultureInfo.InvariantCulture) <= 0 && int.Parse(outer.Groups[2].Value, CultureInfo.InvariantCulture) >= screen.Width;
    private static string FocusedWindow(NativeScreen screen) => Regex.Match(screen.State, @"mCurrentFocus=Window\{(\w+)").Groups[1].Value;
    private static string Foreground(NativeScreen screen) => Regex.Match(screen.State, @"(?:mCurrentFocus|mFocusedApp)=[^\r\n]*?\s([\w.]+)/").Groups[1].Value;
    private static bool Locked(NativeScreen screen) => Regex.IsMatch(screen.State, @"(?:isKeyguardShowing|mShowingLockscreen|KeyguardShowing|mIsShowing|isStatusBarKeyguard)=true");
    private static bool LockKnown(NativeScreen screen) => Regex.IsMatch(screen.State, @"(?:isKeyguardShowing|mShowingLockscreen|KeyguardShowing|mIsShowing|isStatusBarKeyguard)=(true|false)");
    private static bool Sensitive(UiElement e) =>
        e.IsPassword
        || NativeSafety.Mask(e.RawText) != e.RawText
        || NativeSafety.Mask(e.RawDescription) != e.RawDescription
        || e.Text.Contains("[masked", StringComparison.OrdinalIgnoreCase)
        || e.ContentDesc.Contains("[masked", StringComparison.OrdinalIgnoreCase)
        || e.State.Contains("[masked", StringComparison.OrdinalIgnoreCase);
    /// <param name="answer">The screen that ends an act or a launch, not one asked for: a list the agent already holds is
    /// not sent again.</param>
    private JsonObject Look(JsonObject args, bool answer = false)
    {
        if (args["region"] is JsonArray region)
        {
            var full = Current.Image ?? throw new InvalidOperationException("No full image previously sent in this session");
            if (region.Count != 4)
                throw new ArgumentException("region needs four coordinates");
            var p = region.Select(n => (int)Math.Round(n!.GetValue<double>())).ToArray();
            var x1 = Math.Clamp(p[0], 0, full.Width);
            var y1 = Math.Clamp(p[1], 0, full.Height);
            var x2 = Math.Clamp(p[2], 0, full.Width);
            var y2 = Math.Clamp(p[3], 0, full.Height);
            if (x2 <= x1 || y2 <= y1)
                throw new ArgumentException("Empty region");
            var decoded = full.Pixels ?? ImageChain.Decode(full.Bytes);
            var cropped = new PixelBuffer(x2 - x1, y2 - y1);
            for (var y = y1; y < y2; y++)
            {
                Buffer.BlockCopy(decoded.Bgra, (y * decoded.Width + x1) * 4, cropped.Bgra, (y - y1) * cropped.Width * 4, cropped.Width * 4);
            }
            var enlarged = ImageChain.ResizeBilinear(cropped, cropped.Width * 2, cropped.Height * 2);
            var result = ImageChain.ProcessChain(enlarged, maxBytes: ImageChain.DefaultMaxInlineBytes);
            Current.Sent = null;/* the zoom is now the last image sent: the next full view goes out again */
            var regionOutput = Text($"Zoom of last full image [{x1},{y1},{x2},{y2}]. Action coordinates remain those of that full image.");
            regionOutput["content"]!.AsArray().Add((JsonNode?)new JsonObject { ["type"] = "image", ["mimeType"] = result.MimeType, ["data"] = Convert.ToBase64String(result.Bytes) });
            return regionOutput;
        }
        var show = Str(args, "show", "auto");
        if (show == "none")
            return Text("No screen view requested; previous references remain bound to their observed contents.");
        var image = show is "both" or "image" || args["region"] is not null;
        var previous = last.ToList();
        var before = lastScreen is null ? "" : Foreground(lastScreen);
        // A screen that never stands still (video, timer) gives no image that can be masked safely: its text is still
        // answered, and what the call did before (an app opened, a draft written) is not lost with the picture.
        var moving = false;
        NativeScreen View(bool pictured)
        {
            try
            {
                return Read(pictured && !moving);
            }
            catch (ScreenMovingException)
            {
                moving = true;
                return Read(ocr: false);
            }
        }
        // One read when the phone is open: the image comes with the tree; a lock lifted first needs the image read again.
        var screen = View(image);
        var lifted = false;
        if (Locked(screen))
        {
            screen = LiftTrustedLock(screen);
            lifted = !Locked(screen);
            if (image)
                screen = View(true);
        }
        ExtendAwake(screen);
        if (answer && Arrived(screen) is var stands && stands != screen)
            screen = image ? View(true) : stands;
        var elements = Elements(screen);
        // Between two windows (an app opening, the phone waking) Android gives none for a moment, and a page that slides in may
        // have its texts before their places.
        for (var empty = DateTime.UtcNow.AddMilliseconds(Tuning.SettleNoChangeMs); (NoWindow(screen) || !hidden && !Placed(screen)) && DateTime.UtcNow < empty;)
        {
            NativeSafety.StopGuard();
            Thread.Sleep(Tuning.SettlePollMs);
            screen = View(image);
            elements = Elements(screen);
        }
        // Right after the lock screen is lifted, the app below redraws: its tree comes back empty for a moment (Gmail on the
        // Fold, 2026-11-24: an empty list, no image, reported as done). Wait for it before answering.
        if (lifted && !Named(elements))
        {
            var redrawn = DateTime.UtcNow.AddSeconds(Tuning.UnlockRedrawSeconds);
            while (!Named(elements) && DateTime.UtcNow < redrawn)
            {
                Thread.Sleep(150);
                screen = View(image);
                elements = Elements(screen);
            }
        }
        if (show == "auto" && !Named(elements))
        {
            image = true;
            screen = View(true);
            elements = Elements(screen);
        }
        if (moving && show == "image")
            show = "both";
        var told = Str(args, "query").Length == 0 && show != "image" && (hidden || !Stateless) && elements.Count <= ListedElements;
        var assigned = new List<UiElement>();
        var used = new HashSet<string>();
        foreach (var element in elements)
        {
            // What stands at the same place under another text is another row, unless this answer shows it: a number the agent holds must not
            // change its meaning unseen.
            var candidates = previous.Where(p => (told || p.RawText == element.RawText && p.RawDescription == element.RawDescription) && p.ResourceId == element.ResourceId && p.ClassName == element.ClassName && p.PackageName == element.PackageName && p.Left == element.Left && p.Top == element.Top && !used.Contains(p.Id)).ToList();
            var id = candidates.Count == 1 ? candidates[0].Id : "e" + NextId();
            used.Add(id);
            assigned.Add(element with
            {
                Id = id
            });
        }
        elements = assigned;
        var fresh = DateTime.UtcNow;
        last = elements;
        lastScreen = screen;
        lastSeen = fresh;
        if (Current.Image is not null && (Current.ImageWidth != screen.Width || Current.ImageHeight != screen.Height))
            Current.CoordinatesValid = false;
        var repeated = ScreenParser.Repeated(elements);
        var asked = Str(args, "query");
        var filtered = asked is { Length: > 0 } q ? elements.Where(e => Plain(e.Text + " " + e.ContentDesc).Contains(Plain(q), StringComparison.OrdinalIgnoreCase)).ToList()
            // The frame of a window over the app is there for the finger, not for the list.
            : elements.Where(e => !repeated.Contains(e.Id) && (e.Window == 0 || e.Clickable || e.Scrollable || e.Editable || e.Text.Length > 0 || e.ContentDesc.Length > 0)).ToList();
        // Stateless clients share one session per AI app: another conversation may hold the last list or image, not this one.
        var alone = NativeSafety.Session.Value?.StartsWith("stateless-", StringComparison.Ordinal) != true;
        LoadIcons(elements);
        // A list too long gives no place to what has none on the screen: a web app kept its former page, 240 elements without a size,
        // and the page in front was cut off (shop of the MobileWorld bench, 01/01/2027).
        var listed = filtered.Count <= ListedElements ? filtered : filtered.Where(e => e.Right > e.Left && e.Bottom > e.Top).Take(ListedElements).ToList();
        string Listed() => ScreenParser.FormatCompactTree(listed, imageScale, Current.ScaleY, Icon) + (filtered.Count > listed.Count ? $"{filtered.Count - listed.Count} more elements not listed: narrow with query\n" : "");
        var tree = Listed();
        // Changes are worth less than the list when there is nothing to compare with or most of it is new.
        if (show == "changes" && previous.Count > 0 && before == Foreground(screen))
        {
            var differences = new List<string>();
            // Labels their button said, never listed: new to the reader once it no longer says them.
            var heldBefore = ScreenParser.Repeated(previous);
            foreach (var element in filtered)
            {
                var old = previous.FirstOrDefault(e => e.Id == element.Id);
                if (old is null || heldBefore.Contains(old.Id))
                    differences.Add("+ " + ScreenParser.FormatCompactTree([element], imageScale, Current.ScaleY, Icon).TrimEnd());
                else if (Changed(old, element))
                    differences.Add("~ " + ScreenParser.FormatCompactTree([element], imageScale, Current.ScaleY, Icon).TrimEnd());
            }

            foreach (var old in previous.Where(p => !heldBefore.Contains(p.Id) && elements.All(e => e.Id != p.Id)))
            {
                differences.Add("- [" + old.Id[1..] + "] removed");
            }

            var kept = filtered.Count(e => !heldBefore.Contains(e.Id) && previous.FirstOrDefault(p => p.Id == e.Id) is { } old && !Changed(old, e));
            if (differences.Count * 10 <= Math.Max(filtered.Count, previous.Count) * 6)
                tree = (differences.Count > 0 ? string.Join('\n', differences) : "No visible element changed") + $"\n{kept} unchanged";
        }
        string Told(string list)
        {
            if (show == "image" || asked.Length > 0)
                return show == "image" ? "" : list;
            var whole = Listed();
            var held = answer && alone && Current.Listed == whole && whole.Length > ShortList && list == whole;
            // Changes leave out small moves: after them, only a list already held is still known.
            Current.Listed = list == whole || Current.Listed == whole ? whole : null;
            return held ? "List unchanged since the last one sent, [N] included (not sent again; look gives it)\n" : list;
        }
        var hints = LookHints(screen, elements);
        // Nothing of the app itself in the tree: its image cannot be masked, the list goes alone.
        var blind = elements.All(e => e.Window > 0) && !Bool(args, "confirm");
        var output = Text($"{Foreground(screen)} · {screen.Width}×{screen.Height}" + (hidden ? HiddenNoteFor(elements) : Locked(screen) ? " · locked" : "") + hints + "\n" + Unreadable(screen) + "\n" + (image && screen.Image is not null && !blind ? "" : Told(tree)), codes: false);
        if (NativeSafety.InjectionNote(string.Join('\n', filtered.Select(e => e.Text + "\n" + e.ContentDesc))) is { } aimed)
            output["content"]!.AsArray().Add((JsonNode?)new JsonObject { ["type"] = "text", ["text"] = aimed });
        if (moving)
            output["content"]!.AsArray().Add((JsonNode?)new JsonObject { ["type"] = "text", ["text"] = "Image not returned: the screen kept changing while it was captured (video, timer), so what must be masked could be misplaced. The list above is current." });
        if (elements.Count == 0 && screen.Image is null)
            output["content"]!.AsArray().Add((JsonNode?)new JsonObject { ["type"] = "text", ["text"] = "Nothing readable: the UI tree is empty and the phone returned no image (an app still drawing, or the screen just waking). Look again." });
        if (image && screen.Image is not null)
        {
            if (blind)
            {
                output["content"]!.AsArray().Add((JsonNode?)new JsonObject { ["type"] = "text", ["text"] = "Image not sent: UI tree unavailable, code masking cannot be guaranteed. confirm=true only if the user accepts this exact unmasked image." });
                return output;
            }
            var blackouts = elements.Where(Sensitive).Select(e => (e.Left, e.Top, e.Right, e.Bottom)).ToList();
            var seen = new List<string>();
            try
            {
                var (lines, boxes) = DrawnSecrets(screen.Image, elements);
                seen.AddRange(lines.Select(l => $"{NativeSafety.MaskCodes(NativeSafety.Mask(l.Text), false)}|{l.Left},{l.Top},{l.Right},{l.Bottom}"));
                blackouts.AddRange(boxes);
            }
            catch (Exception e) when (e is IOException or System.Runtime.InteropServices.COMException) { output["content"]!.AsArray().Add((JsonNode?)new JsonObject { ["type"] = "text", ["text"] = "Windows OCR unavailable; codes drawn outside the UI tree may remain visible: " + NativeSafety.Mask(e.Message) }); }
            var marks = Str(args, "marks", "auto");
            var badges = show == "both" && marks != "none" ? elements.Where(e => marks == "all" || (e.Clickable && string.IsNullOrWhiteSpace(e.Text))).Select(e => (int.Parse(e.Id[1..], CultureInfo.InvariantCulture), e.CenterX, e.CenterY)).ToList() : null;
            var result = ImageChain.ProcessEncodedImage(screen.Image, maxBytes: Tuning.LookImageMaxBytes, preferredLosslessFormat: Tuning.LookLosslessFormat, blackouts: blackouts, badges: badges);
            if (ImageChain.Black(screen.Image))
                output["content"]!.AsArray().Add((JsonNode?)new JsonObject { ["type"] = "text", ["text"] = BlackImage });
            // Same session, same marks, same geometry and same full screen content (system bar included, text read by OCR
            // included), and the same colour print: the image the agent already holds is not sent again.
            var key = string.IsNullOrEmpty(screen.Error) && elements.Count > 0 ? string.Join('#', ContentPrint(elements, seen, Foreground(screen)), screen.Width, screen.Height, result.Width, result.Height, string.Join(',', badges?.Select(b => b.Item1) ?? [])) : null;
            var unchanged = key is not null && alone && Current.Image is not null && Current.Sent is { } sent && sent.Key == key && ImageChain.SameThumbnail(sent.Thumbnail, result.Thumbnail);
            if (!unchanged)
            {
                Current.Image = result;
                Current.Sent = key is not null && result.Thumbnail is not null ? (key, result.Thumbnail) : null;
                imageScale = (double)result.Width / screen.Width;
                Current.ScaleY = (double)result.Height / screen.Height;
            }
            Current.ImageWidth = screen.Width;
            Current.ImageHeight = screen.Height;
            Current.CoordinatesValid = true;
            var header = $"{Foreground(screen)} · {screen.Width}×{screen.Height}" + (hidden ? HiddenNoteFor(elements) : Locked(screen) ? " · locked" : "") + hints + (unchanged ? " · image unchanged since the last one sent (not sent again)" : "");
            output["content"]![0]!["text"] = NativeSafety.Mask(header + "\n" + Unreadable(screen) + "\n" + Told(Listed()), codes: false);
            if (!unchanged)
                output["content"]!.AsArray().Add((JsonNode?)new JsonObject { ["type"] = "image", ["mimeType"] = result.MimeType, ["data"] = Convert.ToBase64String(result.Bytes) });
        }
        return output;
    }
    private const string BlackImage = "The image is black: the app forbids captures (FLAG_SECURE), or shows nothing. The [N] elements stay readable.";
    // The names of the icons of each app, as its fonts give them; empty while they are not read or when it has none.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (Dictionary<int, string> Names, DateTime Until)> icons = [];
    // An id already says what the button is ("navigation.header.back").
    private static string IconsOf(UiElement e) => e.ResourceId.Length > 0 || HasName(e.Text + " " + e.ContentDesc) || e.Editable || e.IsOcr ? "" : e.Text + e.ContentDesc;
    /// <summary>What the icons of an element without a name nor an id are called, "" when one of them is not known.</summary>
    private string Icon(UiElement e)
    {
        var drawn = IconsOf(e).EnumerateRunes().Where(r => AppIcons.IsPrivate(r.Value)).Select(r => r.Value).Distinct().ToList();
        return drawn.Count is 0 or > 4 || !icons.TryGetValue(stateDevice + "\0" + e.PackageName, out var known) || !drawn.All(known.Names.ContainsKey) ? "" : string.Join(", ", drawn.Select(r => known.Names[r]));
    }
    private string IconNote(UiElement? target) => target is not null && Icon(target) is { Length: > 0 } name ? $"; its icon, by its name in the app's fonts: {name}" : "";
    /// <summary>Reads the names of the icons of the app in front, the first time it draws a button with one: once per version of the
    /// app, then from the PC. Beside the look, which waits for them a moment at most: later ones name the icons of the next list. A
    /// read that fails or takes too long leaves the list, the answer and the link with the phone as they are.</summary>
    private void LoadIcons(List<UiElement> elements)
    {
        var package = elements.Where(e => e.Window == 0 && IconsOf(e).EnumerateRunes().Any(r => AppIcons.IsPrivate(r.Value))).Select(e => e.PackageName).FirstOrDefault("");
        var key = stateDevice + "\0" + package;
        if (!Regex.IsMatch(package, @"\A[\w.]+\z") || AndroidPolicy.IsProtectedPackage(package) || icons.TryGetValue(key, out var known) && known.Until > DateTime.UtcNow)
            return;
        icons[key] = ([], DateTime.UtcNow.AddMinutes(10));
        var phone = adb.SelectedSerial;
        Task.Run(() =>
        {
            // The call that started this read may end before it, and a slow font says nothing of the link: it stays open.
            NativeSafety.Cancellation.Value = default;
            AdbClient.KeepLink.Value = true;
            try
            {
                icons[key] = (ReadIcons(package, phone), DateTime.UtcNow.AddMinutes(10));
            }
            catch (Exception e) when (NativeSafety.Recoverable(e))
            {
                icons[key] = ([], DateTime.UtcNow.AddHours(1));
                NativeJournal.Engine("icon names not read (list without them)", e);
            }
        }).Wait(Tuning.IconsWaitMs);
    }
    private Dictionary<int, string> ReadIcons(string package, string? phone)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // What is left for the next command. Given up when late (a font left out could hide that a name is not the only one),
        // or when another phone was selected meanwhile.
        int Left()
        {
            NativeSafety.StopGuard();
            var left = Tuning.IconsMs - (int)clock.ElapsedMilliseconds;
            return left <= 0 ? throw new TimeoutException("the fonts of the app take too long to read")
                : adb.SelectedSerial != phone ? throw new IOException("another phone was selected") : left;
        }
        // The path of an app changes with each of its versions.
        var apk = adb.Shell("pm path " + NativeSafety.Quote(package), Left()).Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("package:", StringComparison.Ordinal) && l.EndsWith("/base.apk", StringComparison.Ordinal))?[8..] ?? "";
        if (!Regex.IsMatch(apk, @"\A/[\w./~=+-]+\z"))
            return [];
        var root = Path.Join(stateRoot, "icons");
        var saved = Path.Join(root, $"{package}-{Hash("icons-3|" + apk)[..12]}.txt");
        if (File.Exists(saved))
            try
            {
                return File.ReadLines(saved).Select(l => l.Split(' ', 2)).Where(p => p.Length == 2).ToDictionary(p => int.Parse(p[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture), p => p[1]);
            }
            catch (Exception e) when (e is FormatException or OverflowException or ArgumentException) { NativeJournal.Engine("damaged file of icon names, read again from the app", e); }
        var fonts = AppIcons.Listed(adb.Shell("unzip -l " + NativeSafety.Quote(apk), Left()));
        var size = fonts.Sum(f => (long)f.Size);
        if (size > AppIcons.MaxBytes)
            return [];
        // All in one command (0.2 s for the 36 fonts of Mattermost on the emulator, 2 s one by one): they come one after the
        // other in the order of the archive, which is the order of the list.
        var data = fonts.Count == 0 ? [] : adb.ExecOut($"unzip -p '{apk}' " + string.Join(' ', fonts.Select(f => $"'{f.Path}'")), Left());
        if (data.Length != size)
            throw new InvalidDataException("the fonts of the app did not come whole");
        var (read, at) = (new List<Dictionary<int, string>>(), 0);
        foreach (var font in fonts)
        {
            read.Add(AppIcons.Names(data[at..(at + font.Size)]));
            at += font.Size;
        }
        var names = AppIcons.Merge(read);
        Left();
        Directory.CreateDirectory(root);
        // Its own name: another server of this PC may read the same app at the same moment.
        var written = $"{saved}.{Environment.ProcessId}.new";
        File.WriteAllLines(written, names.OrderBy(p => p.Key).Select(p => p.Key.ToString("X", CultureInfo.InvariantCulture) + " " + p.Value));
        File.Move(written, saved, overwrite: true);
        Tools.DeleteUnused(root, package + "-????????????.txt", keep: saved);
        return names;
    }
    private const int ListedElements = 300;
    // A list this short costs no more than saying that it did not change.
    private const int ShortList = 200;
    /// <summary>A kept element worth telling again: text, state or a position beyond 10 px.</summary>
    private static bool Changed(UiElement old, UiElement now) =>
        old.RawText != now.RawText || old.RawDescription != now.RawDescription || old.State != now.State || old.Checked != now.Checked || old.Selected != now.Selected || old.Enabled != now.Enabled
        || Math.Abs(old.CenterX - now.CenterX) > 10 || Math.Abs(old.CenterY - now.CenterY) > 10;
    /// <summary>Short notes for the AI after the screen header: a dialog window in front (what lies behind it is not in the
    /// tree and cannot be reached), and the app's own AppFunctions, a structured path that needs no screen.</summary>
    private string LookHints(NativeScreen screen, List<UiElement> elements)
    {
        var notes = "";
        if (elements.Any(e => !e.IsOcr) && Keyboard(screen) is null && DialogInFront(screen))
            notes += " · dialog in front: what lies behind is not reachable (back closes it)";
        var routines = Routines(Foreground(screen));
        if (routines.Count > 0)
            notes += " · routines: " + string.Join(", ", routines);
        var count = AppFunctionCount(Foreground(screen));
        if (count > 0)
            notes += $" · {count} app functions: functions(app=\"{Foreground(screen)}\") works without the screen";
        return notes;
    }
    /// <summary>A full-screen app has a root view the size of the screen; a dialog window's root is the dialog. Judged on
    /// the root itself: the element list leaves it out when it says nothing, and a page of small controls then passed for
    /// a dialog. A root against the top edge, or as wide as the screen down to its bottom, is a page or one half of a
    /// split screen.</summary>
    private static bool DialogInFront(NativeScreen screen)
    {
        var package = Foreground(screen);
        foreach (Match node in Regex.Matches(screen.Xml, @"<node\b[^>]*>"))
        {
            if (Regex.Match(node.Value, @"\bpackage=[""']([^""']*)[""']").Groups[1].Value != package)
                continue;
            var (left, top, right, bottom) = ScreenParser.ParseBounds(Regex.Match(node.Value, @"\bbounds=[""']([^""']*)[""']").Groups[1].Value);
            if (right <= left || bottom <= top)
                continue;
            return top > 0 && !(left <= 0 && right >= screen.Width && bottom >= screen.Height) && (long)(right - left) * (bottom - top) < (long)screen.Width * screen.Height * 6 / 10;
        }
        return false;
    }
    private (string Serial, Dictionary<string, int> Counts, DateTime Until) functionApps = ("", [], DateTime.MinValue);
    /// <summary>Enabled AppFunctions per package, read once every 10 minutes (one shell), never failing a look.</summary>
    private int AppFunctionCount(string package)
    {
        if (package.Length == 0 || AndroidPolicy.IsProtectedPackage(package))
            return 0;
        var serial = adb.SelectedSerial ?? "";
        if (functionApps.Serial != serial || functionApps.Until < DateTime.UtcNow)
        {
            var counts = new Dictionary<string, int>();
            try
            {
                // App functions came with Android 16: an older phone has no such service to ask.
                if (AndroidSdk() is not (> 0 and < AppFunctionsSdk) && JsonNode.Parse(Shell("cmd", "app_function", "list-app-functions")) is JsonObject raw)
                {
                    foreach (var pair in raw.Where(p => p.Value is JsonArray))
                    {
                        var enabled = pair.Value!.AsArray().OfType<JsonObject>().SelectMany(e => e.Where(p => p.Key.StartsWith("AppFunctionStaticMetadata", StringComparison.Ordinal)).Select(p => p.Value).OfType<JsonObject>()).Count(item => !(item["enabledByDefault"] is JsonArray v && v.Count > 0 && string.Equals(v[0]?.ToString(), "false", StringComparison.OrdinalIgnoreCase)));
                        if (enabled > 0)
                            counts[pair.Key] = enabled;
                    }
                }
            }
            catch (Exception e) when (e is IOException or System.Text.Json.JsonException or InvalidOperationException or TimeoutException) { NativeJournal.Engine("app functions not listed (no hint)", e); /* no hint rather than a failed look */ }
            functionApps = (serial, counts, DateTime.UtcNow.AddMinutes(10));
        }
        return functionApps.Counts.GetValueOrDefault(package);
    }

    /// <summary>Full print of a screen for "image unchanged": every element, system bar included (a tile or a notification
    /// that changes state), exact bounds and states, masked text only, plus the text read on the image by OCR.</summary>
    internal static string ContentPrint(IEnumerable<UiElement> elements, IEnumerable<string> seen, string package)
    {
        var rows = elements
            .Select(e => $"{e.PackageName}|{e.ClassName}|{e.Text}|{e.ContentDesc}|{e.ResourceId}"
                + $"|{e.Left},{e.Top},{e.Right},{e.Bottom}"
                + $"|{e.Checked},{e.Selected},{e.Focused},{e.Enabled},{e.ShowingHint}|{e.State}|{e.IsOcr}")
            .Order(StringComparer.Ordinal);
        return Hash(string.Join('\n', new[] { package }.Concat(rows).Concat(seen.Order(StringComparer.Ordinal))));
    }
    private static bool IsPoint(JsonNode? target) => target is not null && Regex.IsMatch(target.ToString(), @"^\s*@?\s*-?\d+(?:\.\d+)?\s*,\s*-?\d+(?:\.\d+)?\s*$");
    /// <summary>Several elements that say the same words along one branch of the tree are one thing on screen (a button and
    /// the label inside it): the innermost one that can be pressed. Null when they are really different.</summary>
    private static UiElement? OneBranch(List<UiElement> matches, string gesture)
    {
        var branch = matches.OrderBy(e => e.ZPath.Length).ToList();
        if (branch.Any(e => e.IsOcr || e.ZPath.Length == 0))
            return null;
        for (var i = 1; i < branch.Count; i++)
            if (!branch[i].ZPath.StartsWith(branch[i - 1].ZPath + "/", StringComparison.Ordinal))
                return null;
        return (gesture is "type" or "clear" ? branch.LastOrDefault(e => e.Editable) : null) ?? branch.LastOrDefault(e => e.Clickable && e.Enabled) ?? branch[^1];
    }
    /// <summary>Elements alike in everything, at the same place, are one thing for the finger (a toolbar's "More options" under
    /// the same button of the bar drawn over it), and so is a button drawn twice: the one in front. Null when they differ or stand apart.</summary>
    private static UiElement? OnePlace(List<UiElement> matches)
    {
        static object Look(UiElement e) => (e.ResourceId, e.ClassName, e.PackageName, e.RawText, e.RawDescription, e.State, (e.Left, e.Top, e.Right, e.Bottom), (e.Clickable, e.Enabled, e.Checked, e.Selected, e.Editable));
        var front = matches.MaxBy(e => e.ZPath, StringComparer.Ordinal)!;
        return matches.All(e => !e.IsOcr && e.Web < 0 && Look(e).Equals(Look(matches[0]))) || matches.All(e => ReferenceEquals(e, front) || Twin(front, e)) ? front : null;
    }
    /// <summary>The element a [N] named, on a page that only slid: same id, kind, words and state, the only one like it on
    /// both screens, and nothing that sends or pays. Null: it is no longer the same.</summary>
    private UiElement? Slid(UiElement element, List<UiElement> fresh)
    {
        var label = element.RawText + " " + element.RawDescription;
        if (label.Trim().Length == 0 || element.IsOcr || element.Scrollable || element.IsPassword || NativeSafety.Risky(label) || NativeSafety.ContextRisk(label, string.Join('\n', fresh.Select(e => e.RawText))))
            return null;
        bool Alike(UiElement e) => e.ResourceId == element.ResourceId && e.ClassName == element.ClassName && e.PackageName == element.PackageName && e.RawText == element.RawText && e.RawDescription == element.RawDescription && e.Enabled == element.Enabled && e.Checked == element.Checked && e.Selected == element.Selected && e.State == element.State;
        var now = fresh.Where(Alike).ToList();
        if (now.Count != 1 || last.Count(Alike) != 1)
            return null;
        // The only "Delete" on screen may be the next row's, once its own row has scrolled away: the page is known to have
        // slid only when at least two other things on it, each the only one of its kind, moved by the same distance.
        var (dx, dy) = (now[0].Left - element.Left, now[0].Top - element.Top);
        static string Mark(UiElement e) => $"{e.ResourceId}|{e.ClassName}|{e.PackageName}|{e.RawText}|{e.RawDescription}";
        static Dictionary<string, UiElement> Marks(IEnumerable<UiElement> list) => list.Where(e => !e.IsOcr && (e.RawText + e.RawDescription).Trim().Length > 0).GroupBy(Mark).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First());
        var before = Marks(last.Where(e => Mark(e) != Mark(element)));
        var together = Marks(fresh).Count(p => before.TryGetValue(p.Key, out var old) && p.Value.Left - old.Left == dx && p.Value.Top - old.Top == dy);
        if (together < 2)
            return null;
        NativeJournal.Engine("[N] target moved since look, followed");
        return now[0];
    }
    /// <summary>The field a [N] named, whose lower part the keyboard took (the body of a mail, under a subject just typed): same
    /// place in the tree, same corner, same words, the only one so, and now above the keyboard. An empty field there is also what
    /// another chat shows: the step just before must have typed in this page, still there with its text, and everything that
    /// stands above the field must be what the look or the steps since left.</summary>
    private UiElement? Resized(UiElement element, List<UiElement> fresh, NativeScreen? screen)
    {
        if (edited is not var (_, left) || screen is null || Keyboard(screen) is not { } keys || !element.Editable || element.IsOcr || element.Web >= 0 || element.ZPath.Length == 0)
            return null;
        static bool Same(UiElement a, UiElement b) => SameNode(a, b) && SamePlace(a, b) && a.RawText == b.RawText && a.RawDescription == b.RawDescription && a.ShowingHint == b.ShowingHint;
        List<UiElement> Above(IEnumerable<UiElement> page) => page.Where(e => e.Window == element.Window && !e.IsOcr && e.Bottom <= element.Top && (e.Editable || (e.RawText + e.RawDescription).Trim().Length > 0)).ToList();
        // A field may widen with the text typed in it: only its corner tells it from the look.
        var above = Above(fresh);
        if (!fresh.Any(e => Same(e, left)) || !above.All(e => last.Any(was => Same(e, was)) || written.Any(was => Same(e, was))) || !Above(last).All(was => above.Any(e => SameNode(e, was) && e.Left == was.Left && e.Top == was.Top)))
            return null;
        return fresh.Where(e => e.Editable && !e.IsOcr && SameNode(e, element) && e.Left == element.Left && e.Top == element.Top && e.Right == element.Right && e.Bottom < element.Bottom && e.Bottom <= keys.Top
            && e.RawText == element.RawText && e.RawDescription == element.RawDescription && e.ShowingHint == element.ShowingHint && e.IsPassword == element.IsPassword && e.Enabled == element.Enabled).ToList() is [var now] ? now : null;
    }
    // The field the step just before cleared or typed in, by the [N] of the look, as that step left it. Any other step in
    // between forgets it: an empty field at the same place is also what another chat, or a list that shifted, shows.
    private (string Id, UiElement Left)? edited;
    // The fields that the steps in a row up to that one typed in, as each left them.
    private readonly List<UiElement> written = [];
    private static bool SameNode(UiElement a, UiElement b) => a.ResourceId == b.ResourceId && a.ClassName == b.ClassName && a.PackageName == b.PackageName && a.ZPath == b.ZPath;
    private static bool SamePlace(UiElement a, UiElement b) => a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;
    /// <summary>The field a [N] named, whose text the step just before changed: it must hold what that step left, where
    /// it left it or still with the focus. Any other text is a change the look did not show.</summary>
    private UiElement? Edited(UiElement element, List<UiElement> fresh) =>
        edited is var (id, left) && id == element.Id && fresh.Where(e => e.Editable && SameNode(e, left) && e.RawText == left.RawText && (SamePlace(e, left) || HasFocus(e))).ToList() is [var now] ? now : null;
    /// <param name="named">The field as it stood when the step aimed at it.</param>
    /// <param name="left">The same field after the step, read back.</param>
    private void NoteEdited(JsonNode? target, UiElement? named, UiElement? left)
    {
        var before = edited;
        edited = null;
        if (named is null || left is null)
            return;
        var id = target is not null && Regex.Match(target.ToString(), @"^\[(\d+)\]$") is { Success: true } number ? "e" + number.Groups[1].Value
            : last.Where(e => SameNode(e, named) && SamePlace(e, named) && e.RawText == named.RawText).ToList() is [var seen] ? seen.Id
            : before is var (seenId, was) && SameNode(was, named) && SamePlace(was, named) && was.RawText == named.RawText ? seenId : null;
        if (id is not null)
            edited = (id, left);
        written.Add(left);
    }
    /// <summary>"send" names "com.example.app:id/send" too.</summary>
    private static bool SameId(string id, string asked) => id == asked || asked.Length > 0 && !asked.Contains('/') && id.EndsWith(":id/" + asked, StringComparison.Ordinal);
    private (int X, int Y, UiElement? Element) Resolve(JsonNode? target, List<UiElement> fresh, string gesture = "tap", bool end = false, NativeScreen? screen = null)
    {
        if (target is null)
            throw new ArgumentException("Missing target: use [N], visible text, id:resource-id or x,y");
        var text = target.ToString();
        UiElement? element = null;
        // "[N]" only: a bare number is visible text (the 5 key of a dialer or a calculator), as the tool says.
        if (Regex.IsMatch(text, @"^\[\d+\]$"))
        {
            if (DateTime.UtcNow - lastSeen > TimeSpan.FromSeconds(60))
                throw new InvalidOperationException("Stale [N] reference: look again");
            element = last.SingleOrDefault(e => e.Id == "e" + text.Trim('[', ']')) ?? throw new ArgumentException("Unknown [N] reference");
            var matches = fresh.Where(e => e.ResourceId == element.ResourceId && e.RawText == element.RawText && e.ClassName == element.ClassName && e.PackageName == element.PackageName && e.Left == element.Left && e.Top == element.Top && e.Right == element.Right && e.Bottom == element.Bottom && e.ZPath == element.ZPath).ToList();
            element = (matches.Count == 1 ? matches[0] : Edited(element, fresh) ?? Resized(element, fresh, screen) ?? Slid(element, fresh)) ?? throw new InvalidOperationException("Target changed since look: nothing sent; look again");
        }
        else if (Regex.Match(text, @"^\s*@?\s*(-?\d+(?:\.\d+)?)\s*,\s*(-?\d+(?:\.\d+)?)\s*$") is { Success: true } point)
        {
            if (!Current.CoordinatesValid)
                throw new InvalidOperationException("Screen dimensions changed since the image: request a fresh full image before coordinate input");
            var x = (int)(double.Parse(point.Groups[1].Value, CultureInfo.InvariantCulture) / imageScale);
            var y = (int)(double.Parse(point.Groups[2].Value, CultureInfo.InvariantCulture) / Current.ScaleY);
            if (lastScreen is null || x < 0 || y < 0 || x >= lastScreen.Width || y >= lastScreen.Height)
                throw new ArgumentException("Coordinates outside the last observed image");
            var at = AtPoint(fresh, x, y);
            // A finger that only moves over a disabled element does not press it.
            if (at is { Enabled: false } && gesture is not ("scroll" or "swipe" or "zoom") && !(gesture == "drag" && end))
                throw new InvalidOperationException("Target disabled");
            // On a page read on the image, a button is wider than its words: a press beside them is judged on them.
            if (at is { IsOcr: false } && (long)(at.Right - at.Left) * (at.Bottom - at.Top) * 5 >= (long)lastScreen.Width * lastScreen.Height)
                at = fresh.Where(e => e.IsOcr && e.Window == at.Window && x >= e.Left - 160 && x < e.Right + 160 && y >= e.Top - 70 && y < e.Bottom + 70).MinBy(e => Math.Abs((e.Top + e.Bottom) / 2 - y) * 4 + Math.Max(0, Math.Max(e.Left - x, x - e.Right))) ?? at;
            return (x, y, at);
        }
        else
        {
            var normalized = NativeSafety.Comparable(text);
            // Only symbols ("×"): nothing is left to compare, so the very text is looked for.
            bool Says(string shown) => normalized.Length > 0 ? NativeSafety.Comparable(shown) == normalized : shown.Trim() == text.Trim();
            if (text.Trim().Length == 0)
                throw new ArgumentException("Empty target: use [N], visible text, id:resource-id or x,y");
            var matches = fresh.Where(e => text.StartsWith("id:", StringComparison.Ordinal) ? SameId(e.ResourceId, text[3..]) : text.StartsWith("desc:", StringComparison.Ordinal) ? Plain(e.ContentDesc) == Plain(text[5..]) || Plain(e.RawDescription) == Plain(text[5..]) : Says(e.Text) || Says(e.ContentDesc)).ToList();
            if (matches.Count == 0)
                throw new ArgumentException("Target not found" + (normalized.Length > 0 ? "" : ": no element shows exactly this symbol; use [N] or x,y"));
            // The app in front first: a notification that says the same word is not what was named.
            if (matches.Any(e => e.Other.Length == 0))
                matches.RemoveAll(e => e.Other.Length > 0);
            element = (matches.Count == 1 ? matches[0] : OneBranch(matches, gesture) ?? OnePlace(matches)) ?? throw new ArgumentException("Ambiguous target: use id:resource-id or [N]. " + matches.Count + " match: " + string.Join("; ", matches.Take(5).Select(e => $"{e.ClassName.Split('.').Last()} @{(int)Math.Round(e.CenterX * imageScale)},{(int)Math.Round(e.CenterY * Current.ScaleY)}" + (e.ResourceId.Length > 0 ? " #" + e.ResourceId : ""))));
        }
        return Front(element, fresh);
    }
    /// <summary>What stands in front, in a few words: its class, and its text or its id.</summary>
    private static string Cover(UiElement e)
    {
        var words = (e.RawText.Length > 0 ? e.Text : e.ContentDesc).Trim();
        return (e.Other.Length > 0 ? e.Other + ": " : "") + e.ClassName.Split('.').Last() + (words.Length > 0 ? " \"" + NativeSafety.Mask(words.Length > 40 ? words[..40] + "…" : words) + "\"" : e.ResourceId.Length > 0 ? " #" + e.ResourceId.Split('/').Last() : ", no name");
    }
    /// <summary>Where to press an element: its centre or, when something is drawn over it, the nearest point of it that
    /// nothing covers. Null when all of it is covered; "over" is then what stands in front of its centre.</summary>
    private static (int X, int Y)? ClearPoint(UiElement element, List<UiElement> fresh, out UiElement? over)
    {
        var near = fresh.Where(e => e.Left < element.Right && e.Right > element.Left && e.Top < element.Bottom && e.Bottom > element.Top).ToList();
        UiElement? Over(int x, int y)
        {
            var front = near.Where(e => e.IsAt(x, y) && !PartOf(e, element)).OrderByDescending(e => e.ZPath, StringComparer.Ordinal).FirstOrDefault();
            // Two elements of one web page: the page itself says which is in front, just before the press (OnPage).
            return front is not null && !(front.Web >= 0 && element.Web >= 0) && front.ZPath.Length > 0 && element.ZPath.Length > 0 && !front.ZPath.StartsWith(element.ZPath, StringComparison.Ordinal) && !element.ZPath.StartsWith(front.ZPath, StringComparison.Ordinal) ? front : null;
        }
        over = Over(element.CenterX, element.CenterY);
        if (over is null)
            return (element.CenterX, element.CenterY);
        const int Parts = 8;
        var (width, height) = (element.Right - element.Left, element.Bottom - element.Top);
        foreach (var (x, y) in Enumerable.Range(1, Parts - 1).SelectMany(i => Enumerable.Range(1, Parts - 1).Select(j => (X: element.Left + width * i / Parts, Y: element.Top + height * j / Parts)))
            .OrderBy(p => Math.Pow(p.X - element.CenterX, 2) + Math.Pow(p.Y - element.CenterY, 2)))
        {
            // Clear around the point too: a fingertip, not a hairline between two covers.
            if (new[] { (0, 0), (-ClearAround, 0), (ClearAround, 0), (0, -ClearAround), (0, ClearAround) }.All(d => Over(x + d.Item1, y + d.Item2) is null))
                return (x, y);
        }
        return null;
    }
    private const int ClearAround = 8;
    /// <summary>A second layer of the button itself, not a cover (the "COPY" of Android's file picker, whose layer widens where
    /// it can be pressed): its id says so, it fills the frame it shares with the button alone, and it says nothing else than
    /// the button. Anything less stays a cover.</summary>
    private static bool PartOf(UiElement layer, UiElement button)
    {
        if (Twin(layer, button))
            return true;
        if (layer.Pair.Length == 0 || layer.Pair != button.Pair || ReferenceEquals(layer, button) || layer.IsOcr || layer.Web >= 0 || !button.Clickable || layer.Scrollable || layer.Editable || layer.Checkable || layer.LongClickable || layer.ShowingHint || layer.State.Length > 0
            || Parent(layer) != Parent(button) || layer.ResourceId.Split('/').Last() is not ("button_overlay" or "pick_button_overlay"))
            return false;
        var frame = ScreenParser.ParseBounds(layer.Pair);
        var (width, height) = (button.Right - button.Left, button.Bottom - button.Top);
        return (layer.Left, layer.Top, layer.Right, layer.Bottom) == frame && button.Left >= frame.Left && button.Top >= frame.Top && button.Right <= frame.Right && button.Bottom <= frame.Bottom
            && (frame.Bottom - frame.Top) * 2 <= height * 3 && frame.Right - frame.Left <= width * 4
            && new[] { layer.RawText.Trim(), layer.RawDescription.Trim() }.All(words => words.Length == 0 || words == button.RawText.Trim() || words == button.RawDescription.Trim());
        static string Parent(UiElement e) => e.ZPath[..Math.Max(0, e.ZPath.LastIndexOf('/'))];
    }
    /// <summary>The same button drawn twice, one over the other (the modes of Samsung's camera): side by side in one
    /// parent, in the very same frame, with the very same words.</summary>
    private static bool Twin(UiElement layer, UiElement button) =>
        !ReferenceEquals(layer, button) && layer.Clickable && layer.Enabled && button.Clickable && !button.Editable && !layer.IsOcr && layer.Web < 0 && !layer.Editable && !layer.Scrollable && !layer.Checkable && !layer.LongClickable && layer.State.Length == 0
        && (layer.Left, layer.Top, layer.Right, layer.Bottom) == (button.Left, button.Top, button.Right, button.Bottom) && layer.PackageName == button.PackageName && layer.Window == button.Window
        && layer.ZPath.LastIndexOf('/') is > 0 and var parent && button.ZPath.LastIndexOf('/') == parent && string.CompareOrdinal(layer.ZPath, 0, button.ZPath, 0, parent) == 0
        && (layer.RawText, layer.RawDescription) == (button.RawText, button.RawDescription) && HasName(layer.RawText + layer.RawDescription);
    /// <summary>The point to press on an element: enabled, on screen, and nothing of the tree drawn over it there.</summary>
    private static (int X, int Y, UiElement? Element) Front(UiElement element, List<UiElement> fresh)
    {
        if (!element.Enabled)
            throw new InvalidOperationException("Target disabled: nothing sent");
        if (element.Right <= element.Left || element.Bottom <= element.Top)
            throw new InvalidOperationException("Target outside visible screen: no input sent");
        if (ClearPoint(element, fresh, out var over) is not { } point)
            throw new InvalidOperationException($"Target is covered by another element ({Cover(over!)}): nothing clicked. Close it first (back or its own button; a notification goes by itself), or tap the point x,y to press what is on top");
        return (point.X, point.Y, element);
    }
    private static JsonObject TargetIdentity(UiElement e) => new()
    {
        ["resource_id"] = e.ResourceId,
        ["class"] = e.ClassName,
        ["package"] = e.PackageName,
        ["path"] = e.ZPath,
        ["bounds"] = new JsonArray(e.Left, e.Top, e.Right, e.Bottom),
        ["checked"] = e.Checked,
        ["selected"] = e.Selected,
        ["text"] = Sensitive(e) ? "[masked]#" + NativeSafety.Seal(e.RawText + "\0" + e.RawDescription) : e.Text,
        ["description"] = Sensitive(e) ? "[masked]" : e.ContentDesc,
    };
    /// <summary>What a finger there touches; the empty part of a scrolling container only when nothing stands under it.</summary>
    private static UiElement? AtPoint(List<UiElement> elements, int x, int y) => elements.Where(e => x >= e.Left && x < e.Right && y >= e.Top && y < e.Bottom).OrderBy(e => e.LetsThrough(x, y)).ThenByDescending(e => e.ZPath, StringComparer.Ordinal).ThenBy(e => (long)(e.Right - e.Left) * (e.Bottom - e.Top)).FirstOrDefault();
    private static UiElement? FollowTarget(UiElement before, List<UiElement> after)
    {
        var candidates = after.Where(e => e.ResourceId == before.ResourceId && e.PackageName == before.PackageName && e.ClassName == before.ClassName).ToList();
        var exact = candidates.Where(e => e.Left == before.Left && e.Top == before.Top && e.Right == before.Right && e.Bottom == before.Bottom && e.ZPath == before.ZPath).ToList();
        return exact.Count == 1 ? exact[0] : before.ResourceId.Length > 0 && candidates.Count == 1 ? candidates[0] : null;
    }
    /// <summary>FollowTarget for a field being typed in: without an id of its own, it is still told by its place in the tree and its
    /// corner when it widens as it fills.</summary>
    private static UiElement? FollowField(UiElement before, List<UiElement> after) => FollowTarget(before, after)
        ?? (after.Where(e => e.Editable && HasFocus(e) && SameNode(e, before) && e.Left == before.Left && e.Top == before.Top).ToList() is [var now] ? now : null);
    /// <summary>The control a tap on this element really presses: its nearest clickable ancestor, when the element itself
    /// is only a label or a picture inside it. A list or a page-wide container is not a control.</summary>
    private static UiElement? PressedOwner(UiElement? target, List<UiElement> elements, NativeScreen screen)
    {
        if (target is null || target.Clickable || target.Editable || target.IsOcr || target.ZPath.Length == 0)
            return null;
        var owner = elements.Where(e => e.Clickable && e.ZPath.Length > 0 && target.ZPath.StartsWith(e.ZPath + "/", StringComparison.Ordinal)).MaxBy(e => e.ZPath.Length);
        return owner is null || !IsControl(owner, screen) ? null : owner;
    }
    private static long Area(UiElement e) => (long)(e.Right - e.Left) * (e.Bottom - e.Top);
    private static bool IsControl(UiElement e, NativeScreen screen) => !e.Scrollable && Area(e) < (long)screen.Width * screen.Height * 6 / 10;
    /// <summary>The control a tap on a picture without a name presses: the smallest one under its centre, since the picture may be
    /// drawn over the button (its sibling) as well as in it.</summary>
    private static UiElement? ButtonUnder(UiElement picture, List<UiElement> elements, NativeScreen screen) => picture.Editable || picture.IsOcr || !IsControl(picture, screen) || string.IsNullOrWhiteSpace(picture.RawText + picture.RawDescription) ? null :
        elements.Where(e => e.Clickable && !e.IsOcr && e.Window == picture.Window && IsControl(e, screen) && picture.CenterX >= e.Left && picture.CenterX < e.Right && picture.CenterY >= e.Top && picture.CenterY < e.Bottom)
            .OrderBy(Area).ThenByDescending(e => e.ZPath, StringComparer.Ordinal).FirstOrDefault() ?? PressedOwner(picture, elements, screen);
    /// <summary>Drawn inside a container: within its edges, or one of its own that goes a little past them (Compose draws the round button
    /// of an attachment smaller than the picture and the name it holds), its middle still inside and nothing to press by itself.</summary>
    private static bool Inside(UiElement e, UiElement box) => !ReferenceEquals(e, box) && !e.Editable && !e.IsOcr && e.Window == box.Window && e.PackageName == box.PackageName
        && (e.Left >= box.Left && e.Top >= box.Top && e.Right <= box.Right && e.Bottom <= box.Bottom
            // A name, not a count: "3" on the corner of a button does not say that it sends.
            || !e.Clickable && (e.RawText + e.RawDescription).Any(char.IsLetter) && e.ZPath.StartsWith(box.ZPath + "/", StringComparison.Ordinal) && e.CenterX >= box.Left && e.CenterX < box.Right && e.CenterY >= box.Top && e.CenterY < box.Bottom);
    /// <summary>The short words drawn inside a container that has none of its own.</summary>
    private static List<string> InnerLabels(UiElement box, List<UiElement> elements, int longest = 60) =>
        elements.Where(e => Inside(e, box)).SelectMany(e => new[] { e.RawText.Trim(), e.RawDescription.Trim(), (e.RawText + " " + e.RawDescription).Trim() }).Where(t => t.Length > 0 && t.Length <= longest).Distinct().ToList();
    /// <summary>Those that a press on this control really means: a button of its own inside it (close, reply, buy) is another
    /// control, its words included.</summary>
    private static List<string> OwnLabels(UiElement control, List<UiElement> elements, NativeScreen screen) =>
        InnerLabels(control, elements.Where(e => ReferenceEquals(PressedOwner(e, elements, screen), control)).ToList());
    // React Native joins the names of what a button holds: "<glyph>, <glyph>". Glyphs beyond U+FFFF are surrogates here.
    private static readonly Regex GlyphComma = new(@"(?<=[\p{Co}\p{Cs}\uFFFC])[\s,]+", RegexOptions.CultureInvariant);
    /// <summary>An invisible character, the place of an image or a glyph of an icon font names nothing; "×" does.</summary>
    private static bool HasName(string text) => GlyphComma.Replace(text, " ").EnumerateRunes().Any(r => !Rune.IsWhiteSpace(r) && r.Value != 0xFFFC && Rune.GetUnicodeCategory(r) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse));
    /// <summary>What the user reads before saying yes: the app, the gesture, the button, what is typed, who or what the
    /// screen is about. The token itself stays bound to the whole screen (see Guard).</summary>
    private static string AccordSummary(string pkg, string gesture, JsonObject step, UiElement? target, UiElement? destination, UiElement? owner, List<string> ownerWords, List<UiElement> elements)
    {
        static string Some(List<string> items, int shown) => string.Join(", ", items.Take(shown)) + (items.Count > shown ? $" and {items.Count - shown} more" : "");
        static string Name(UiElement? e) => e is null ? "" : HasName(e.Text) ? $"\"{e.Text}\"" : HasName(e.ContentDesc) ? $"\"{e.ContentDesc}\"" : e.ResourceId.Length > 0 ? "#" + e.ResourceId.Split('/').Last() : "unnamed " + e.ClassName.Split('.').Last();
        static string Cut(string text, int length) => text.Length > length ? text[..length] + $"… ({text.Length} characters in all)" : text;
        // A row without a name of its own: the words it holds.
        string Words(UiElement e) => HasName(e.Text + " " + e.ContentDesc) || e.Editable ? Name(e)
            : elements.Where(i => Inside(i, e))
                .SelectMany(i => new[] { i.Text.Trim(), i.ContentDesc.Trim() }).Where(HasName).Distinct().Select(t => "\"" + Cut(t, 80) + "\"").ToList() is { Count: > 0 } held
                ? $"{e.ClassName.Split('.').Last()} {Some(held, 4)}" : Name(e);
        var lines = new List<string> { $"{gesture}{(target is null ? "" : " on " + Words(target))}{(owner is null ? "" : " inside " + (ownerWords.Count > 0 ? "\"" + NativeSafety.Mask(string.Join("\", \"", ownerWords)) + "\"" : Name(owner)))}{(destination is null ? "" : " to " + Name(destination))} in {(target is { Other.Length: > 0 } ? target.Other + ", over " : "")}{pkg}" };
        if (IsPoint(step["target"]))
            lines.Add("at " + step["target"]);
        if (gesture == "type")
            lines.Add("text to type: \"" + Cut(Str(step, "text"), 1500) + "\"");
        // A reply typed in the notification shade belongs to the shade, not to the app behind it.
        var app = elements.Where(e => !e.IsOcr && e.PackageName == (target?.PackageName ?? pkg)).ToList();
        var fields = app.Where(e => e.Editable && !e.IsPassword && e.RawText.Length > 0).ToList();
        lines.AddRange(fields.Take(6).Select(e => $"field {(e.ResourceId.Length > 0 ? "#" + e.ResourceId.Split('/').Last() : e.ContentDesc)}: \"{Cut(e.Text, 1500)}\""));
        if (fields.Count > 6)
            lines.Add($"and {fields.Count - 6} more filled fields: look before approving");
        var amounts = app.SelectMany(e => new[] { e.Text, e.ContentDesc })
            // A short label is shown whole: "iPhone 15 899 €" says which part is the price.
            .SelectMany(t => NativeSafety.Amounts(t) is { Count: > 0 } found ? t.Length <= 60 ? [t.Trim()] : found : []).Distinct().ToList();
        if (amounts.Count > 0)
            lines.Add("amounts on screen: " + Some(amounts, 8));
        var heading = app.Where(e => !e.Editable && e.Text.Trim().Length <= 80 && HasName(e.Text) && !ReferenceEquals(e, target)).OrderBy(e => e.Top).ThenBy(e => e.Left).Take(4).Select(e => "\"" + e.Text.Trim() + "\"").ToList();
        lines.Add(heading.Count > 0 ? "top of the screen (recipient or page): " + string.Join(", ", heading) : "recipient or page: not readable, check on the phone");
        var addresses = Regex.Matches(string.Join('\n', app.Where(e => !e.Editable).Select(e => e.Text + "\n" + e.ContentDesc)), @"[\w.+-]+@[\w.-]+\.[a-zA-Z]{2,}|(?<![\w.,])\+?\d(?:[ .-]?\d){7,13}(?!\w)").Select(m => m.Value).Distinct().ToList();
        if (addresses.Count > 0)
            lines.Add("addresses and numbers shown: " + Some(addresses, 12));
        var attached = app.Where(e => Regex.IsMatch(e.RawDescription + " " + e.ResourceId, @"(?i)attach|pi[eè]ce jointe|joint")).Select(Name).Distinct().ToList();
        if (attached.Count > 0)
            lines.Add("attachments: " + Some(attached, 8));
        return string.Join("; ", lines);
    }
    // "sender", the name of who wrote, sends nothing.
    private static readonly Regex SendId = new(@"(?i)send(?!er(?:s|_|$|\W|(?-i:[A-Z])))", RegexOptions.CultureInvariant);
    private const string Calls = @"(?i)dialer|telecom|incallui";
    private const string Conversations = @"(?i)messag|messenger|chat|mail|sms|dialer|telecom|incallui|whatsapp|telegram|discord|instagram|twitter|facebook|slack|teams";
    // The apps for mail, messages, meetings and posts whose package says none of those words. Many of their screens send nothing:
    // a button without a name asks there only where a message can be written.
    private const string Writing = Conversations + @"|android\.gm(?:\.|$)|outlook|thunderbird|fsck\.k9|tutanota|readdle\.spark"
        + @"|mattermost|zulip|io\.element|vector\.app|tchap|conversations|threema|com\.wire$|challegram|viber|skype|naver\.line|kakao\.talk|tencent\.mm|mobileqq|zing\.zalo|groupme|textra"
        + @"|nextcloud\.talk|apps\.dynamite|apps\.tachyon|googlevoice|webex|videomeetings"
        + @"|mastodon|tusky|bluesky|linkedin|reddit|tumblr|pinterest|musically|\.ugc\.|vkontakte";
    // A call shown in a window over the app: its words, or a button that declines (see Declines).
    private static readonly Regex Calling = new(@"\b(?:is calling|calling you|(?:vous|t) appelle|incoming\b.{0,30}\bcall|appel\b.{0,30}\bentrant|(?:video|voice|audio|phone) call|appel (?:video|vocal|audio|telephonique)|started an?\b.{0,20}\bcall|(?:demarre|lance|commence) un\b.{0,20}\bappel|hang up|raccrocher)\b", RegexOptions.CultureInvariant);
    // Whole labels only: "Decline & answer" takes a call, "Reject all" is about cookies.
    private static readonly Regex Declines = new(@"^(?:(?:decline|reject|refuse|ignore|end)(?: the)? call|decline|reject|refuse|ignore|hang up|(?:refuser|rejeter|ignorer|terminer)(?: l)? appel|refuser|rejeter|ignorer|raccrocher)$", RegexOptions.CultureInvariant);
    private static bool Says(UiElement e, Regex words) => words.IsMatch(NativeSafety.Comparable(e.RawText)) || words.IsMatch(NativeSafety.Comparable(e.RawDescription));
    private string? Guard(NativeScreen screen, List<UiElement> elements, JsonObject step, UiElement? target, string gesture, bool authorize = true, UiElement? destination = null)
    {
        NativeSafety.StopGuard();
        if (Locked(screen) && gesture is not ("back" or "home" or "recent"))
            throw new InvalidOperationException(Covered(screen) ? CoveredReason + "; no input sent" : "Phone locked: no input sent. A required code is never entered by this tool.");
        var pkg = Foreground(screen);
        if (pkg.Length == 0)
            throw new InvalidOperationException("Foreground app unknown: no input sent");
        // The agreement is also bound to the app's page behind its own popup: who a message goes to may stand there.
        var page = target is { Window: > 0, Other.Length: 0 } ? elements.Where(e => e.Window == 0).ToList() : [];
        elements = JudgedOn(elements, target, destination);
        var bound = elements.Union(page).ToList();
        var host = target is { Window: > 0 } ? target.PackageName : pkg;
        var ownWindow = target is { Window: > 0 } || DialogInFront(screen);
        var label = (target?.RawText ?? "") + " " + (target?.RawDescription ?? "") + " " + (destination?.RawText ?? "") + " " + (destination?.RawDescription ?? "");
        // Each text is also judged alone: a whole-label pattern (^post$, ^answer$, ^dial$) must still match a button whose
        // text and description both say "Post", or the "Answer" end of a swipe whose other end carries text.
        var parts = new[] { target?.RawText, target?.RawDescription, destination?.RawText, destination?.RawDescription }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!).Distinct().ToList();
        bool Any(Func<string, bool> judge, string whole) => judge(whole) || parts.Any(judge);
        // "Accept" is an ordinary button, except on the screen of an incoming call: any wording there takes the call.
        var ringing = Regex.IsMatch(pkg + " " + target?.PackageName, Calls) || Regex.IsMatch(Regex.Match(screen.State, @"mCurrentFocus=[^\r\n]*").Value, @"(?i)voip|incoming|incall");
        bool Takes(string? text) => text is not null && (NativeSafety.Answers(text) || ringing && Regex.IsMatch(NativeSafety.Comparable(text), @"\b(?:accept|accepter|answer|repondre|repondez|decrocher|decrochez)\b"));
        // Controls a moving finger does operate: sliders, "swipe to pay", and the answer button of an incoming call.
        var slides = new[] { target, destination }.Any(e => e is not null && (Regex.IsMatch(e.ClassName + " " + e.ResourceId + " " + e.RawText + " " + e.RawDescription, @"(?i)slid(?:er|e\b|ing)|seekbar|glisse|swipe|balay|d[ée]croch")
            || Regex.IsMatch(NativeSafety.Comparable(e.RawText) + "|" + NativeSafety.Comparable(e.RawDescription), @"(?:^|\|)(?:answer|repondre|accept|accepter|accept call|accepter l appel)(?:\||$)")
            || Takes(e.RawText) || Takes(e.RawDescription)
            || Regex.IsMatch(e.PackageName, @"(?i)dialer|telecom|incallui") && Regex.IsMatch(pkg + e.ResourceId, @"(?i)incall|answer|telecom")));
        // A label inside a "Pay" card presses the card: judged on the card too. Its own words count in full; the words of
        // its other children only when they are a button and nothing else ("Payer 20 €"), and not in a list of messages,
        // where a row holds the last thing someone wrote.
        var owner = gesture is "tap" or "long_press" or "double_tap" ? PressedOwner(target, elements, screen) : null;
        List<string> ownerWords = [];
        if (owner is not null)
        {
            var words = new[] { owner.RawText, owner.RawDescription }.Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
            if (words.Count == 0)
            {
                var around = string.Join('\n', elements.Where(e => e.Window == owner.Window && e.PackageName == owner.PackageName).Select(e => e.RawText + "\n" + e.RawDescription));
                words = Regex.IsMatch(host, Conversations) && !Regex.IsMatch(host, Calls) ? [] : OwnLabels(owner, elements, screen).Where(t => NativeSafety.BareAction(t) || t.Split(' ').Length <= 5 && NativeSafety.ContextRisk(t, around)).ToList();
            }
            // Shown to the user as the screen list shows them, codes masked.
            ownerWords = elements.Where(e => ReferenceEquals(e, owner) || Inside(e, owner)).SelectMany(e => new[] { (Raw: e.RawText.Trim(), Shown: e.Text.Trim()), (Raw: e.RawDescription.Trim(), Shown: e.ContentDesc.Trim()) }).Where(t => t.Raw.Length > 0 && words.Any(w => w.Trim() == t.Raw)).Select(t => t.Shown).Distinct().ToList();
            parts = parts.Concat(words).Distinct().ToList();
        }
        // A picture without a name is judged as the button it is drawn on.
        var pressed = target is null or { Clickable: true } || HasName(target.RawText + " " + target.RawDescription) ? target : ButtonUnder(target, elements, screen) ?? target;
        List<string> Names(UiElement e) => HasName(e.RawText + " " + e.RawDescription) ? new[] { e.RawText, e.RawDescription }.Where(HasName).ToList() : InnerLabels(e, elements);
        var judgedPackages = new HashSet<string> { pkg, target?.PackageName ?? "", destination?.PackageName ?? "" };
        var context = string.Join('\n', elements.Where(e => judgedPackages.Contains(e.PackageName)).Select(e => e.RawText + "\n" + e.RawDescription));
        var safeKey = gesture is "back" or "home" or "recent";
        if (!LockKnown(screen) && !safeKey)
            throw new InvalidOperationException("Lock state unreadable; no input sent");
        // The phone's own keys press nothing of the screen: what has the focus, a contract that speaks of paying, says nothing of
        // them. A button called "Back" is a tap, judged below.
        if (safeKey)
        {
            // Without a whole policy no gesture leaves, these keys included: reading it throws.
            _ = SafetyPolicy.Current;
            return null;
        }
        var protectedApp = new[] { pkg, target?.PackageName, destination?.PackageName }.Any(AndroidPolicy.IsProtectedPackage);
        // A bank's page in a browser follows the rules of its app; the browser's own controls stay free, to leave it.
        var protectedPage = !protectedApp && (gesture is "enter" or "tab" or "left" or "right" or "up" or "down" or "escape" ? KeyOnProtectedPage(screen, elements)
            : target is null && destination is null ? OnProtectedSite(pkg, SiteScope)
            : new[] { target, destination }.Any(e => e is not null && OnProtectedPage(screen, e)));
        if (protectedApp || protectedPage)
        {
            var motive = protectedApp ? "protected_app" : "protected_site";
            // A page says less of what its button does than an app's screen: on these sites a bare "Valider" is one that pays.
            var irreversible = Any(NativeSafety.Risky, label) || NativeSafety.ContextRisk(label, context)
                || protectedPage && parts.Any(part => part.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length <= 4 && NativeSafety.ContextRisk(part, "paiement"));
            if (irreversible && (gesture != "scroll" || slides))
                throw new NativeSafety.GuardRefusal($"Irreversible, money and send gestures {(protectedApp ? "in protected apps" : "on a protected site (bank, payment, tax, identity)")} are refused", motive);
            if (gesture is not ("scroll" or "zoom") && protectedPage && target is { IsOcr: false } blank && (long)(blank.Right - blank.Left) * (blank.Bottom - blank.Top) * 5 >= (long)screen.Width * screen.Height)
                throw new NativeSafety.GuardRefusal("Nothing readable at this point of a protected site: not pressed", motive);
            if (gesture != "scroll" && new[] { pressed, destination }.Any(e => e is { Clickable: true, Editable: false } && !HasName(e.RawText + " " + e.RawDescription)))
                throw new NativeSafety.GuardRefusal($"Unnamed icon {(protectedApp ? "in a protected app" : "on a protected site")} is always refused; it may initiate payment or transfer", motive);
            if (gesture != "scroll" && !Bool(step, "confirm"))
                throw new InvalidOperationException((protectedApp ? "Protected app" : "Protected site") + ": reading and scrolling only without confirm=true");
        }
        // A frame of another site inside a page (payment, sign-in, advertisement) is closed to the page itself: what a press
        // does there cannot be judged.
        if (gesture is "tap" or "long_press" or "double_tap" && !Bool(step, "confirm") && pressed is { Web: >= 0, Clickable: true, Editable: false } && !HasName(label) && !Names(pressed).Any(HasName))
            throw new NativeSafety.GuardRefusal("Button without a name on a web page: it may send or pay. confirm=true only on the user's explicit order for this press", "unnamed_send") { AsksUser = true };
        if (gesture is not ("scroll" or "zoom") && !Bool(step, "confirm") && new[] { target, destination }.Any(e => e?.ClassName == OtherSiteFrame))
            throw new NativeSafety.GuardRefusal("Frame of another site inside the page, not readable: confirm=true only on the user's explicit order for this press", "protected_site") { AsksUser = true };
        if (target?.IsPassword == true && gesture is "type" or "clear")
            throw new NativeSafety.GuardRefusal("Password field: typing refused", "password_field");
        // Compose and RecyclerView rows put their words in child or overlapping views: an empty clickable container is
        // judged on the short labels drawn inside it (menu entry, button, row title), long snippets are content, not action.
        var writes = Regex.IsMatch(pkg, Writing) && bound.Any(ScreenParser.Composes);
        if (target is not null && !HasName(label))
        {
            var inner = Names(pressed!);
            label = string.Join(' ', inner);
            parts = parts.Concat(inner).Distinct().ToList();
        }
        // What a field holds is content, not the name of a button: a key, a tap or a swipe aimed at a text field is
        // judged on the gesture itself (Enter stays outward), never on the words typed in it.
        var content = gesture is "type" or "clear" || target is { Editable: true } && destination is null;
        var trigger = content ? "" : label;
        if (content)
            parts = [];
        var suggestedReply = target is { SuggestedReply: true } || target is { Window: > 0, Clickable: true, PackageName: "com.android.systemui", ClassName: "android.widget.Button", ResourceId: "" };
        // A glyph of an icon font tells Send from Back only to the eye: both ask, but only where a message can be written.
        // A long text names no button, but says the row is not a picture alone.
        var onlyGlyph = writes && pressed is { Clickable: true, Editable: false } && !HasName(label) && !InnerLabels(pressed, elements, int.MaxValue).Any(HasName);
        var unnamedSend = gesture is not ("scroll" or "zoom") && target is not null && !target.Editable && (suggestedReply || SendId.IsMatch(target.ResourceId + " " + owner?.ResourceId) || onlyGlyph || target.Clickable && label.Trim().Length == 0 && Regex.IsMatch(pkg, Conversations));
        var declines = parts.All(part => Declines.IsMatch(NativeSafety.Comparable(part)));
        // In a call shown over the app, any button but the one that declines may take it ("Video", "Join").
        var overCall = target is { Window: > 0, Editable: false } && gesture is not ("scroll" or "zoom") && (gesture is "tap" or "long_press" or "double_tap" || target.Clickable || slides)
            && !declines && elements.Any(e => e.Window == target.Window && (Says(e, Calling) || Says(e, Declines)));
        var answers = overCall || Any(Takes, trigger);
        var pattern = answers || !declines && Any(NativeSafety.Risky, trigger);
        var inContext = Any(part => NativeSafety.ContextRisk(part, context), trigger);
        var newline = gesture == "type" && Str(step, "text").Contains('\n') && !KeepsLines(screen, target, pkg);
        // A finger that scrolls presses nothing, whatever it passes over, unless it lands on a slider ("slide to pay").
        // "Yes" under "Send this message to everyone?" sends: a plain yes is judged on what it answers.
        var question = !pattern && !inContext && !unnamedSend && gesture is "tap" or "long_press" or "double_tap" ? DeletionDialog.AnswersOutward(elements, target, screen.Width, screen.Height, ownWindow) : "";
        var risky = (gesture != "scroll" || slides) && (pattern || inContext || unnamedSend || question.Length > 0 || gesture == "enter" && !OpensAddress(screen, elements, step, target, pkg) || newline);
        var motif = gesture == "enter" ? "enter" : newline ? "newline" : unnamedSend ? "unnamed_send" : pattern ? "pattern" : question.Length > 0 ? "question" : "context";
        if (risky && gesture == "double_tap")
            throw new InvalidOperationException("No double tap on an outward or irreversible trigger");
        if (risky && target?.IsOcr == true)
            throw new InvalidOperationException("Outward or irreversible action on a drawn surface cannot be bound to an exact readable agreement; no input sent");
        // Over the app, what has no name may only draw it; the words of a window say nothing of its bare frame.
        if (gesture is not ("scroll" or "zoom") && target is { Window: > 0, Editable: false } && !HasName(target.RawText + target.RawDescription) && !(target.Clickable && OwnLabels(target, elements, screen).Any(HasName)))
            throw new InvalidOperationException("No readable element under target: no blind input sent");
        if (target is null && !(elements.Count > 0 && gesture is "scroll" or "zoom") && gesture is not ("tab" or "left" or "right" or "up" or "down" or "escape"))
            throw new InvalidOperationException("No readable element under target: no blind input sent");
        if (risky && authorize)
        {
            var exact = new JsonObject { ["tool"] = "android", ["gesture"] = gesture, ["package"] = pkg, ["step"] = step.DeepClone(), ["target"] = target is null ? null : TargetIdentity(target), ["owner"] = owner is null ? null : TargetIdentity(owner), ["destination"] = destination is null ? null : TargetIdentity(destination), ["screen"] = new JsonArray(bound.Where(e => !e.IsOcr && (e.PackageName == target?.PackageName || e.PackageName == destination?.PackageName || e.PackageName != "com.android.systemui" && !Regex.IsMatch(e.PackageName, @"(?i)inputmethod|honeyboard|keyboard|swiftkey"))).Select(e => (JsonNode?)new JsonObject { ["package"] = e.PackageName, ["id"] = e.ResourceId, ["class"] = e.ClassName, ["text"] = Sensitive(e) ? "[masked]#" + NativeSafety.Seal(e.RawText + "\0" + e.RawDescription) : e.Text, ["description"] = Sensitive(e) ? "[masked]" : e.ContentDesc, ["checked"] = e.Checked, ["selected"] = e.Selected }).ToArray()) };
            exact["step"]!.AsObject().Remove("accord");
            exact["step"]!.AsObject().Remove("confirm");
            // However the target was named ("[12]", "Send", "id:send"), the element itself is sealed above; a point is
            // kept, since where a finger lands on a drawing or a slider changes what it does.
            foreach (var end in new[] { "target", "to" })
                if (!IsPoint(exact["step"]![end]))
                    exact["step"]!.AsObject().Remove(end);
            var sealedAction = exact.ToJsonString();
            NativeSafety.Require(step, sealedAction, answers || question.Length > 0 || Any(NativeSafety.Outward, trigger) || unnamedSend || gesture == "enter" || gesture == "type" || Any(part => NativeSafety.ContextOutward(part, context), trigger), AccordSummary(pkg, gesture, step, target, destination, owner, ownerWords, bound) + IconNote(target) + (question.Length > 0 ? $"; it answers \"{question}\"" : ""), motif);
            return sealedAction;
        }
        if (authorize)
            GuardDeletion(screen, elements, ownWindow, step, target, destination, gesture, slides, () => AccordSummary(pkg, gesture, step, target, destination, owner, ownerWords, bound) + IconNote(target));
        return null;
    }
    // What is pasted there reaches a command line, on the phone or on the machine it shows: a line break runs the line.
    private const string Commands = @"(?i)term(?:ux|inal|ius|\b)|console|connectbot|juicessh|(?:^|[._])(?:ssh|telnet|shell|adb)|shell(?:$|[._])|vnc|\brd[cp]|remotedesktop|teamviewer|anydesk|rustdesk|parsec|splashtop";
    /// <summary>A line break is pasted, never pressed as Enter: in a text field of an app it is one more line, and sending stays a
    /// press on its button. Not so in a terminal or on the screen of another machine, nor surely in a web page.</summary>
    private static bool KeepsLines(NativeScreen screen, UiElement? target, string pkg) =>
        target is { Editable: true, IsPassword: false, IsOcr: false, Web: < 0, Window: 0 } && target.ClassName.EndsWith("EditText", StringComparison.Ordinal) && target.PackageName == pkg
        && !BrowserSites.Known(pkg) && !Regex.IsMatch(pkg, Commands) && !BrowserSites.OnAPage(BrowserSites.Tree(screen.Xml), target);
    /// <summary>Enter alone in the address bar of a known browser opens a page, like the suggestion below it. Not from a protected
    /// site, not towards one, not when another field says it has the focus, nor for what an address bar may run or hand to
    /// another app (javascript:, tel:, @assistant).</summary>
    private bool OpensAddress(NativeScreen screen, List<UiElement> elements, JsonObject step, UiElement? target, string pkg) =>
        target is { Editable: true, IsPassword: false } && target.PackageName == pkg && Str(step, "do") == "key" && Keys(Str(step, "keys").ToLowerInvariant()) is ["66"]
        && elements.Where(HasFocus).ToList() is [var focused] && ReferenceEquals(focused, target)
        && BrowserSites.InAddressBar(BrowserSites.Tree(screen.Xml), target) && !OnProtectedSite(pkg, SiteScope) && BrowserSites.OpensPage(target.RawText);
    /// <summary>The answer to a dialog that deletes for good: confirm=true alone, whatever the button is called. Enter and
    /// Space already need their accord on any button.</summary>
    private static void GuardDeletion(NativeScreen screen, List<UiElement> elements, bool ownWindow, JsonObject step, UiElement? target, UiElement? destination, string gesture, bool slides, Func<string> summary)
    {
        // The control under the finger at one end: a named element is pressed at its centre, which a part of it may cover.
        UiElement? Control(UiElement? end, string key)
        {
            var point = end is null || IsPoint(step[key]) ? null : ClearPoint(end, elements, out _);
            var at = end is null or { IsOcr: true } || point is null ? end : AtPoint(elements, point.Value.X, point.Value.Y) ?? end;
            return PressedOwner(at, elements, screen) ?? at;
        }
        // A finger lifted on the control it came down on presses it, however it moved in between.
        bool Presses() => Control(target, "target") is { } start && ReferenceEquals(start, Control(destination, "to"));
        if (Bool(step, "confirm") || !(gesture is "tap" or "long_press" or "double_tap" || gesture is "swipe" or "drag" && (slides || Presses())))
            return;
        if (DeletionDialog.AnswersYes(elements, target, screen.Width, screen.Height, ownWindow))
        {
            var action = summary() + "; what it answers deletes for good";
            NativeSafety.Require(step, action, motif: "deletion");
        }
    }
    /// <summary>The on-screen keyboard's frame while it is shown, null when it is hidden or the phone does not say. The
    /// keyboard is another window: it is never in the element tree, which holds the app's window only, so an element
    /// can be listed with bounds that the keyboard covers. Read from the insets line of the screen state, taken in
    /// the same exchange as the tree (Android 11-13: type=ITYPE_IME, 14+: type=ime).</summary>
    internal static (int Left, int Top, int Right, int Bottom)? Keyboard(NativeScreen screen)
    {
        foreach (Match m in Regex.Matches(screen.State, @"InsetsSource [^\r\n]*?type=(?:ITYPE_IME|ime) [^\r\n]*?frame=\[(-?\d+),(-?\d+)\]\[(-?\d+),(-?\d+)\][^\r\n]*?\bvisible=true"))
        {
            var edges = Enumerable.Range(1, 4).Select(i => int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture)).ToArray();
            if (edges[2] > edges[0] && edges[3] > edges[1])
                return (edges[0], edges[1], edges[2], edges[3]);
        }
        return null;
    }
    /// <summary>Closes the keyboard that covers a target with back, sent only because this very screen read shows the
    /// keyboard (back then closes it and nothing else), and returns the screen below once it stands still. Nothing is
    /// pressed afterwards unless the keyboard is gone and the same app is still in front.</summary>
    private (NativeScreen Screen, List<UiElement> Elements) CloseKeyboard(NativeScreen screen, List<UiElement> elements, JsonObject step)
    {
        Guard(screen, elements, step, null, "back", authorize: false);
        var package = Foreground(screen);
        Shell("input", "keyevent", "4");
        lastInput = DateTimeOffset.UtcNow;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var now = Read();
        while (true)
        {
            var closed = Keyboard(now) is null && Foreground(now) == package;
            if (clock.ElapsedMilliseconds >= Tuning.KeyboardCloseMs && !closed)
                throw new InvalidOperationException(Keyboard(now) is not null ? "Target is under the keyboard, which did not close (back sent once): nothing pressed; look again" : "The keyboard covered the target; after back closed it another app is in front: nothing pressed; look again");
            NativeSafety.StopGuard();
            Thread.Sleep(Tuning.SettlePollMs);
            var next = Read();
            // Gone, and two reads agree: the page under a closing keyboard slides back into place before it is aimed at.
            if (closed && Keyboard(next) is null && Foreground(next) == package && (next.Xml == now.Xml || clock.ElapsedMilliseconds >= Tuning.KeyboardCloseMs))
                return (next, Elements(next));
            now = next;
        }
    }
    /// <summary>The same target on the screen left by the closed keyboard: a [N] is followed by its identity (the page may
    /// have moved), text and ids are searched again.</summary>
    private (int X, int Y, UiElement? Element) ResolveUncovered(JsonNode? target, UiElement? before, List<UiElement> fresh)
    {
        try
        {
            if (before is not null && Regex.IsMatch(target!.ToString(), @"^\[\d+\]$"))
                return Front(FollowTarget(before, fresh) ?? throw new InvalidOperationException("the target cannot be told apart on the new screen"), fresh);
            return Resolve(target, fresh);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            throw new InvalidOperationException("The keyboard covered the target and was closed (back), then: " + e.Message + "; nothing pressed; look again", e);
        }
    }
    // act runs each step as: observe → aim → guard → send → settle → verify → remember. One observation per step: the
    // guard always judges the very screen the input is aimed on (type and clear re-guard after focusing their field).
    private sealed class ActRun
    {
        public readonly List<string> Reports = [];
        public readonly JsonArray SavedSteps = [];
        public bool AllVerified = true;
        public bool UnstableTarget;
        // The step in progress: the app its gesture is aimed at, and whether an input may have left for it.
        public string Package = "";
        // The last toast shown before the first gesture; null until a step has read the screen.
        public long? ToastMark;
        public bool Sending;
        // Its input did leave: whatever fails afterwards, the gesture may have acted.
        public bool Sent;
        // The step closed the background screen: there is nothing left to look at.
        public bool Closed;
        // then=auto joins the image: a step failed (✗), lost the link (?), or was not read back (~) on an unchanged screen.
        public bool ImageWanted;
    }
    private sealed class Aim
    {
        public int X, Y;
        public UiElement? Element;
        public int EndX, EndY;
        public UiElement? EndElement;
        public bool KeyboardClosed;
    }
    private JsonObject Act(JsonObject args)
    {
        NativeSafety.StopGuard();
        var remember = Str(args, "remember");
        if (remember.Length > 0 && Str(args, "routine").Length == 0 && args["steps"] is JsonArray { Count: 0 })
            return ForgetRoutine(remember);
        // Before any gesture: refused after them, a name with a space lost the report of what had been done.
        if (remember.Length > 0)
            RoutinePath(remember);
        var (steps, templates) = ActSteps(args);
        var run = new ActRun();
        edited = null;
        written.Clear();
        var routinePackage = remember.Length > 0 ? Foreground(Read()) : "";
        var index = 0;
        for (; index < steps.Count; index++)
        {
            var step = steps[index]!.AsObject();
            var action = Str(step, "do");
            var began = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (!ActStep(step, action, templates[index]!.AsObject(), run, began, more: index < steps.Count - 1, patience: Patience(index < steps.Count - 1 ? steps[index + 1]!.AsObject() : null)))
                    break;
                // A wait over, a page opened: none of it is done twice.
                begun = true;
            }
            catch (Exception ex) when (NativeSafety.Recoverable(ex) && ex is not OwnerHoldsException)
            {
                // Step boundary: any failure is reported as ✗ and stops the batch, never crashes the host.
                // An input left for the app and the step still failed: say so when the app crashed meanwhile.
                // The link dropped while an input was being sent: it may have arrived. "?" and no crash lookup (no link).
                // Same once it has left and the screen can no longer be read: not a failure of the gesture.
                var after = (run.Sent || inputLeft && ex is NativeSafety.EmergencyStop) && ex is not (NativeSafety.GuardRefusal or NativeSafety.UserActive or OperationCanceledException);
                if (ex is NativeSafety.LinkLost || after)
                {
                    run.Reports.Add("? " + action + (after ? ": sent, but the screen could not be read afterwards, effect unknown" : ": link lost during the gesture, effect unknown") + "; look before redoing it, never repeat blindly (" + ex.Message + ")");
                    NativeJournal.Write(action, CallForeground.Value, "~", began.Elapsed.TotalMilliseconds, ex);
                }
                else
                {
                    var crashed = run.Sending ? CrashDuring(run.Package, began) : null;
                    run.Reports.Add("✗ " + action + ": " + ex.Message + (crashed is null ? "" : " · " + crashed + "; full trace: logs"));
                    NativeJournal.Write(action, CallForeground.Value, "✗", began.Elapsed.TotalMilliseconds, ex);
                    if (NativeJournal.Current.Value is { } call)
                        call.StepError = ex;
                }
                run.AllVerified = false;
                if (ex is NativeSafety.GuardRefusal { AsksUser: true })
                    leavesAsked = true;
                // A refusal by rule (accord or confirmation asked, user holding the phone, stop) says all there is to say.
                run.ImageWanted = ex is not (NativeSafety.GuardRefusal or NativeSafety.UserActive or NativeSafety.EmergencyStop);
                break;
            }
        }
        if (index < steps.Count - 1)
            run.Reports.Add($"{steps.Count - 1 - index} later step(s) not run");
        if (remember.Length > 0 && run.AllVerified)
            SaveRoutine(remember, routinePackage, run);
        if (presenceWarning.Length > 0)
        {
            run.Reports.Add("⚠ " + presenceWarning);
            presenceWarning = "";
        }
        JsonObject view;
        try
        {
            var then = Str(args, "then", "auto");
            view = run.Closed ? Text("Nothing is open in the background any more; the user's screen was not touched.") : Look(new JsonObject { ["show"] = then == "auto" && run.ImageWanted ? "both" : then }, answer: true);
        }
        // The reports of gestures already sent must reach the agent even when the screen cannot be read afterwards
        // (link lost): without them it would only see an error and could send them again.
        catch (Exception e) when (ScreenUnread(e))
        {
            run.AllVerified = false;
            view = Text("Screen not read after the gestures: " + e.Message + ". Check the link with phone, then look.");
        }
        var toasts = ToastsSince(run.ToastMark, Str(args, "then", "auto") != "none");
        run.Reports.AddRange(toasts.Select(t => $"Toast {t.Package}: {t.Text}"));
        view["content"]!.AsArray().Insert(0, new JsonObject { ["type"] = "text", ["text"] = NativeSafety.Mask(string.Join('\n', run.Reports)) });
        // No structuredContent: Claude Code then shows it alone, and the updated list and image never reached the agent
        // (December 2026: two acts in three were followed by a look for the list they had already returned).
        view.Remove("structuredContent");
        if (NativeJournal.Current.Value is { } done)
            done.Unverified = !run.AllVerified;
        return view;
    }
    /// <summary>The steps to run (given, or a saved routine) with their parameters filled in, and the untouched templates
    /// a new routine is recorded from. Nothing is sent when a step is unknown or a parameter missing.</summary>
    private (JsonArray Steps, JsonArray Templates) ActSteps(JsonObject args)
    {
        var steps = args["steps"]?.DeepClone().AsArray();
        var routine = Str(args, "routine");
        if (routine.Length > 0)
        {
            if (steps is not null)
                throw new ArgumentException("Use either steps or routine");
            var saved = JsonNode.Parse(File.ReadAllText(RoutinePath(routine)))!.AsObject();
            var expected = Str(saved, "package");
            if (expected.Length > 0 && Foreground(Read()) != expected)
                throw new InvalidOperationException("Routine was recorded in " + expected + "; open that app before replaying");
            steps = saved["steps"]!.DeepClone().AsArray();
        }
        if (steps is null || steps.Count == 0)
            throw new ArgumentException("steps required");
        judgedWindow = null;
        var templates = steps.DeepClone().AsArray();
        var parameters = args["params"]?.AsObject();
        foreach (var step in steps.OfType<JsonObject>().Where(s => s["text"] is not null))
        {
            var text = Str(step, "text");
            var substitutions = Regex.Matches(text, @"\{\{(\w+)\}\}");
            if (substitutions.Count == 0)
                continue;
            if (Str(step, "do") == "type" && Regex.Replace(text, @"\{\{\w+\}\}", "").Trim().Length > 0)
                throw new ArgumentException("Parameterized typed text must contain only parameters");
            foreach (Match parameter in substitutions)
            {
                if (parameters?[parameter.Groups[1].Value] is null)
                    throw new ArgumentException("Missing routine parameter: " + parameter.Groups[1].Value);
                text = text.Replace(parameter.Value, parameters[parameter.Groups[1].Value]!.ToString());
            }
            step["text"] = text;
        }
        foreach (var node in steps)
        {
            if (node is not JsonObject s || !Gestures.Contains(Str(s, "do")))
                throw new ArgumentException("Unknown gesture or missing do; no input sent");
            // A pattern that cannot be read is refused before the first gesture, not once the screen it was for is there.
            if (Str(s, "do") is "wait" or "scroll")
                Named(Str(s, Str(s, "do") == "wait" ? "text" : "until").Trim());
        }
        return (steps, templates);
    }
    /// <summary>Runs one step; false stops the batch (effect not read back).</summary>
    private bool ActStep(JsonObject step, string action, JsonObject template, ActRun run, System.Diagnostics.Stopwatch began, bool more, int patience)
    {
        run.Sending = false;
        run.Sent = false;
        inputLeft = false;
        if (action is not ("type" or "clear"))
        {
            edited = null;
            written.Clear();
        }
        // Each step's line names the way that step used; a step stopped before sending names none.
        if (NativeJournal.Current.Value is { } call)
            call.Step = null;
        // Before anything of the call left, the wait for the user was that of the call itself (RunOnceFree).
        var held = begun ? NativeJournal.Current.Value?.WaitedMs ?? 0 : 0;
        var screen = Arrived(Observe(action));
        // open_url waits for the user when its page is opened.
        begun |= action is not ("wait" or "open_url");
        run.ToastMark ??= ToastMark();
        held = (NativeJournal.Current.Value?.WaitedMs ?? 0) - held;
        if (held > 2000)
            run.Reports.Add($"Waited {held / 1000:0} s for the user to leave the phone");
        if (action == "wait")
        {
            var pause = OnlyPauses(step);
            screen = pause ? Pause(step) : WaitFor(step, screen);
            run.Reports.Add(pause ? $"✓ waited {Seconds(step).ToString("0.#", CultureInfo.InvariantCulture)} s" : "✓ wait condition observed");
            NativeJournal.Write(action, Foreground(screen), "✓", began.Elapsed.TotalMilliseconds);
            run.SavedSteps.Add(template.DeepClone());
            return true;
        }
        if (action == "open_url")
        {
            var current = NativeJournal.Current.Value;
            if (current is not null)
                current.Unverified = false;
            var opened = Launch(new JsonObject { ["action"] = "android.intent.action.VIEW", ["data"] = Str(step, "text"), ["confirm"] = step["confirm"]?.DeepClone(), ["accord"] = step["accord"]?.DeepClone(), ["then"] = "none" });
            var saved = template.DeepClone().AsObject();
            saved.Remove("confirm");
            saved.Remove("accord");
            run.SavedSteps.Add((JsonNode?)saved);
            var arrived = current?.Unverified != true;
            run.Reports.Add((arrived ? "✓ " : "~ ") + "open_url: " + (opened["content"]?[0]?["text"]?.ToString() ?? "").Split('\n')[0]);
            NativeJournal.Write(action, CallForeground.Value, arrived ? "✓" : "~", began.Elapsed.TotalMilliseconds);
            run.AllVerified &= arrived;
            return arrived;
        }
        var elements = Elements(screen);
        var keyCodes = action == "key" ? Keys(Str(step, "keys").ToLowerInvariant()) : [];
        if (hidden && keyCodes is ["3"])
        {
            CloseHidden();
            run.Closed = true;
            run.Reports.Add("✓ key: background screen closed, with the app opened there");
            NativeJournal.Write(action, Foreground(screen), "✓", began.Elapsed.TotalMilliseconds);
            return false;
        }
        if (hidden && keyCodes is ["187"])
            throw new InvalidOperationException("The background screen has no list of recent apps: launch(app) opens another one there");
        if (action == "tap" && step["targets"] is JsonArray)
            return TapEach(step, run, began, screen, elements);
        var aim = AimStep(step, action, ref screen, ref elements, keyCodes, follows: run.SavedSteps.Count > 0);
        if (aim.KeyboardClosed)
            run.Reports.Add("The keyboard covered the target: closed (back) before the " + action);
        run.Package = Foreground(screen);
        if (action == "key")
            GuardKeys(screen, elements, keyCodes);
        var guardGesture = action != "key" ? action : !SafeKeys(keyCodes) ? "enter" : NavigationGesture(keyCodes);
        if (action != "scroll")
            Guard(screen, elements, step, aim.Element, guardGesture, authorize: action != "type", destination: aim.EndElement);
        if (action is "tap" or "long_press" or "double_tap" or "swipe" or "drag" && !Bool(step, "confirm") && (Unseen(screen, elements, aim.X, aim.Y) || action is "swipe" or "drag" && Unseen(screen, elements, aim.EndX, aim.EndY)))
            throw new NativeSafety.GuardRefusal("This web page could not be read on its image (it keeps moving): what stands at this point is unknown, nothing sent. Look again once it stands still; confirm=true only on the user's explicit order for this press", "unread_page") { AsksUser = true };
        if (action == "scroll" && step["until"] is not null)
        {
            run.Reports.Add(ScrollUntil(step, aim, screen, elements, run));
            NativeJournal.Write(action, run.Package, "✓", began.Elapsed.TotalMilliseconds);
            RecordStep(step, template, aim, run, elements, screen);
            return true;
        }
        run.Sending = true;
        inputLeft = false;
        // What is typed to search waits for nobody.
        if (action == "type" && (aim.Element is null || ScreenParser.Composes(aim.Element)))
            leavesUnsent = true;
        var named = aim.Element;
        (screen, elements) = SendStep(step, action, aim, screen, elements, keyCodes);
        run.Sent = true;
        lastInput = DateTimeOffset.UtcNow;
        KeepScreenAwake(screen);
        var (judged, listed) = (screen, elements);
        var sliding = windowCame.Window.Length > 0 && windowCame.Window == FocusedWindow(judged) && DateTimeOffset.UtcNow - windowCame.At < TimeSpan.FromSeconds(1);
        bool Done(NativeScreen now) => Verified(step, action, aim, judged, listed, now, Elements(now), sliding);
        // A list keeps sliding a little after the finger is lifted: its rows are told once they stand still.
        var after = SettleAfter(screen, Done, more || action == "scroll", patience);
        judgedWindow = FocusedWindow(after);
        var verified = Done(after);
        // Nothing read back, or the app is no longer in front: the crash buffer says whether it died on this gesture.
        // A crash is not the effect asked for, whatever the screen shows next: named, and the batch stops there.
        var leaving = action == "key" && keyCodes is ["3"] or ["187"];
        var crashed = !verified || !leaving && Foreground(after) != run.Package ? CrashDuring(run.Package, began) : null;
        if (crashed is not null)
            verified = false;
        run.Reports.Add((verified ? "✓ " : "~ ") + action + (verified ? " effect read back" : crashed is not null ? " sent, then " + crashed + "; do not repeat; full trace: logs" : " sent, effect unverified; do not repeat"));
        NativeJournal.Write(action, Foreground(after), verified ? "✓" : "~", began.Elapsed.TotalMilliseconds);
        if (!verified)
        {
            run.AllVerified = false;
            run.ImageWanted = after.Xml == screen.Xml && after.Over == screen.Over;
            return false;
        }
        if (step["accord"] is not null || keyCodes is ["66"])
            leavesUnsent = leavesAsked = false;
        // A yes to something else: a text typed there still waits.
        else if (Bool(step, "confirm"))
            leavesAsked = false;
        if (action is "type" or "clear")
            NoteEdited(step["target"], named, FollowField(aim.Element!, Elements(after)));
        RecordStep(step, template, aim, run, elements, screen);
        return true;
    }
    /// <summary>Keeps a step that went through for the routine being recorded. Only a requested routine needs stable targets,
    /// and an unstable one cancels the recording, never the reported success (a false ✗ invites a double tap).</summary>
    private static void RecordStep(JsonObject step, JsonObject template, Aim aim, ActRun run, List<UiElement> elements, NativeScreen screen)
    {
        var record = template.DeepClone().AsObject();
        record.Remove("confirm");
        record.Remove("accord");
        if (step["target"] is not null && aim.Element is not null)
            record["target"] = StableTarget(aim.Element, elements, Str(step, "do"));
        if (step["to"] is not null && aim.EndElement is not null)
            record["to"] = StableTarget(aim.EndElement, elements, Str(step, "do"));
        if (record["target"]?.ToString() is { Length: 0 } || record["to"]?.ToString() is { Length: 0 })
            run.UnstableTarget = true;
        // A list scrolled or a picture zoomed from a point is so from its centre too.
        if (Str(step, "do") is not ("scroll" or "zoom"))
        {
            var (from, to) = (IsPoint(step["target"]), IsPoint(step["to"]));
            if (from && aim.Element is { } start && !SameAtCentre(start, aim.X, aim.Y, elements, screen) || to && aim.EndElement is { } end && !SameAtCentre(end, aim.EndX, aim.EndY, elements, screen)
                || (from || to) && aim.Element is not null && aim.Element == aim.EndElement)
                run.UnstableTarget = true;
        }
        run.SavedSteps.Add((JsonNode?)record);
    }
    /// <summary>A routine finds the element again, not the point, and presses its centre: the same gesture on a button, another one on
    /// a slider or somewhere in a large area.</summary>
    private static bool SameAtCentre(UiElement e, int x, int y, List<UiElement> elements, NativeScreen screen)
    {
        if (e.IsOcr)
            return true;
        if (Regex.IsMatch(e.ClassName, @"(?i)seekbar|ratingbar|slider|picker|wheel") || Regex.IsMatch(e.ResourceId, @"(?i)seekbar|slider"))
            return false;
        return (e.Clickable || e.LongClickable || e.Checkable || e.Editable) && IsControl(e, screen) || PressedOwner(e, elements, screen) is not null
            || Math.Abs(x - e.CenterX) * 4 <= e.Right - e.Left && Math.Abs(y - e.CenterY) * 4 <= e.Bottom - e.Top;
    }
    /// <summary>The screen a step is judged on: owner not holding the phone, trusted lock lifted, screen awake.</summary>
    private NativeScreen Observe(string action)
    {
        if (action == "wait")
            return ReadWords();
        var screen = Read();
        if (action == "open_url")
            return screen;
        // What the user did meanwhile may have changed everything: aimed and judged on the screen they left.
        if (WaitForOwner(screen))
            screen = Read();
        screen = LiftTrustedLock(screen);
        if (!Awake(screen) && !Locked(screen))
        {
            Shell("input", "keyevent", "KEYCODE_WAKEUP");
            lastInput = DateTimeOffset.UtcNow;
            screen = Read();
        }
        return screen;
    }
    /// <summary>A wait that names nothing: a pause of its timeout. Agents that had no way to say so waited for a text that could
    /// not come ("zzz"), and got a failure, an image and the rest of their batch dropped (26 waits out of 153, 26/12/2026).</summary>
    private static bool OnlyPauses(JsonObject step) => Str(step, "do") == "wait" && !Bool(step, "gone") && WaitNames.All(name => step[name] is null);
    // Where a wait may name what it waits for: text, or by mistake where other gestures do, which is refused and never a pause.
    private static readonly string[] WaitNames = ["text", "target", "until", "to", "keys"];
    private static double Seconds(JsonObject step) => Math.Clamp(step["timeout"]?.GetValue<double>() ?? (OnlyPauses(step) ? 2 : 5), 0, 30);
    private NativeScreen Pause(JsonObject step)
    {
        for (var until = DateTime.UtcNow.AddSeconds(Seconds(step)); DateTime.UtcNow < until;)
        {
            NativeSafety.StopGuard();
            Thread.Sleep((int)Math.Clamp((until - DateTime.UtcNow).TotalMilliseconds, 1, 80));
        }
        return ReadWords();
    }
    /// <summary>The next step waits for what this gesture brings: a page that takes its time is given that wait, and at most
    /// Tuning.SettleAwaitedMs, before the gesture is said to have had no effect, which would drop the wait itself.</summary>
    private static int Patience(JsonObject? next) => next is null || Str(next, "do") != "wait" ? 0 : (int)Math.Min(Seconds(next) * 1000, Tuning.SettleAwaitedMs);
    private NativeScreen WaitFor(JsonObject step, NativeScreen screen)
    {
        var seconds = Seconds(step);
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        var wanted = Str(step, "text").Trim();
        var words = NativeSafety.Comparable(wanted);
        var named = Named(wanted);
        if (named is null && words.Length == 0)
            throw new ArgumentException("wait needs the text to wait for, in text: words, id:, desc: or /regular expression/");
        var id = wanted.StartsWith("id:", StringComparison.Ordinal) ? wanted[3..] : null;
        // Only the app's tree holds these: it says them gone by itself, without a word on the screen.
        var inTree = id is not null || wanted.StartsWith("desc:", StringComparison.Ordinal);
        var gone = Bool(step, "gone");
        var readable = lastScreen is not null && HasTree(lastScreen) ? lastScreen : screen;
        // Read before: anywhere, and in the app's own tree (neither on an image nor in a web page).
        var (seen, native) = (false, false);
        bool Shows(List<UiElement> elements, string tree)
        {
            var showing = elements.Where(e => e.Other.Length == 0).Where(e => named?.Invoke(e) ?? NativeSafety.Comparable(e.Text + " " + e.ContentDesc).Contains(words, StringComparison.Ordinal)).ToList();
            seen |= showing.Count > 0;
            native |= showing.Any(e => !e.IsOcr && e.Web < 0);
            // An id may stand on what the list leaves out: a spinner has nothing to read nor to press.
            return showing.Count > 0 || id is not null && Regex.Matches(tree, "resource-id=([\"'])(.*?)\\1").Any(m => SameId(m.Groups[2].Value, id));
        }
        Shows(last, "");
        // Why nothing can be said of the text: null when it can.
        string? blind = null;
        bool Met(NativeScreen now)
        {
            var elements = Elements(now);
            var shown = Shows(elements, now.Xml);
            // Not a word read, in the tree or on the image: that proves a text gone only if it was read before, and only on
            // an image that Windows could read. A web page left unread proves nothing of a text that may be in it.
            blind = shown ? null
                : !(inTree && HasTree(now)) && !Named(elements) && !(seen && now.Image is not null && !ocrFailed) ? "no text could be read on the screen"
                : !native && now.Image is null && DrawnPages(now).Count > 0 ? "the web page could not be read on its image (it keeps moving)" : null;
            return !Unread(readable, now) && blind is null && shown != gone;
        }
        while (!Met(screen))
        {
            NativeSafety.StopGuard();
            if (DateTime.UtcNow >= deadline)
                // The reason first: the journal keeps the start of a message, up to the first quote or colon.
                throw new TimeoutException($"{blind ?? (gone ? "still there" : "not on the screen below")} after {seconds.ToString("0.#", CultureInfo.InvariantCulture)} s: \"{NativeSafety.Mask(wanted)}\"");
            Thread.Sleep(80);
            screen = ReadWords();
            if (HasTree(screen))
                readable = screen;
        }
        return screen;
    }
    private static bool HasTree(NativeScreen screen) => screen.Xml.Contains("<node", StringComparison.Ordinal);
    /// <summary>A read that came back empty or in error where there was a tree before: an app redrawing, not a screen whose
    /// content is gone.</summary>
    private static bool Unread(NativeScreen before, NativeScreen now) => HasTree(before) && !HasTree(now);
    /// <summary>The target of a step that follows another one: what the previous gesture opened may still be on its way
    /// (a page's rows, a "Save" that wakes up once the text is in), so the screen is read again for a moment before saying
    /// that the target is missing, disabled or covered. [N] and x,y name what was seen: they never wait.</summary>
    private (int X, int Y, UiElement? Element) ResolveLate(JsonNode? target, ref NativeScreen screen, ref List<UiElement> elements, string action)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return Resolve(target, elements, action, screen: screen);
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException && target is not null && !IsPoint(target) && !Regex.IsMatch(target.ToString(), @"^\[\d+\]$")
                && !error.Message.StartsWith("Ambiguous", StringComparison.Ordinal) && clock.ElapsedMilliseconds < Tuning.LateTargetMs)
            {
                NativeSafety.StopGuard();
                Thread.Sleep(100);
                var next = ReadWords();
                if (Unread(screen, next))
                    continue;
                next = Arrived(next);
                (screen, elements) = (next, Elements(next));
            }
        }
    }
    private Aim AimStep(JsonObject step, string action, ref NativeScreen screen, ref List<UiElement> elements, List<string> keyCodes, bool follows = false)
    {
        var aim = new Aim();
        var ends = action is "swipe" or "drag";
        if (action == "key")
        {
            aim.Element = elements.FirstOrDefault(HasFocus);
        }
        else if (action is "type" or "clear" && step["target"] is null)
        {
            var fields = elements.Where(e => HasFocus(e) && e.Editable).ToList();
            if (fields.Count > 1)
                throw new InvalidOperationException("Several fields say they have the focus, no input sent: give target (the field)");
            aim.Element = fields.FirstOrDefault() ?? throw new InvalidOperationException("No editable field has the focus, no input sent: give target (the field), or tap the field first");
        }
        else if (action is "scroll" or "zoom" && step["target"] is null)
        {
            aim.X = screen.Width / 2;
            aim.Y = screen.Height / 2;
            aim.Element = AtPoint(elements, aim.X, aim.Y);
        }
        else
        {
            (aim.X, aim.Y, aim.Element) = follows ? ResolveLate(step["target"], ref screen, ref elements, action) : Resolve(step["target"], elements, action, screen: screen);
        }
        if (action is "type" or "clear" && aim.Element?.Editable != true)
            throw new InvalidOperationException("Target is not an editable field");
        if (ends)
            (aim.EndX, aim.EndY, aim.EndElement) = Resolve(step["to"], elements, action, end: true);
        // Up and down, a finger passes over it; what stands over it in another window is not it.
        if (hidden && BrightnessBar(elements) is { } bar && (action == "key" ? HasFocus(bar) && Regex.IsMatch(Str(step, "keys"), "left|right|plus|minus", RegexOptions.IgnoreCase)
            : (action != "scroll" || Direction(step) is "left" or "right") && (aim.Element is null || aim.Element.Window == bar.Window) && aim.X >= bar.Left && aim.X < bar.Right && aim.Y >= bar.Top && aim.Y < bar.Bottom))
            throw new NativeSafety.GuardRefusal("This slider sets the brightness of the background screen, not of the phone: nothing sent; " + PhoneBrightness, "hidden_brightness");
        // A named element whose press point lies under the keyboard: the press would land on a key. The keyboard is
        // closed first and the target found again. A point given as x,y there names a key, which the tree does not
        // hold: Enter or Send would go out judged on whatever lies behind the keyboard.
        if ((action is "tap" or "long_press" or "double_tap" or "swipe" or "drag" or "scroll" || action is "type" or "clear" && !HasFocus(aim.Element)) && Keyboard(screen) is { } keys)
        {
            bool OnKeys(string key, int x, int y) => IsPoint(step[key]) && x >= keys.Left && x < keys.Right && y >= keys.Top && y < keys.Bottom;
            if (OnKeys("target", aim.X, aim.Y) || ends && OnKeys("to", aim.EndX, aim.EndY))
                throw new NativeSafety.GuardRefusal("Point on the on-screen keyboard: nothing pressed. Use type for text, key for a key (enter needs its accord)", "keyboard_key");
        }
        if (action is "tap" or "long_press" or "double_tap" or "type" or "clear" or "swipe" or "drag" && Keyboard(screen) is { } keyboard)
        {
            bool Under(string key, int x, int y, UiElement? element) => element is not null && step[key] is not null && !IsPoint(step[key]) && x >= keyboard.Left && x < keyboard.Right && y >= keyboard.Top && y < keyboard.Bottom;
            if (Under("target", aim.X, aim.Y, aim.Element) || ends && Under("to", aim.EndX, aim.EndY, aim.EndElement))
            {
                // Judged first as it stands: a press that would be refused anyway does not close the keyboard.
                Guard(screen, elements, step, aim.Element, action, authorize: false, destination: aim.EndElement);
                (screen, elements) = CloseKeyboard(screen, elements, step);
                (aim.X, aim.Y, aim.Element) = ResolveUncovered(step["target"], aim.Element, elements);
                if (ends)
                    (aim.EndX, aim.EndY, aim.EndElement) = ResolveUncovered(step["to"], aim.EndElement, elements);
                aim.KeyboardClosed = true;
            }
        }
        // On a web page, what is really under the finger, whatever the boxes say.
        if (action is "tap" or "long_press" or "double_tap" or "swipe" or "drag" || action is "type" or "clear" && !HasFocus(aim.Element))
        {
            aim.Element = OnPage(step["target"], aim.X, aim.Y, aim.Element, elements, moving: ends, confirmed: Bool(step, "confirm"));
            if (ends)
                aim.EndElement = OnPage(step["to"], aim.EndX, aim.EndY, aim.EndElement, elements, moving: true, confirmed: true);
            if (action is "type" or "clear" && aim.Element?.Editable != true)
                throw new InvalidOperationException("Target is covered by another element: nothing typed");
        }
        return aim;
    }
    /// <summary>Sends the gesture. Returns the screen the step ends on before settling (a focused field for type/clear).</summary>
    private (NativeScreen Screen, List<UiElement> Elements) SendStep(JsonObject step, string action, Aim aim, NativeScreen screen, List<UiElement> elements, List<string> keyCodes)
    {
        string X() => aim.X.ToString(CultureInfo.InvariantCulture);
        string Y() => aim.Y.ToString(CultureInfo.InvariantCulture);
        pressing = aim.Element is null ? null : PressedOwner(aim.Element, elements, screen) ?? aim.Element;
        // The journal's technique: the way this gesture reaches the phone (a scroll names its own, as it may fall back).
        if (action is not ("scroll" or "zoom" or "type"))
            NativeJournal.Via("adb:input");
        switch (action)
        {
            case "tap":
                Shell("input", "tap", X(), Y());
                break;
            case "double_tap":
                {
                    Shell("input", "tap", X(), Y());
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var second = Read();
                    var secondElements = Elements(second);
                    if (clock.Elapsed.TotalMilliseconds > 250)
                        throw new IOException("First tap sent; screen recheck exceeded 250 ms, so no second tap sent");
                    var unapproved = step.DeepClone().AsObject();
                    unapproved.Remove("accord");
                    if (!Bool(step, "confirm") && Unseen(second, secondElements, aim.X, aim.Y))
                        throw new IOException("First tap sent; the web page could not be read again on its image, so no second tap sent");
                    Guard(second, secondElements, unapproved, AtPoint(secondElements, aim.X, aim.Y), "double_tap");
                    Shell("input", "tap", X(), Y());
                    break;
                }
            case "long_press":
                Shell("input", "swipe", X(), Y(), X(), Y(), "650");
                break;
            case "type":
                if (step["target"] is not null && !HasFocus(aim.Element))
                {
                    Shell("input", "tap", X(), Y());
                    (screen, elements, aim.Element) = Focused(aim.Element!, Foreground(screen), elements.Count(e => e.Editable) == 1) ?? throw new IOException("Field focus changed after tap; nothing typed");
                }
                Guard(screen, elements, step, aim.Element, "type");
                NativeJournal.Via("helper:paste");
                PasteText(Str(step, "text"), aim.Element!);
                break;
            case "clear":
                if (step["target"] is not null && !HasFocus(aim.Element))
                {
                    Shell("input", "tap", X(), Y());
                    (screen, elements, aim.Element) = Focused(aim.Element!, Foreground(screen), elements.Count(e => e.Editable) == 1) ?? throw new IOException("Target field did not receive focus; nothing cleared");
                    Guard(screen, elements, step, aim.Element, "clear");
                }
                Shell("input", "keycombination", "113", "29");
                Shell("input", "keyevent", "67");
                break;
            case "key":
                if (keyCodes.Count == 1)
                    Shell("input", "keyevent", keyCodes[0]);
                else
                    Shell(["input", "keycombination", .. keyCodes]);
                break;
            case "swipe":
                Shell("input", "swipe", X(), Y(), aim.EndX.ToString(CultureInfo.InvariantCulture), aim.EndY.ToString(CultureInfo.InvariantCulture), "400");
                break;
            case "drag":
                if (!hidden && OnHome(screen))
                    HomeDrag(aim, screen);
                else
                    Shell("input", "draganddrop", X(), Y(), aim.EndX.ToString(CultureInfo.InvariantCulture), aim.EndY.ToString(CultureInfo.InvariantCulture), "1600");
                break;
            case "scroll":
                (screen, elements) = Scroll(step, aim, screen, elements);
                break;
            case "zoom":
                Zoom(step, aim, screen, elements);
                break;
        }
        return (screen, elements);
    }
    /// <summary>The field just tapped, once it has the focus (slow apps give it a moment later); null when another field or
    /// app took it, when it hides what is typed, or when nothing came. Never a second tap.</summary>
    private (NativeScreen Screen, List<UiElement> Elements, UiElement Field)? Focused(UiElement wanted, string package, bool only)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // While its keyboard slides in, a browser moves and resizes the page: its fields are readable again once it is up.
        var longest = BrowserSites.Known(package) ? Tuning.PageFocusMs : Tuning.FocusMs;
        while (true)
        {
            // No image: a field is the tree's or the page's, never a word read on a picture.
            var screen = Read(ocr: false);
            var elements = Elements(screen);
            var fields = elements.Where(e => HasFocus(e) && e.Editable).ToList();
            // Without an id of its own (web page, Compose), a field is told apart by its place in the tree: the focus may
            // still be on its neighbour.
            var named = wanted.ResourceId.Length > 0 && elements.Count(e => e.Editable && e.ResourceId == wanted.ResourceId) == 1;
            if (fields.Count == 1 && fields[0].ResourceId == wanted.ResourceId && fields[0].PackageName == wanted.PackageName && (named || only && elements.Count(e => e.Editable) == 1 || fields[0].ZPath == wanted.ZPath))
            {
                // A browser answers a tap on a field with its keyboard, or with a sheet of its own (saved passwords, cards)
                // drawn over the page: nothing is typed under that sheet.
                if (BrowserSites.Known(package) && Keyboard(screen) is null)
                {
                    if (clock.ElapsedMilliseconds < Tuning.FocusMs)
                    {
                        NativeSafety.StopGuard();
                        Thread.Sleep(Tuning.SettlePollMs);
                        continue;
                    }
                    Front(fields[0], elements);
                }
                return fields[0].IsPassword ? null : (screen, elements, fields[0]);
            }
            if (fields.Any(e => e.IsPassword) || HasTree(screen) && Foreground(screen) != package || clock.ElapsedMilliseconds >= longest)
                return null;
            NativeSafety.StopGuard();
            Thread.Sleep(Tuning.SettlePollMs);
        }
    }
    /// <summary>The list that was named, or that holds what was named; null when no target names one.</summary>
    private static UiElement? NamedList(JsonObject step, Aim aim, List<UiElement> elements) => step["target"] is null || IsPoint(step["target"]) || aim.Element is not { } named ? null
        : named.Scrollable ? named : ListOf(named, elements);
    /// <summary>The list that "until" goes through, whose visible size bounds each notch: the one named, else the one in front
    /// at the point aimed at, else the largest on the screen. Rows of chips and carousels that lie across the way are left
    /// out: the finger moves the list around them.</summary>
    private static UiElement? ListToSearch(JsonObject step, Aim aim, NativeScreen screen, List<UiElement> elements, bool vertical)
    {
        if (NamedList(step, aim, elements) is { } named)
            return named;
        bool Along(UiElement list)
        {
            if (vertical ? list.Bottom - list.Top < screen.Height / 8 || list.ClassName.Contains("Horizontal", StringComparison.Ordinal) : list.Right - list.Left < screen.Width / 8)
                return false;
            var start = list.ZPath.Length + 1;
            var items = elements.Where(e => e.ZPath.StartsWith(list.ZPath + "/", StringComparison.Ordinal)).GroupBy(e => e.ZPath[start..].Split('/')[0], StringComparer.Ordinal)
                .Select(g => vertical ? (From: g.Min(e => e.Top), To: g.Max(e => e.Bottom)) : (From: g.Min(e => e.Left), To: g.Max(e => e.Right))).ToList();
            return items.Count < 2 || items.Max(i => i.From) >= items.Min(i => i.To);
        }
        var front = AtPoint(elements, aim.X, aim.Y);
        for (var list = front is { Scrollable: true } ? front : front is null ? null : ListOf(front, elements); list is not null; list = ListOf(list, elements))
            if (Along(list))
                return list;
        return step["target"] is not null ? null
            : elements.Where(e => e.Scrollable && e.Other.Length == 0 && e.ZPath.Length > 0 && Along(e) && ClearPoint(e, elements, out _) is not null).MaxBy(e => (long)(e.Right - e.Left) * (e.Bottom - e.Top));
    }
    /// <summary>Where a scroll may move the finger: inside its list when it has one, never over the keyboard, whose keys
    /// would take it for typing.</summary>
    private static (int Left, int Top, int Right, int Bottom) ScrollArea(UiElement? list, NativeScreen screen)
    {
        var area = (Left: 0, Top: 0, Right: screen.Width, Bottom: screen.Height);
        if (list is not null)
            area = (Math.Max(0, list.Left), Math.Max(0, list.Top), Math.Min(screen.Width, list.Right), Math.Min(screen.Height, list.Bottom));
        if (Keyboard(screen) is { } keys && keys.Top > area.Top)
            area.Bottom = Math.Min(area.Bottom, keys.Top);
        return area;
    }
    /// <summary>The innermost list that holds an element.</summary>
    private static UiElement? ListOf(UiElement element, List<UiElement> elements) => elements.Where(e => e.Scrollable && e.ZPath.Length > 0 && element.ZPath.StartsWith(e.ZPath + "/", StringComparison.Ordinal)).MaxBy(e => e.ZPath.Length);
    private static string Direction(JsonObject step) => Str(step, "direction", "down") is "up" or "down" or "left" or "right" ? Str(step, "direction", "down")
        : throw new ArgumentException("scroll requires up/down/left/right; use zoom for in/out");
    private const int ShortestScroll = 40;
    /// <summary>The finger's way for one notch of this length, inside the area.</summary>
    /// <param name="stay">A point given as x,y stays where it was asked, unless the keyboard is in the way.</param>
    private static ((int X, int Y) From, (int X, int Y) To) ScrollPath(string direction, Aim aim, (int Left, int Top, int Right, int Bottom) area, int length, bool stay)
    {
        if (length < ShortestScroll)
            throw new ArgumentException("Target too small to scroll");
        var dx = direction == "left" ? length : direction == "right" ? -length : 0;
        var dy = direction == "down" ? -length : direction == "up" ? length : 0;
        var centerX = stay ? aim.X : Math.Clamp(aim.X, area.Left + Math.Abs(dx) / 2, Math.Max(area.Left + Math.Abs(dx) / 2, area.Right - 1 - Math.Abs(dx) / 2));
        var centerY = stay && aim.Y + Math.Abs(dy) / 2 < area.Bottom ? aim.Y : Math.Clamp(aim.Y, area.Top + Math.Abs(dy) / 2, Math.Max(area.Top + Math.Abs(dy) / 2, area.Bottom - 1 - Math.Abs(dy) / 2));
        return ((centerX - dx / 2, centerY - dy / 2), (centerX + dx / 2, centerY + dy / 2));
    }
    /// <summary>One notch, judged on the screen just read, right before the finger moves.</summary>
    private void ScrollOnce(JsonObject step, (int X, int Y) from, (int X, int Y) to, NativeScreen screen, List<UiElement> elements)
    {
        if (from.X < 0 || from.Y < 0 || to.X < 0 || to.Y < 0 || from.X >= screen.Width || to.X >= screen.Width || from.Y >= screen.Height || to.Y >= screen.Height)
            throw new ArgumentException("Scroll path outside screen");
        Guard(screen, elements, step, AtPoint(elements, from.X, from.Y), "scroll", destination: AtPoint(elements, to.X, to.Y));
        if (Tuning.SteadyScroll)
            SteadySwipe(from.X, from.Y, to.X, to.Y);
        else
        {
            NativeJournal.Via("adb:input");
            Shell("input", "swipe", from.X.ToString(CultureInfo.InvariantCulture), from.Y.ToString(CultureInfo.InvariantCulture), to.X.ToString(CultureInfo.InvariantCulture), to.Y.ToString(CultureInfo.InvariantCulture), "350");
        }
    }
    private (NativeScreen Screen, List<UiElement> Elements) Scroll(JsonObject step, Aim aim, NativeScreen screen, List<UiElement> elements)
    {
        var direction = Direction(step);
        var area = ScrollArea(NamedList(step, aim, elements), screen);
        // A third of the screen, less when the list itself is smaller.
        var length = direction is "up" or "down" ? Math.Min(screen.Height / 3, (area.Bottom - area.Top) * 8 / 10) : Math.Min(screen.Width / 3, (area.Right - area.Left) * 8 / 10);
        var (from, to) = ScrollPath(direction, aim, area, length, IsPoint(step["target"]));
        var amount = Math.Clamp(Num(step, "amount", 1), 1, 10);
        if (step["accord"] is not null && amount > 1)
            throw new InvalidOperationException("An accord authorizes one scroll only; amount must be 1");
        var original = (screen, elements);
        var package = Foreground(screen);
        for (var n = 0; n < amount; n++)
        {
            if (n > 0)
            {
                try
                {
                    NativeSafety.StopGuard();
                }
                catch (NativeSafety.EmergencyStop e) { throw new NativeSafety.EmergencyStop($"{e.Message} (after {n} of {amount} notches {direction})"); }
                // Read at once, nothing but our own swipe could be seen: a finger must have had the time to come after it.
                if (lastInput.AddMilliseconds(3 * Tuning.OwnInputMs) - DateTimeOffset.UtcNow is { Ticks: > 0 } early)
                    Thread.Sleep(early);
                screen = Read();
                try
                {
                    StillOurs(screen, package);
                }
                catch (Exception e) when (e is NativeSafety.UserActive or InvalidOperationException)
                {
                    var done = $" after {n} of {amount} notches {direction}";
                    throw e is NativeSafety.UserActive ? new NativeSafety.UserActive(e.Message + done) : new InvalidOperationException(e.Message + done);
                }
                elements = Elements(screen);
            }
            ScrollOnce(step, from, to, screen, elements);
            lastInput = DateTimeOffset.UtcNow;
        }
        // Verification compares with the screen before the first swipe, whatever the amount.
        return amount > 1 ? original : (screen, elements);
    }
    /// <summary>Between two notches of the same step: the phone is still left to us, and the same app is in front.</summary>
    private void StillOurs(NativeScreen now, string package)
    {
        // The user's finger since our last one, whatever the pace: a loop leaves no pause in which they would be seen.
        if (now.Idle is { } idle && now.ReadAt.AddSeconds(-idle) > lastInput.AddMilliseconds(Tuning.OwnInputMs))
            throw new NativeSafety.UserActive("The user touched the phone meanwhile: scrolling stopped");
        if (Foreground(now) != package)
            throw new InvalidOperationException("another app came to the front: scrolling stopped");
    }
    /// <summary>Scrolls until an element shows, and says which. Every notch is a gesture of its own: screen read again, user's
    /// touch, emergency stop and guard checked. Fails (✗) at the end of the list, at the limits, or when another app comes.</summary>
    private string ScrollUntil(JsonObject step, Aim aim, NativeScreen screen, List<UiElement> elements, ActRun run)
    {
        var wanted = Str(step, "until").Trim();
        if (NativeSafety.Comparable(wanted).Length == 0 || Regex.IsMatch(wanted, @"^\[\d+\]$"))
            throw new ArgumentException("until needs what to look for: words on it, id:, desc: or /regular expression/ ([N] names what is already on the screen)");
        if (step["accord"] is not null)
            throw new InvalidOperationException("An accord authorizes one scroll only: scroll without until");
        var direction = Direction(step);
        var vertical = direction is "up" or "down";
        var most = Math.Clamp(Num(step, "amount", 30), 1, 50);
        var seconds = Math.Clamp(step["timeout"]?.GetValue<double>() ?? 30, 0, 30);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var shown = "\"" + NativeSafety.Mask(wanted) + "\"";
        var notches = 0;
        // As look shows it: masked fields and codes stay masked.
        static string Label(UiElement e) => e.ClassName.Split('.').Last() + (e.Text.Length > 0 ? e.Text : e.ContentDesc) switch { "" => "", { Length: > 80 } words => $" \"{words[..80]}…\"", var words => $" \"{words}\"" };
        string Way() => $"{notches} notch{(notches == 1 ? "" : "es")} {direction}";
        // The first screen of a batch has not been read on its image yet, if it needs it.
        screen = WithWords(screen);
        elements = Elements(screen);
        try
        {
            // A list that loads its older rows as it goes stands still while they come: its end is two notches in a row that move nothing.
            var dropped = 0;
            for (bool cut = false, still = false, ever = false; ;)
            {
                var found = Sought(wanted, screen, elements, out var behind);
                var list = ListToSearch(step, aim, screen, elements, vertical);
                var area = ScrollArea(list, screen);
                // Half a screen at most, and never more than three quarters of what the list shows: each row stands on two
                // screens, or is seen whole on one.
                var length = vertical ? Math.Min(screen.Height / 2, (area.Bottom - area.Top) * 3 / 4) : Math.Min(screen.Width / 2, (area.Right - area.Left) * 3 / 4);
                string Found() => $"✓ scroll: {shown} found, {Label(found!)}, " + (notches == 0 ? "already on the screen" : "after " + Way());
                // A row cut by the bottom of its list has its middle on the edge, or under Android's own bar: one more notch,
                // half the way to the other edge at most, so that the row never leaves by that one.
                if (found is not null)
                {
                    length = Math.Min(length, (direction == "down" ? found.Top - area.Top : area.Bottom - found.Bottom) / 2);
                    if (cut || !(cut = Cut(found, direction, screen, elements)) || length < ShortestScroll)
                        return Found();
                }
                if (notches >= most || clock.Elapsed.TotalSeconds >= seconds)
                    return found is not null ? Found() : throw new TimeoutException($"{shown} not reached within {(notches >= most ? most + " notches" : seconds.ToString("0.#", CultureInfo.InvariantCulture) + " s")}, end of the list not seen: same step again to continue");
                var (from, to) = ScrollPath(direction, aim, area, length, stay: false);
                run.Sending = true;
                notAPage = behind;
                try
                {
                    ScrollOnce(step, from, to, screen, elements);
                }
                // Not a notch that moved nothing: taken for one, it would tell the end of a list that goes on.
                catch (HiddenDroppedException) when (++dropped <= 3)
                {
                    lastInput = DateTimeOffset.UtcNow;
                    Thread.Sleep(Tuning.SettleNoChangeMs);
                    screen = ReadWords();
                    StillOurs(screen, run.Package);
                    elements = Elements(screen);
                    still = false;
                    continue;
                }
                finally { notAPage = false; }
                run.Sent = true;
                notches++;
                lastInput = DateTimeOffset.UtcNow;
                KeepScreenAwake(screen);
                // What moves elsewhere (a clock, a player) is not the list moving.
                var within = list?.ZPath + "/";
                if (!elements.Any(e => e.IsOcr || e.ZPath.StartsWith(within, StringComparison.Ordinal)))
                    within = "/";
                var before = ScrolledContent(screen, elements, within);
                var next = SettleWords(screen, now => ScrolledContent(now, Elements(now), within) != before);
                var moved = Unread(screen, next) || ListMoved(ScrolledRows(screen, elements, within), ref next, within, vertical);
                run.Sent = false;
                StillOurs(next, run.Package);
                if (!moved)
                {
                    if (found is not null)
                        return Found();
                    if (still || list is null && !ever || most == 1)
                        throw new InvalidOperationException($"{shown} not found: {(ever ? "end of the list" : "nothing moved, already at the end or not a list")} ({direction})");
                    Thread.Sleep(Tuning.SettleNoChangeMs);
                    next = ReadWords();
                    StillOurs(next, run.Package);
                }
                still = !moved;
                ever |= moved;
                (screen, elements) = (next, Elements(next));
            }
        }
        catch (Exception e) when (NativeSafety.Recoverable(e))
        {
            if (notches > 0)
                run.Reports.Add("Scrolled " + Way() + ", then:");
            throw;
        }
    }
    /// <summary>Whether an element is the one that wait or scroll until names: "id:" and "desc:" as in a target, "/pattern/"
    /// or "/pattern/i" in its text or its description. Null for plain words, which each of them compares its own way.</summary>
    private static Func<UiElement, bool>? Named(string wanted)
    {
        if (wanted is "id:" or "desc:")
            throw new ArgumentException($"Nothing after {wanted} no input sent");
        if (wanted.StartsWith("id:", StringComparison.Ordinal))
            return e => SameId(e.ResourceId, wanted[3..]);
        if (wanted.StartsWith("desc:", StringComparison.Ordinal))
            return e => Plain(e.ContentDesc) == Plain(wanted[5..]);
        if (Regex.Match(wanted, "^/(.+)/(i?)$") is not { Success: true } pattern)
            return null;
        try
        {
            var judge = new Regex(pattern.Groups[1].Value, pattern.Groups[2].Length > 0 ? RegexOptions.IgnoreCase : RegexOptions.None, TimeSpan.FromMilliseconds(200));
            bool Says(string shown) => judge.IsMatch(shown) || Plain(shown) is var plain && plain != shown && judge.IsMatch(plain);
            return e => Says(e.Text) || Says(e.ContentDesc);
        }
        catch (ArgumentException e) { throw new ArgumentException("Invalid regular expression, no input sent: " + e.Message, e); }
    }
    /// <summary>A text as it is read and written back: "4:46 PM" and many labels are drawn with non-breaking spaces and direction
    /// marks, which nobody sees in the list nor types in a pattern.</summary>
    internal static string Plain(string text) => Regex.Replace(Regex.Replace(text, @"[\u200B-\u200F\u202A-\u202E\u2060\u2066-\u2069\uFEFF]", ""), @"[\u00A0\u2000-\u200A\u202F\u205F\u3000]", " ");
    /// <summary>What a scroll looks for, once it can be pressed where it stands: what Named reads, else words it holds. An
    /// element of that very name comes first.</summary>
    /// <param name="behind">It is there and cannot be pressed: under a bar that floats over the list (the search of Samsung's
    /// Settings), where one more page would take it away unseen.</param>
    private static UiElement? Sought(string wanted, NativeScreen screen, List<UiElement> elements, out bool behind)
    {
        var words = NativeSafety.Comparable(wanted);
        var named = Named(wanted);
        bool Says(UiElement e, Func<string, bool> judge) => judge(e.Text) || judge(e.ContentDesc);
        bool Matches(UiElement e) => named is not null && !wanted.StartsWith('/') ? named(e)
            // Neither the list itself nor what is being typed (the search field) is what the list holds.
            : !e.Scrollable && !(e.Editable && e.Focused) && (named?.Invoke(e) ?? Says(e, t => NativeSafety.Comparable(t).Contains(words, StringComparison.Ordinal)));
        var keys = Keyboard(screen);
        bool Pressable(UiElement e) => e.Other.Length == 0 && e.Right > e.Left && e.Bottom > e.Top && ClearPoint(e, elements, out _) is { } at && !(keys is { } k && at.X >= k.Left && at.X < k.Right && at.Y >= k.Top && at.Y < k.Bottom);
        var there = elements.Where(Matches).ToList();
        var found = there.Where(Pressable).ToList();
        behind = found.Count == 0 && there.Any(e => e.Other.Length == 0 && e.Right > e.Left && e.Bottom > e.Top);
        return found.FirstOrDefault(e => Says(e, t => NativeSafety.Comparable(t) == words)) ?? found.FirstOrDefault();
    }
    /// <summary>The end of a list still hides part of this element, on the side the scroll brings in.</summary>
    private static bool Cut(UiElement element, string direction, NativeScreen screen, List<UiElement> elements) => ListOf(element, elements) is { } list
        && (direction == "down" ? element.Bottom >= Math.Min(list.Bottom, screen.Height * 95 / 100) && element.Top > list.Top : direction == "up" && element.Top <= list.Top && element.Bottom < list.Bottom);
    /// <summary>What a scroll moves: the rows of the app, or of one list of it, and where they stand.</summary>
    private static List<UiElement> ScrolledRows(NativeScreen view, List<UiElement> elements, string list) => elements.Where(e => list == "/" ? e.PackageName == Foreground(view) : e.IsOcr || e.ZPath.StartsWith(list, StringComparison.Ordinal)).ToList();
    private static string ScrolledContent(NativeScreen view, List<UiElement> elements, string list = "/") => Hash(string.Join('|', ScrolledRows(view, elements, list).Select(e => $"{e.ResourceId}|{e.RawText}|{e.Left}|{e.Top}|{e.Right}|{e.Bottom}")));
    /// <summary>Whether a notch moved the list. Rows in the same places whose words alone changed: a page that took the place
    /// of another, or a list at its end where something ticks (a download, a timer). What ticks changes again while nothing
    /// is sent: "next" is then the last screen read.</summary>
    private bool ListMoved(List<UiElement> before, ref NativeScreen next, string list, bool vertical)
    {
        // Along the way only: words that change take more or less room across it.
        (string, int, int) Place(UiElement e) => vertical ? (e.ResourceId, e.Top, e.Bottom) : (e.ResourceId, e.Left, e.Right);
        static string Words(UiElement e) => e.RawText + "\n" + e.RawDescription;
        bool Slid(List<UiElement> rows) => !rows.Select(Place).SequenceEqual(before.Select(Place));
        var now = ScrolledRows(next, Elements(next), list);
        if (Slid(now))
            return true;
        var changed = Enumerable.Range(0, now.Count).Where(i => Words(now[i]) != Words(before[i])).ToHashSet();
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); changed.Count > 0 && clock.ElapsedMilliseconds < Tuning.TickingMs;)
        {
            NativeSafety.StopGuard();
            Thread.Sleep(Tuning.SettlePollMs);
            next = ReadWords();
            var later = ScrolledRows(next, Elements(next), list);
            if (Slid(later))
                return true;
            changed.RemoveWhere(i => Words(later[i]) != Words(now[i]));
        }
        return changed.Count > 0;
    }
    /// <summary>The screen after a notch, standing still, with its words even when only its image has some.</summary>
    private NativeScreen SettleWords(NativeScreen before, Func<NativeScreen, bool> moved)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        NativeScreen next;
        try
        {
            next = WithWords(SettleAfter(before, moved, more: true));
        }
        catch (ScreenMovingException) { next = ReadWords(); }
        while (next.Image is null && !HasWords(next) && clock.ElapsedMilliseconds < Tuning.SettleMaxMs)
        {
            NativeSafety.StopGuard();
            next = ReadWords();
        }
        return next;
    }
    // Asleep, the phone moves an unseen list by whole pages: this notch must be the finger's own, the phone awake.
    private bool notAPage;
    private static readonly string[] FingerOnly = ["1"];
    /// <summary>A scroll that stops where the finger stops: down, even moves, a hold, a last move on the spot, then up, in one shell.
    /// `input swipe` lifts while still moving, so lists fling on (600 px moved a Settings list ~1,070 px on the Fold;
    /// this moves it ~577, the touch slop aside). Without the last move, some phones take the
    /// speed from before the hold and fling the list anywhere, even back. Falls back to `input swipe` where `input motionevent` is missing.</summary>
    private void SteadySwipe(int x1, int y1, int x2, int y2)
    {
        string P(int x, int y) => x.ToString(CultureInfo.InvariantCulture) + " " + y.ToString(CultureInfo.InvariantCulture);
        var steps = Tuning.SteadyMoves;
        var moves = Enumerable.Range(1, steps).Select(i => "input motionevent MOVE " + P(x1 + (x2 - x1) * i / steps, y1 + (y2 - y1) * i / steps));
        var script = "input motionevent DOWN " + P(x1, y1) + "; " + string.Join("; ", moves) + "; sleep " + (Tuning.SteadyHoldMs / 1000.0).ToString("0.###", CultureInfo.InvariantCulture) + "; input motionevent MOVE " + P(x2, y2) + "; input motionevent UP " + P(x2, y2);
        if (hidden)
        {
            Shell(["input", "scroll", .. new[] { x1, y1, x2, y2 }.Select(n => n.ToString(CultureInfo.InvariantCulture)), .. notAPage ? FingerOnly : []]);
            return;
        }
        string output;
        NativeJournal.Via("adb:motionevent");
        try
        {
            output = Shell("sh", "-c", script);
        }
        catch (Exception e) when (e is IOException or TimeoutException or InvalidOperationException)
        {
            // Never leave a finger down on the screen.
            try
            {
                Shell("input", "motionevent", "UP", x2.ToString(CultureInfo.InvariantCulture), y2.ToString(CultureInfo.InvariantCulture));
            }
            // Reported with the original failure; a finger that may still be down is written to the engine log.
            catch (Exception up) when (up is IOException or TimeoutException or InvalidOperationException) { NativeJournal.Engine("scroll: finger lift after a failed move not confirmed", up); }
            throw;
        }
        if (Regex.IsMatch(output, @"(?i)error|unknown|usage"))
        {
            NativeJournal.Via("adb:input");
            Shell("input", "swipe", x1.ToString(CultureInfo.InvariantCulture), y1.ToString(CultureInfo.InvariantCulture), x2.ToString(CultureInfo.InvariantCulture), y2.ToString(CultureInfo.InvariantCulture), "350");
        }
    }
    /// <summary>The app in front is the phone's home screen.</summary>
    private bool OnHome(NativeScreen screen)
    {
        var front = Foreground(screen);
        return front.Length > 0 && Regex.IsMatch(Shell("cmd", "package", "resolve-activity", "--brief", "-a", "android.intent.action.MAIN", "-c", "android.intent.category.HOME"), @"(?m)^\s*" + Regex.Escape(front) + "/");
    }
    /// <summary>Held, moved, dropped, like a finger that looks where it goes. Lifting an icon makes the home screen shrink, and a
    /// drop aimed at the old place of another one pushed it aside instead of making a folder (Pixel launcher, 27/12/2026). So the
    /// target is found again once the icon is lifted, by the words of the screen before and after. Falls back to
    /// `input draganddrop` where `input motionevent` is missing. Elsewhere nothing makes room: that gesture stays as it was.</summary>
    private void HomeDrag(Aim aim, NativeScreen screen)
    {
        var before = WordsShown();
        // Judged on the screen read just before: a call, a dialog or another app may have come while the words were read. A clock
        // or a widget that ticks elsewhere on the page changes nothing.
        var now = Read(ocr: false);
        var (was, stands) = (ScreenParser.ParseXml(screen.Xml, screen.Over), ScreenParser.ParseXml(now.Xml, now.Over));
        if (now.Over != screen.Over || now.Width != screen.Width || now.Height != screen.Height || Foreground(now) != Foreground(screen) || !Packages(now).ToHashSet().SetEquals(Packages(screen))
            || !Same(aim.X, aim.Y) || !Same(aim.EndX, aim.EndY))
            throw new InvalidOperationException("The screen changed before the drag: nothing sent; look again");
        bool Same(int atX, int atY) => AtPoint(was, atX, atY) is var a && AtPoint(stands, atX, atY) is var b
            && (a?.ClassName, a?.PackageName, a?.ResourceId, a?.RawText, a?.RawDescription, a?.Left, a?.Top, a?.Right, a?.Bottom) == (b?.ClassName, b?.PackageName, b?.ResourceId, b?.RawText, b?.RawDescription, b?.Left, b?.Top, b?.Right, b?.Bottom);
        // Far enough for the app to take it as a drag and make room: a shorter move only leaves the item's menu open.
        var slop = Math.Max(24, Math.Min(screen.Width, screen.Height) / 8);
        var (dx, dy) = (aim.EndX - aim.X, aim.EndY - aim.Y);
        var part = Math.Min(1, slop / Math.Max(1, Math.Sqrt((double)dx * dx + (double)dy * dy)));
        var (x, y) = (aim.X + (int)(dx * part), aim.Y + (int)(dy * part));
        NativeJournal.Via("adb:motionevent");
        // CANCEL puts the icon back without dropping it; UP is for the phones that do not know it.
        var letGo = $"input motionevent CANCEL {Point(aim.X, aim.Y)}; input motionevent UP {Point(aim.X, aim.Y)}";
        // The phone itself lets go if nothing comes any more (link lost, server ended): one guard for each half of the gesture,
        // started before it and ended by its name, which the shell that starts it only holds as $n. setsid: a plain background
        // subshell would keep the link busy until its end. kill -9: a shell that waits for its sleep puts the others off, and
        // `pkill -9` of Android's toybox ends itself.
        var name = Guid.NewGuid().ToString("N")[..8];
        string Watch(string half, int seconds) => $"n={name}-{half}; setsid sh -c \"sleep {seconds}; {letGo}; : nexus-held-$n\" </dev/null >/dev/null 2>&1 & ";
        string End(string half) => $"kill -9 $(pgrep -f \"nexus-hel[d]-{name}{half}\") 2>/dev/null";
        var held = true;
        try
        {
            // Back over its own place once the drag has begun: while the screen is read, an icon left near its neighbour pushes it
            // aside (One UI, 27/12/2026).
            var output = Shell("sh", "-c", Watch("a", Tuning.DragReleaseSeconds) + $"input motionevent DOWN {Point(aim.X, aim.Y)} 2>&1; {Pause(Tuning.DragLiftMs)}; "
                + $"input motionevent MOVE {Point((aim.X + x) / 2, (aim.Y + y) / 2)}; input motionevent MOVE {Point(x, y)}; input motionevent MOVE {Point(aim.X, aim.Y)}");
            if (Regex.IsMatch(output, @"(?i)error|unknown|usage"))
            {
                held = false;
                NativeJournal.Via("adb:input");
                Shell("sh", "-c", End("") + $"; input draganddrop {Point(aim.X, aim.Y)} {Point(aim.EndX, aim.EndY)} 1600");
                return;
            }
            var (endX, endY) = (aim.EndX, aim.EndY);
            if (before.Count > 0)
            {
                Thread.Sleep(Tuning.DragSettleMs);
                NativeSafety.StopGuard();
                (endX, endY) = DragShift.Follow(before, WordsShown(), aim.X, aim.Y, endX, endY, screen.Width, screen.Height);
            }
            NativeSafety.StopGuard();
            // Straight onto the target, then still for a moment: near the edge of another icon, One UI already moves that one aside.
            // Too late, the phone has already let go: a finger must not move without being down.
            var moved = Shell("sh", "-c", Watch("b", 2 * Tuning.DragReleaseSeconds) + $"{End("-a")} || {{ {End("-b")}; echo let-go; exit; }}; "
                + $"input motionevent MOVE {Point(endX, endY)}; {Pause(Tuning.DragHoldMs)}; input motionevent MOVE {Point(endX, endY)}; input motionevent UP {Point(endX, endY)}; {End("-b")}");
            held = false;
            if (moved.Contains("let-go", StringComparison.Ordinal))
                throw new InvalidOperationException("The phone answered too slowly: the icon was let go where it was; look again");
        }
        finally
        {
            if (held)
                LetGo(End("") + "; " + letGo);
        }
    }
    /// <summary>Never leave a finger down on the screen: this last command goes out even after the emergency stop or a cancelled call.</summary>
    private void LetGo(string command)
    {
        var cancellation = NativeSafety.Cancellation.Value;
        try
        {
            NativeSafety.Cancellation.Value = CancellationToken.None;
            adb.Shell("sh -c " + NativeSafety.Quote(command), 5000);
        }
        catch (Exception e) when (e is IOException or TimeoutException or InvalidOperationException or OperationCanceledException)
        {
            NativeJournal.Engine("drag: finger lift after a failed move not confirmed", e);
        }
        finally
        {
            NativeSafety.Cancellation.Value = cancellation;
        }
    }
    private static string Point(int x, int y) => x.ToString(CultureInfo.InvariantCulture) + " " + y.ToString(CultureInfo.InvariantCulture);
    private static string Pause(int ms) => "sleep " + (ms / 1000.0).ToString("0.###", CultureInfo.InvariantCulture);
    /// <summary>The words of the screen where they are drawn, to see what moved; none when it cannot be read. Never reported.</summary>
    private List<OcrLine> WordsShown()
    {
        try
        {
            return Read(image: true, ocr: false).Image is { } image ? WordsOf(image) : [];
        }
        catch (Exception e) when (e is IOException or System.Runtime.InteropServices.COMException)
        {
            return [];
        }
    }
    private void Zoom(JsonObject step, Aim aim, NativeScreen screen, List<UiElement> elements)
    {
        var direction = Str(step, "direction", "in");
        if (direction is not ("in" or "out"))
            throw new ArgumentException("zoom requires in/out");
        var geometry = ScrcpyChannel.ZoomGeometry(aim.X, aim.Y, screen.Width, screen.Height, direction == "in", Num(step, "amount", 1));
        var protectedApp = AndroidPolicy.IsProtectedPackage(Foreground(screen));
        foreach (var point in new[] { geometry.First, geometry.Second })
        {
            foreach (var under in elements.Where(e => point.X >= e.Left && point.X < e.Right && point.Y >= e.Top && point.Y < e.Bottom))
            {
                var label = under.RawText + " " + under.RawDescription;
                var context = string.Join('\n', JudgedOn(elements, under).Select(e => e.RawText));
                if (NativeSafety.Risky(under.RawText) || NativeSafety.Risky(under.RawDescription) || NativeSafety.Risky(label) || NativeSafety.ContextRisk(label, context) || under.Clickable && (protectedApp || AndroidPolicy.IsProtectedPackage(under.PackageName) || OnProtectedPage(screen, under)))
                    throw new InvalidOperationException("A zoom finger would land on an action button; aim at the content away from buttons");
            }
        }
        if (hidden)
        {
            Shell(["input", "pinch", .. new[] { aim.X, aim.Y, geometry.From, geometry.To, geometry.Horizontal ? 1 : 0 }.Select(n => n.ToString(CultureInfo.InvariantCulture))]);
            return;
        }
        using var channel = control();
        NativeJournal.Via("scrcpy");
        channel.Zoom(aim.X, aim.Y, screen.Width, screen.Height, direction == "in", Num(step, "amount", 1));
    }
    /// <summary>Ctrl+A in a field: proved by the selection alone.</summary>
    private static bool SelectsAll(JsonObject step, string action, Aim aim) => action == "key" && aim.Element is { Editable: true } && Keys(Str(step, "keys").ToLowerInvariant()).SequenceEqual(SelectAllKeys);
    private static bool Verified(JsonObject step, string action, Aim aim, NativeScreen screen, List<UiElement> elements, NativeScreen after, List<UiElement> afterElements, bool sliding = false)
    {
        var same = aim.Element is null ? null : action is "type" or "clear" ? FollowField(aim.Element, afterElements) : FollowTarget(aim.Element, afterElements);
        // An empty tree in place of a readable one is an app redrawing: it proves nothing, except that another app came.
        if (Unread(screen, after))
            return action is not ("type" or "clear" or "scroll") && !SelectsAll(step, action, aim) && Foreground(after).Length > 0 && Foreground(after) != Foreground(screen);
        // What was asked of a cleared field is that it is empty, which it may already have been.
        if (action == "clear")
            return same is { Focused: true, Editable: true, RawText.Length: 0 };
        if (action == "type")
            return same is { Focused: true, Editable: true } && same.RawText != aim.Element!.RawText && same.RawText.Contains(Str(step, "text"), StringComparison.Ordinal);
        // A selection changes nothing else on the screen; what was asked is that all of it is selected, which it may already be.
        // In a field, nothing else proves it: a suggestion that shows meanwhile let the next text be added instead of replacing.
        if (action == "key" && (same ?? aim.Element) is { } held && Keys(Str(step, "keys").ToLowerInvariant()).SequenceEqual(SelectAllKeys))
        {
            if (same is { Focused: true, AllSelected: true })
                return true;
            if (held.Editable || SelectsAll(step, action, aim))
                return same is { Focused: true, RawText.Length: 0 };
        }
        if (action == "scroll")
            return ScrolledContent(after, afterElements) != ScrolledContent(screen, elements);
        if (Foreground(after).Length > 0 && Foreground(after) != Foreground(screen))
            return true;
        // A swipe or a pinch over a player or a stopwatch: what only counts is not its effect, unless the finger moved the
        // slider or the wheel that shows it.
        var counting = action is "swipe" or "zoom" && !elements.Any(e => aim.X >= e.Left && aim.X < e.Right && aim.Y >= e.Top && aim.Y < e.Bottom && Regex.IsMatch(e.ClassName + " " + e.ResourceId, @"(?i)seekbar|slider|picker|wheel|spinner"));
        static bool Counter(string text) => text.Trim().Length > 0 && Regex.IsMatch(text, @"^[\d\s:.,%/()-]*$");
        if (same is not null && (!counting && same.State != aim.Element!.State || same.Checked != aim.Element!.Checked || same.Enabled != aim.Element.Enabled || Said(same.RawText) != Said(aim.Element.RawText) || same.Focused != aim.Element.Focused))
            return true;
        // A menu, dialog or new page opening in the same app is an effect too: the app's own elements changed.
        string Said(string text) => counting && Counter(text) ? "" : text;
        // A page that had just come, was still sliding in when it was pressed, and has only finished since: the finger met something
        // else, or nothing. The keyboard, too, pushes a page: that one is the effect.
        var slid = sliding && Keyboard(after) is null == Keyboard(screen) is null && action is "tap" or "long_press" or "double_tap" && aim.Element is { } aimed && (same ?? afterElements.FirstOrDefault(e => SameNode(e, aimed))) is { } there && (there.Left, there.Top) != (aimed.Left, aimed.Top);
        string Place(UiElement e) => slid ? "" : $"{e.Left},{e.Top},{e.Right},{e.Bottom}";
        string AppView(NativeScreen view, List<UiElement> list) => string.Join('|', list.Where(e => e.PackageName == Foreground(view) && !(counting && Counter(e.RawText))).Select(e => $"{e.ResourceId}|{e.ClassName}|{Said(e.RawText)}|{Said(e.RawDescription)}|{Place(e)}|{e.Checked}|{e.Selected}|{e.Enabled}|{Said(e.State)}"));
        // A notification or another app over this one: its own window changed or went. Not its place, nor its clock: a banner
        // slides in and counts by itself.
        if (aim.Element is { Other.Length: > 0 } pressed)
        {
            static string WindowView(IEnumerable<UiElement> window) => string.Join('|', window.Where(e => !Counter(e.RawText)).Select(e => $"{e.ResourceId}|{e.ClassName}|{e.RawText}|{e.RawDescription}|{e.Checked}|{e.Selected}|{e.Enabled}|{e.State}"));
            var before = WindowView(elements.Where(e => e.Window == pressed.Window));
            return action is "tap" or "long_press" or "double_tap" or "drag" or "swipe" && !afterElements.Where(e => e.Window > 0).GroupBy(e => e.Window).Any(w => WindowView(w) == before);
        }
        return action is "tap" or "long_press" or "double_tap" or "key" or "drag" or "swipe" or "zoom" && AppView(after, afterElements) != AppView(screen, elements);
    }
    private void SaveRoutine(string name, string package, ActRun run)
    {
        if (run.UnstableTarget)
        {
            run.Reports.Add("Routine not saved: a target has no id, text or description to find it again (a masked one is never kept), or is a point inside a slider or a large area");
            return;
        }
        foreach (var saved in run.SavedSteps.OfType<JsonObject>())
        {
            saved.Remove("confirm");
            saved.Remove("accord");
        }
        try
        {
            File.WriteAllText(RoutinePath(name), new JsonObject { ["package"] = package, ["saved"] = DateTimeOffset.Now.ToString("O"), ["steps"] = run.SavedSteps }.ToJsonString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The gestures went through: said above, never lost to a file.
            NativeJournal.Engine("routine not saved", e);
            run.Reports.Add("Routine not saved (" + e.GetType().Name + "): the steps above were done, do not repeat them");
            return;
        }
        run.Reports.Add("Routine saved using stable targets; no authorizations stored");
    }
    private JsonObject ForgetRoutine(string name)
    {
        var path = RoutinePath(name);
        if (!File.Exists(path))
            throw new ArgumentException("No routine named " + name);
        File.Delete(path);
        return Text("Routine forgotten: " + name);
    }
    /// <summary>Names of the routines recorded in this app, for the look header.</summary>
    private List<string> Routines(string package)
    {
        var names = new List<string>();
        if (package.Length == 0)
            return names;
        foreach (var file in Directory.EnumerateFiles(stateRoot, "routine-*.json").Order(StringComparer.Ordinal))
            try
            {
                if (JsonNode.Parse(File.ReadAllText(file)) is JsonObject saved && Str(saved, "package") == package)
                    names.Add(Path.GetFileNameWithoutExtension(file)["routine-".Length..]);
            }
            // One damaged routine file never fails a look; replaying it says what is wrong.
            catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { NativeJournal.Engine("routine unreadable, not listed", e); }
        return names;
    }
    // The id of a line read on the image is only its rank. A text such as "3,50", "[2]" or "id:..." would be replayed as a point,
    // a rank or an id. A masked text is never written to a file, and would not be found again.
    /// <summary>The id when it names this element alone (every row of a list often shares one), else its text, else its description, each
    /// under the same condition; nothing when none does.</summary>
    private static string StableTarget(UiElement element, List<UiElement> elements, string gesture)
    {
        // As Resolve tells them apart: a button and the label inside it are one, a window of another app does not count.
        bool Alone(Func<UiElement, bool> says)
        {
            var matches = elements.Where(says).ToList();
            if (matches.Any(e => e.Other.Length == 0))
                matches.RemoveAll(e => e.Other.Length > 0);
            return (matches.Count == 1 ? matches[0] : OneBranch(matches, gesture) ?? OnePlace(matches)) is { } one && (ReferenceEquals(one, element) || SameNode(one, element) && SamePlace(one, element));
        }
        if (element.ResourceId.Length > 0 && !element.IsOcr && Alone(e => e.ResourceId == element.ResourceId))
            return "id:" + element.ResourceId;
        var words = NativeSafety.Comparable(element.RawText);
        if (!string.IsNullOrWhiteSpace(element.RawText) && element.Text == element.RawText && !IsPoint(element.RawText) && !Regex.IsMatch(element.RawText, @"^(?:\[\d+\]$|id:|desc:)")
            && Alone(e => words.Length > 0 ? NativeSafety.Comparable(e.Text) == words || NativeSafety.Comparable(e.ContentDesc) == words : e.RawText.Trim() == element.RawText.Trim()))
            return element.RawText;
        return !string.IsNullOrWhiteSpace(element.RawDescription) && element.ContentDesc == element.RawDescription && Alone(e => Plain(e.RawDescription) == Plain(element.RawDescription)) ? "desc:" + element.RawDescription : "";
    }
    /// <summary>The window the last gesture was judged on. A page may start to come right after: a ripple under the finger was read as the
    /// effect (Fold, 31/12/2026: 3 readings out of 9 then fell in the middle of the slide). Null: nothing to compare with.</summary>
    private string? judgedWindow;
    /// <summary>The screen once a window that came since the last gesture was judged stands still; as given when none did.</summary>
    private NativeScreen Arrived(NativeScreen screen)
    {
        if (hidden || OnImage || judgedWindow is null || FocusedWindow(screen) == judgedWindow)
            return screen;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (long still = 0; clock.ElapsedMilliseconds < Tuning.SettleArrivedMs;)
        {
            NativeSafety.StopGuard();
            Thread.Sleep(Tuning.SettlePollMs);
            var next = Read(ocr: false);
            if (next.Xml != screen.Xml)
                still = clock.ElapsedMilliseconds;
            screen = next;
            if (FocusedWindow(next).Length > 0 && Placed(next) && clock.ElapsedMilliseconds - still >= (FillsWidth(next) ? Tuning.SettleWindowMs : Tuning.SettleSlideMs))
                break;
        }
        judgedWindow = FocusedWindow(screen);
        windowCame = (judgedWindow, DateTimeOffset.UtcNow);
        return screen;
    }
    /// <summary>The last window that took the focus after a gesture, and when.</summary>
    private (string Window, DateTimeOffset At) windowCame = ("", default);
    // After a gesture the app answers within a few frames (dialog, new screen, typed text): read until its effect shows,
    // not merely until something moved (a spinner, a focus ring, the clock came first and the gesture passed for "~").
    // A screen that shows no effect is returned after 600 ms; one that comes back empty is given 1.5 s to redraw.
    /// <param name="patience">How long a screen that has not changed is given to change, in milliseconds.</param>
    private NativeScreen SettleAfter(NativeScreen before, Func<NativeScreen, bool> done, bool more, int patience = 0)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        string? seen = null;
        long since = 0, still = 0;
        var window = FocusedWindow(before);
        while (true)
        {
            // After words read on an image, the tree alone says whether this screen is of that kind too.
            var current = Read(ocr: !ImageSeen);
            if (FocusedWindow(current) is { Length: > 0 } focused && focused != window)
            {
                // It may come after another effect: its own slide starts now.
                window = focused;
                windowCame = (focused, DateTimeOffset.UtcNow);
                seen = null;
            }
            if (OnImage)
            {
                // The tree cannot say when it is done, and one image is enough for the verdict.
                var empty = Unread(before, current);
                if (!empty && current.Xml != before.Xml || clock.ElapsedMilliseconds >= (empty ? Tuning.SettleMaxMs : Tuning.SettleNoChangeMs))
                    return Read();
                seen = null;
            }
            else if (done(current) && Placed(current))
            {
                if (seen is null)
                    (since, still) = (clock.ElapsedMilliseconds, clock.ElapsedMilliseconds);
                else if (current.Xml != seen)
                    still = clock.ElapsedMilliseconds;
                // The next step aims at this screen: it must also stand still, or its target slides away. A window that has just come
                // must in any case: its places are told to the agent, who may press them. Its tree can come before its name.
                var narrow = !FillsWidth(current);
                var came = hidden || FocusedWindow(current) == FocusedWindow(before) && !(narrow && FillsWidth(before)) ? 0 : narrow ? Tuning.SettleSlideMs : Tuning.SettleWindowMs;
                if (!more && !hidden && came == 0 && !Tuning.SettleTwoReads || current.Xml == seen && clock.ElapsedMilliseconds - still >= came
                    || clock.ElapsedMilliseconds - since >= (came == 0 ? Tuning.SettleNextMs : Tuning.SettleArrivedMs))
                    return current;
                seen = current.Xml;
            }
            else
            {
                seen = null;
                if (!Unread(before, current) && Placed(current) && clock.ElapsedMilliseconds >= Math.Max(patience, Tuning.SettleNoChangeMs) || clock.ElapsedMilliseconds >= Math.Max(patience, Tuning.SettleMaxMs))
                    return current;
            }
            NativeSafety.StopGuard();
            Thread.Sleep(Tuning.SettlePollMs);
        }
    }
    // Toasts shown during the gestures ("Copied", "Saved", "Network error"), read by the phone helper's accessibility link.
    // Never decisive: an unavailable helper only leaves them out.
    private long ToastMark()
    {
        try
        {
            return (query.ToastsRead ?? query.Toasts(0)).Select(t => long.TryParse(t.GetValueOrDefault("seq"), out var n) ? n : 0).DefaultIfEmpty(0).Max();
        }
        catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or AggregateException or NotSupportedException) { return -1; }
    }
    /// <param name="fresh">The screen was read again after the gestures: its toasts are the ones to tell.</param>
    private List<(string Package, string Text)> ToastsSince(long? first, bool fresh)
    {
        if (first is not (>= 0 and var mark))
            return [];
        List<Dictionary<string, string>> rows;
        try
        {
            rows = fresh && query.ToastsRead is { } read ? [.. read.Where(t => long.TryParse(t.GetValueOrDefault("seq"), out var n) && n > mark)] : query.Toasts(mark);
        }
        catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or AggregateException or NotSupportedException) { return []; }
        return rows.Select(r => (Package: r.GetValueOrDefault("package") ?? "", Raw: r.GetValueOrDefault("text") ?? "")).Where(r => !AndroidPolicy.IsProtectedPackage(r.Package) && r.Raw.Trim().Length > 0)
            .Select(r =>
            {
                var text = NativeSafety.MaskCodes(NativeSafety.Mask(r.Raw), NativeSafety.HasCodeKeyword(r.Raw), references: NativeSafety.References([r.Raw])).Replace('\n', ' ').Replace('\r', ' ');
                return (r.Package.Length > 0 ? r.Package : "?", text.Length > 200 ? text[..200] : text);
            }).Distinct().ToList();
    }
    private string RoutinePath(string name)
    {
        if (!Regex.IsMatch(name, @"^[\w-]{1,80}\z"))
            throw new ArgumentException("Invalid routine name");
        return Path.Join(stateRoot, "routine-" + name + ".json");
    }
    private static readonly HashSet<string> NavigationKeyCodes = ["3", "4", "19", "20", "21", "22", "24", "25", "61", "82", "111", "187", "224"];
    private void PasteText(string text, UiElement field)
    {
        // Unseen, the field is written without the user's clipboard whenever it lets itself be.
        if (hidden && TypeHidden(text, field))
            return;
        if (hidden)
            WaitForClipboard();
        using var clip = control();
        var kept = clip.Keep();
        if (hidden && kept.Linked)
            throw new InvalidOperationException("This field only takes a paste, and the user has an image or a file in the clipboard that could not be put back: nothing typed");
        // An image or a file the user copied cannot be put back by anyone but its app: text the key events can write
        // goes without the clipboard. "%" is left out, since `input text` reads "%s" as a space.
        if (kept.Linked && text.Length <= 1000 && text.All(c => c is >= ' ' and <= '~' and not '%'))
        {
            NativeJournal.Via("adb:input");
            Shell("input", "text", text.Replace(" ", "%s", StringComparison.Ordinal));
            return;
        }
        // Accents and emoji: written in the field itself by the helper; the clipboard only when the field refuses that.
        if (kept.Linked)
        {
            NativeSafety.StopGuard();
            NativeJournal.Via("helper:type");
            try
            {
                if (query.Type(field.PackageName, field.RawText, text))
                    return;
            }
            // Not answered, or not in time: it may have been written, so it is not typed a second time.
            catch (Exception e) when (e is IOException or TimeoutException)
            {
                throw new NativeSafety.LinkLost("Typing interrupted; effect unknown, observe before any new decision. " + e.Message, e);
            }
            NativeJournal.Via("helper:paste");
        }
        try
        {
            NativeSafety.StopGuard();
            clip.Set(text, !hidden);
            if (hidden)
                Shell("input", "keyevent", "279");
            Thread.Sleep(300);
        }
        catch (Exception e) when (e is IOException or TimeoutException || e is InvalidOperationException && AdbClient.LinkLost(e.Message))
        {
            NativeSafety.Cancellation.Value.ThrowIfCancellationRequested();
            throw new NativeSafety.LinkLost("Paste interrupted; effect unknown, observe before any new decision. " + e.Message, e);
        }
        finally
        {
            try
            {
                // Unseen, the user may have copied something meanwhile: theirs stays.
                if (!hidden || clip.Get() == text)
                    clip.Restore(kept);
            }
            catch (Exception e) when (e is IOException or TimeoutException or InvalidOperationException)
            {
                presenceWarning += kept.PlainText ? " The clipboard could not be restored after typing; do not repeat the paste." : " What the user had copied (an image, a file or styled text) is no longer in the clipboard: Android refused to take it back; tell them. Do not repeat the paste.";
            }
        }
    }
    private static readonly HashSet<string> SafeKeyCodes = [.. NavigationKeyCodes, "67", "112", "84", "92", "93", "122", "123"];
    private static readonly string[] SelectAllKeys = ["113", "29"];
    private static bool SafeKeys(List<string> codes) => codes.SequenceEqual(SelectAllKeys) || codes.Count == 1 && SafeKeyCodes.Contains(codes[0]);
    private static string NavigationGesture(List<string> codes) => codes.Count == 1 ? codes[0] switch { "3" => "home", "4" => "back", "187" => "recent", "19" => "up", "20" => "down", "21" => "left", "22" => "right", "61" => "tab", "111" => "escape", _ => "tab" } : "tab";
    private void GuardKeys(NativeScreen screen, List<UiElement> elements, List<string> codes)
    {
        if (codes.All(NavigationKeyCodes.Contains))
            return;
        elements = JudgedOn(elements);
        if (elements.Count == 0)
            throw new InvalidOperationException("Active field unreadable: only navigation keys permitted; no key sent");
        if (elements.Any(e => e.Focused && e.IsPassword))
            throw new NativeSafety.GuardRefusal("Password field: only navigation keys permitted; no key sent", "password_field");
        if (!SafeKeys(codes) && (AndroidPolicy.IsProtectedPackage(Foreground(screen)) || elements.Any(e => e.Focused && AndroidPolicy.IsProtectedPackage(e.PackageName))))
            throw new NativeSafety.GuardRefusal("Validation keys in protected apps are always refused, including with confirm and accord", "protected_app");
        if (!SafeKeys(codes) && KeyOnProtectedPage(screen, elements))
            throw new NativeSafety.GuardRefusal("Validation keys on a protected site are always refused, including with confirm and accord; the browser's address bar stays usable", "protected_site");
    }
    private static List<string> Keys(string keys)
    {
        var aliases = new Dictionary<string, string> { ["back"] = "4", ["retour"] = "4", ["home"] = "3", ["accueil"] = "3", ["recent"] = "187", ["recents"] = "187", ["app_switch"] = "187", ["enter"] = "66", ["entrée"] = "66", ["return"] = "66", ["delete"] = "67", ["backspace"] = "67", ["del"] = "112", ["forward_del"] = "112", ["tab"] = "61", ["left"] = "21", ["dpad_left"] = "21", ["right"] = "22", ["dpad_right"] = "22", ["up"] = "19", ["dpad_up"] = "19", ["down"] = "20", ["dpad_down"] = "20", ["escape"] = "111", ["esc"] = "111", ["space"] = "62", ["ctrl"] = "113", ["ctrl_left"] = "113", ["control"] = "113", ["shift"] = "59", ["alt"] = "57", ["a"] = "29", ["volume_up"] = "24", ["volume_down"] = "25", ["wakeup"] = "224", ["menu"] = "82", ["search"] = "84", ["pageup"] = "92", ["pagedown"] = "93", ["move_home"] = "122", ["move_end"] = "123" };
        var parts = keys.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            throw new ArgumentException("keys required");
        var codes = new List<string>();
        foreach (var part in parts)
        {
            var bare = part.StartsWith("keycode_", StringComparison.Ordinal) ? part[8..] : part;
            if (aliases.TryGetValue(bare, out var code))
                codes.Add(code);
            else if (Regex.IsMatch(part, @"^keycode_[a-z0-9_]+$"))
                codes.Add(part.ToUpperInvariant());
            else
                throw new ArgumentException("Unknown key: " + part + (part.Length == 1 ? " (to write text, use type)" : ""));
        }
        if (codes.Count > 1 && codes.Take(codes.Count - 1).Any(c => c is not ("113" or "59" or "57")))
            throw new ArgumentException("Only one non-modifier key per step; put successive keys in separate steps");
        return codes;
    }
}
