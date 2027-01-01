using System.Globalization;
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NexusAndroid;

public interface IVideoRecorder : IDisposable
{
    bool HasExited { get; }
    int? ExitCode => null; string Error => ""; bool WaitForExit(int milliseconds); Task WaitForExitAsync(CancellationToken cancellation); void Kill(bool children);
}
public sealed class AdbVideoRecorder : IVideoRecorder
{
    private readonly Process process;
    private readonly Task<string> error;
    private readonly Task<string> output;
    public AdbVideoRecorder(AdbClient adb, string remote, int seconds, int width, int height)
    {
        var shortSide = Math.Min(720, Math.Min(width, height));
        if (shortSide <= 0)
            throw new IOException("Unknown screen geometry; no video started");
        var longSide = (int)Math.Round((double)Math.Max(width, height) * shortSide / Math.Min(width, height) / 16) * 16;
        shortSide = shortSide / 16 * 16;
        var size = width <= height ? $"{shortSide}x{longSide}" : $"{longSide}x{shortSide}";
        var display = adb.CaptureDisplayId();
        process = adb.StartShell("screenrecord --size " + size + " --bit-rate 4000000 --time-limit " + seconds + (display is null ? "" : " --display-id " + display) + " " + remote);
        output = process.StandardOutput.ReadToEndAsync();
        error = process.StandardError.ReadToEndAsync();
    }

    public bool HasExited => process.HasExited;

    public int? ExitCode => process.HasExited ? process.ExitCode : null;

    public string Error => string.Join('\n', new[]
    {
        error.IsCompletedSuccessfully ? error.Result : "",
        output.IsCompletedSuccessfully ? output.Result : "",
    }.Where(value => value.Length > 0));

    public bool WaitForExit(int milliseconds) => process.WaitForExit(milliseconds);

    public Task WaitForExitAsync(CancellationToken cancellation) => process.WaitForExitAsync(cancellation);

    public void Kill(bool children) => process.Kill(children);

    public void Dispose() => process.Dispose();
}
public sealed partial class NativeEngine
{
    /// <summary>Longest video. A forgotten one ends by itself, and takes 900 MB at most (4 Mbit/s).</summary>
    internal const int VideoMaxSeconds = 1800;
    /// <summary>Longest video of Android 13 and earlier, whose screenrecord refuses more; the default of start; and the most
    /// action=record waits for, since the client waits too.</summary>
    internal const int VideoPlainSeconds = 180;
    /// <summary>Longest time the foreground may go unread while a video records: past it, the video is discarded.</summary>
    private const int VideoBlindMs = 5000;
    /// <summary>A copy to the PC that receives nothing for this long is given up; the video stays on the phone.</summary>
    internal TimeSpan CopyStall { get; set; } = TimeSpan.FromSeconds(30);
    /// <summary>Attempts to stop and erase a refused video on the phone, 2 s apart, even once its time is over.</summary>
    private const int VideoEraseAttempts = 15;
    /// <summary>Times the videos, replaced in tests. Only its timestamps, which ignore a change of the PC's time and go on
    /// while the PC sleeps (QueryPerformanceCounter; Environment.TickCount64 no longer does).</summary>
    internal TimeProvider Clock { get; set; } = TimeProvider.System;
    /// <summary>Why a video is never delivered. <paramref name="Reason"/>, from the closed list below, goes to engine.log;
    /// <paramref name="Told"/>, which may name the app, to the agent.</summary>
    private sealed record VideoRefusal(string Reason, string Told)
    {
        public static VideoRefusal Protected(string shown) => new("protected app or site", "a protected app or site appeared: " + shown);
        public static readonly VideoRefusal Unreadable = new("apps unreadable", "the apps on the screen could not be read");
        public static readonly VideoRefusal Unwatched = new("unwatched", "nobody checked the screen for more than 5 s (PC asleep, or a read that took too long)");
        public static readonly VideoRefusal LinkLost = new("link lost", "the link to the phone was lost for more than 5 s, and what it showed meanwhile is unknown");
        public static readonly VideoRefusal StopUnanswered = new("link lost", "the phone did not answer the stop (link lost), so what it showed until its end is unknown");
        public static readonly VideoRefusal StoppedLate = new("stopped too late", "the stop reached the phone too late, more than 5 s after the last check of the screen");
        public static readonly VideoRefusal RecorderFailed = new("recorder failed", "screenrecord failed at its start");
        public static readonly VideoRefusal Abandoned = new("abandoned by its client", "its client left or cancelled");
    }
    /// <summary>Whose video it is, when it ends by itself at the latest, and when it started (<see cref="Clock"/>).</summary>
    private sealed class VideoHold(string owner, DateTimeOffset ends, long started)
    {
        /// <summary>Up to when nothing protected is known to have shown: the start of the last good read of the foreground,
        /// since the phone may have answered it from its very beginning. Written by the watch, read by the stop once the watch
        /// has ended.</summary>
        public long Seen = started;
        public string Owner => owner;
        public DateTimeOffset Ends => ends;
        /// <summary>Never delivered: something protected showed, or may have shown unseen.</summary>
        public bool Refused => Refusal is not null;
        private VideoRefusal? refusal;
        public VideoRefusal? Refusal => Volatile.Read(ref refusal);
        /// <summary>The first reason is the one kept.</summary>
        public void Refuse(VideoRefusal why)
        {
            if (Interlocked.CompareExchange(ref refusal, why, null) is null)
                NativeJournal.Engine("video discarded: " + why.Reason);
        }
        /// <summary>A refused video is stopped on the phone and erased from it. One attempt at a time: under this object's lock.</summary>
        public volatile bool Erased;
        /// <summary>The phone itself said that its recorder runs no more.</summary>
        public volatile bool Ended;
        /// <summary>Its record is about to collect it: nobody else does.</summary>
        public volatile bool Awaited;
        /// <summary>Too long to copy while another call waits: left to its own client.</summary>
        public bool TooLong;
    }
    // Read without the engine's lock by the HTTP server, which must not wait for a call in progress.
    private volatile VideoHold? videoHold;
    /// <summary>When the video of this session (of any session: null) ends by itself at the latest; the distant past without one.</summary>
    internal DateTimeOffset VideoEnds(string? session) => videoHold is { } hold && (session is null || hold.Owner == session) ? hold.Ends : DateTimeOffset.MinValue;
    private IVideoRecorder? video;
    private string videoRemote = "", videoTarget = "";
    // Ends the foreground watch of the current recording (StopVideo): a signal, so the engine owns nothing disposable.
    private TaskCompletionSource? videoStop;
    private Task? videoMonitoring;
    // Phone the video records: null and "" for the registered phone. No call targets another phone until it is
    // stopped, and the stop goes to it.
    private AdbClient.PhoneEntry? videoPhone, callTarget;
    private string videoKey = "", videoName = "";
    /// <summary>The phone may still be recording: until its recorder ends by itself (exit code 0), or the phone says it is
    /// gone. A lost link ends adb here with an error, and the recorder may go on there. The expected end proves nothing: the
    /// recorder's clock stops while the phone sleeps.</summary>
    private static bool Filming(IVideoRecorder recorder, VideoHold? hold) => hold?.Ended != true && (!recorder.HasExited || recorder.ExitCode is not (0 or null));
    /// <summary>The phone or the link did not answer; nothing was learnt about the phone.</summary>
    private static bool Unanswered(Exception e) => e is TimeoutException or IOException or System.Net.Sockets.SocketException || e is InvalidOperationException && AdbClient.LinkLost(e.Message);
    /// <summary>Why a read of the foreground failed. Once the phone has given its list of windows, a helper that fails says
    /// nothing about the link, unless adb itself reports it gone.</summary>
    private VideoRefusal Missed(Exception e, bool listed) =>
        Unanswered(e) && (!listed || adb.SelectedSerial is null || AdbClient.LinkLost(e.Message)) ? VideoRefusal.LinkLost : VideoRefusal.Unreadable;
    /// <summary>Why no other video or phone goes before this one, and what to do about it.</summary>
    private string VideoInTheWay() => Filming(video!, videoHold) ? $"A video is recording on {videoName}; stop it first (capture action=stop)"
        : videoHold?.Awaited == true ? $"The record that made the video on {videoName} is collecting it: try again in a moment"
        : $"A finished video waits on {videoName}: capture(action=stop) copies it to the PC (dest= for another folder), action=discard erases it";
    /// <summary>The last finished video of each client that another call found in its way: where it was copied ("" when it could not be
    /// delivered), and what its client is told when it comes for it. Announced: a start of that client gave it already.</summary>
    private readonly Dictionary<string, (string Path, string Told, bool Announced)> videosAside = [];
    /// <summary>How long the copy of a video in the way may hold the phone: the other calls wait 30 s for it, then give up.</summary>
    internal TimeSpan AsideCopy { get; init; } = TimeSpan.FromSeconds(20);
    /// <summary>Sends a file to the Recycle Bin, replaced in tests.</summary>
    internal Func<string, bool> Recycle { get; set; } = RecycleBin.Send;
    /// <summary>A finished video that nobody came for no longer blocks the others: collected as its own stop would, with the same checks, to
    /// the file chosen at its start. False, and nothing changed: it still records, or could not be copied (a long video takes minutes).</summary>
    private bool PutVideoAside()
    {
        if (videoHold is not { } hold || Filming(video!, hold) || hold.Awaited || hold.TooLong)
            return false;
        var clock = Stopwatch.StartNew();
        var (session, requested, name) = (NativeSafety.Session.Value, adb.RequestedSerial, videoName);
        try
        {
            adb.RequestedSerial = VideoPhoneNow()?.Serial;
            if (!adb.EnsureDevice())
                return false;
            NativeSafety.Session.Value = hold.Owner;
            var path = StopVideo(new JsonObject { ["action"] = "stop" }, AsideCopy)["structuredContent"]!["path"]!.ToString();
            videosAside[hold.Owner] = (path, $"Video saved: {path} (copied from {name} once finished, because another call needed the phone)", false);
            NativeJournal.Engine("finished video copied to the PC: it was in the way of another call");
        }
        catch (Exception e) when (NativeSafety.Recoverable(e))
        {
            NativeJournal.Engine("finished video in the way of another call: not copied", e);
            hold.TooLong = clock.Elapsed >= AsideCopy;
            if (video is null)
                videosAside[hold.Owner] = ("", e.Message, false);
        }
        finally
        {
            NativeSafety.Session.Value = session;
            adb.RequestedSerial = requested;
        }
        return video is null;
    }
    /// <summary>What a stop or a discard is answered when its video was put aside; null when it is for the video on the phone. A client whose
    /// conversations share a session hears of the one put aside first: the newer video may be another conversation's, and goes on.</summary>
    private JsonObject? LateStop(string action)
    {
        var me = NativeSafety.Session.Value ?? "stdio";
        if (action is not ("stop" or "discard") || !videosAside.TryGetValue(me, out var aside))
            return null;
        var newest = video is not null && videoHold?.Owner == me;
        if (newest && !Stateless)
            return null;
        videosAside.Remove(me);
        var newer = newest ? $". A newer video of this client was started since and goes on: {action} again if that one is yours" : "";
        if (aside.Path.Length == 0)
            throw new InvalidOperationException(aside.Told + newer);
        if (action == "stop")
            return Text(aside.Told + newer, new JsonObject { ["path"] = aside.Path });
        // Given as saved already: what is not wanted now may be the newer one, or another conversation's.
        if (newest || aside.Announced)
            throw new InvalidOperationException("Nothing discarded: the earlier video of this client is already on the PC and stays there, " + aside.Path + newer);
        return Text((!File.Exists(aside.Path) ? "Nothing left to erase: the video had been copied to " + aside.Path + ", and is no longer there"
            : Recycle(aside.Path) ? "Video discarded: it had been copied to " + aside.Path + ", and is now in the Recycle Bin"
            : "Video not discarded, the Recycle Bin did not take it: " + aside.Path) + newer);
    }
    private bool VideoPhoneConnected()
    {
        try
        {
            // A phone whose identity could not be read this time may be the recorded one: kept, never abandoned on a doubt.
            return adb.Phones().Any(p => p.Identity.Length == 0 || (videoKey.Length == 0 ? p.Registered : PhoneKey(p) == videoKey));
        }
        catch (Exception e) when (NativeSafety.Recoverable(e)) { return true; /* unknown: the recording is kept, the call refused */ }
    }
    /// <summary>The recorded phone at its current address (null: the registered phone, by its usual route). Gone: the
    /// recording is abandoned and the stop says so.</summary>
    private AdbClient.PhoneEntry? VideoPhoneNow()
    {
        if (videoKey.Length == 0)
            return null;
        if (AdbClient.OnePerPhone(adb.Phones()).FirstOrDefault(p => PhoneKey(p) == videoKey) is { } now)
            return now with { Name = videoPhone?.Name ?? now.Name };
        if (VideoPhoneConnected())
            throw new IOException(videoName + " did not answer with its identity; recording kept, try capture action=stop again");
        AbandonVideo();
        throw new IOException(videoName + " is no longer connected: the recording is abandoned, nothing saved");
    }
    /// <summary>The phone of a running video left ADB: nothing can stop, check or collect it there any more. The local
    /// end is ended and forgotten, so that phone's absence never blocks the other phones.</summary>
    private void AbandonVideo()
    {
        var abandoned = video;
        var remote = videoRemote;
        videoStop?.TrySetResult();
        // Its foreground watch ends before the selection moves to another phone.
        try
        {
            videoMonitoring?.Wait(3000);
        }
        catch (AggregateException) {/* the watch failed closed on the lost link: nothing left to watch */}
        try
        {
            abandoned?.Kill(true);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) {/* already ended */}
        abandoned?.Dispose();
        video = null;
        videoRemote = "";
        videoHold = null;
        videoStop = null;
        videoMonitoring = null;
        NativeJournal.Engine("recording abandoned: " + videoName + " is no longer connected; nothing saved, " + remote + " may remain on that phone");
    }
    private static HashSet<string> ShownMediaPackages(NativeScreen screen)
    {
        var elements = ScreenParser.ParseXml(screen.Xml, screen.Over);
        var width = Math.Max(1, elements.Select(e => e.Right).DefaultIfEmpty().Max());
        var height = Math.Max(1, elements.Select(e => e.Bottom).DefaultIfEmpty().Max());
        // Same visible-area rule as the reference: the small Wallet handle does
        // not count as an open payment app; a half-screen bank does.
        return elements.GroupBy(e => e.PackageName).Where(group => (double)(group.Max(e => e.Right) - group.Min(e => e.Left)) * (group.Max(e => e.Bottom) - group.Min(e => e.Top)) >= 0.25 * width * height).Select(group => group.Key).Append(Foreground(screen)).Where(package => package.Length > 0).ToHashSet();
    }
    /// <summary>What a recording must not show, and a saved screenshot only with confirm: protected apps, and browsers on a
    /// protected site.</summary>
    private List<string> ProtectedShown(NativeScreen screen, string phone) => ShownMediaPackages(screen).Order(StringComparer.Ordinal).Select(p => AndroidPolicy.IsProtectedPackage(p) ? p : OnProtectedSite(p, phone) ? p + " on a protected site" : "").Where(p => p.Length > 0)
        .Concat(OverWindows(screen).Where(w => ScreenParser.ParseBounds(w.Element("node")!.Attribute("bounds")?.Value ?? "") is var b && (long)(b.Right - b.Left) * (b.Bottom - b.Top) * 4 >= (long)screen.Width * screen.Height)
            .SelectMany(w => w.Descendants("node").Select(n => n.Attribute("package")?.Value ?? "").Distinct().Where(p => BrowserSites.Known(p) && ProtectedOver(screen, w, p, phone)).Select(p => p + " on a protected site"))).Distinct().ToList();
    /// <summary>The first of these apps that must not be filmed: a protected one, or a browser on a protected site. Only the
    /// screen says which site a browser is on, and the user may open their bank by hand meanwhile.</summary>
    private string? ProtectedAmong(HashSet<string> apps, string phone)
    {
        if (apps.FirstOrDefault(AndroidPolicy.IsProtectedPackage) is { } app)
            return app;
        if (!apps.Any(BrowserSites.Known))
            return null;
        var view = query.AllWindows();
        NoteSites(view, phone, Packages(view));
        return ProtectedShown(view, phone).FirstOrDefault() ?? (apps.FirstOrDefault(p => OnProtectedSite(p, phone)) is { } browser ? browser + " on a protected site" : null);
    }
    /// <summary>The apps a video shows, in "dumpsys window": those that the focus lines name (a menu, the notification shade
    /// or a transition has no "package/" in mCurrentFocus, and mFocusedApp still names the app behind it), and every app with a
    /// window on the screen, since the other half of a split screen, a floating window or picture-in-picture has no focus.
    /// Null when either cannot be read.</summary>
    /// <param name="unseen">The displays of the background screens: nobody sees them, no video shows them.</param>
    internal static HashSet<string>? FilmedApps(string dump, IReadOnlyCollection<string>? unseen = null)
    {
        if (unseen is { Count: > 0 })
            dump = Regex.Replace(dump, @"(?ms)^  Display: mDisplayId=(\d+)\b.*?(?=^  Display: mDisplayId=|^WINDOW MANAGER |^  Window #|\z)", m => unseen.Contains(m.Groups[1].Value) ? "" : m.Value);
        var apps = Regex.Matches(dump, @"(?:mCurrentFocus|mFocusedApp)=[^\r\n]*?\s([\w.]+)/").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        if (apps.Count == 0)
            return null;
        // A Fold has two displays, of two sizes.
        var displays = Regex.Matches(dump, @"^  Display: mDisplayId=(\d+)[^\n]*\n[^\n]*?\scur=(\d+)x(\d+)", RegexOptions.Multiline).GroupBy(m => m.Groups[1].Value, m => Side(m.Groups[2]) * Side(m.Groups[3])).ToDictionary(g => g.Key, g => g.Max());
        var windows = Regex.Split(dump, @"^  Window #\d+ (?=Window\{)", RegexOptions.Multiline);
        // What follows the list says that it was read to its end.
        if (windows.Length < 2 || !windows[^1].Contains("mGlobalConfiguration=", StringComparison.Ordinal))
            return null;
        foreach (var block in windows.Skip(1))
        {
            // An empty line ends the list: what follows the last window is about others.
            var window = Regex.Split(block, @"\n\r?\n")[0];
            if (unseen?.Contains(Regex.Match(window, @"\smDisplayId=(\d+)").Groups[1].Value) == true)
                continue;
            var package = Regex.Match(window, @"\spackage=([\w.]+)");
            var shown = Regex.Matches(window, @"\b(?:isOnScreen|isVisible)=(true|false)");
            // Android 8.0 writes neither.
            if (shown.Count == 0)
                shown = Regex.Matches(window, @"\bisReadyForDisplay\(\)=(true|false)");
            if (!package.Success || shown.Count == 0)
                return null;
            // On the screen but no longer visible: a window still drawn while it closes.
            if (shown.Any(m => m.Groups[1].Value == "true") && (OfAnActivity(window) || Large(window)))
                apps.Add(package.Groups[1].Value);
        }
        return apps;

        static double Side(Group digits) => double.Parse(digits.Value, CultureInfo.InvariantCulture);
        // Named by recent Android versions, numbered by older ones: the windows of activities (1 to 99), and those attached to
        // them, such as a menu (1000 to 1999). An overlay is APPLICATION_OVERLAY.
        static bool OfAnActivity(string window) => Regex.Match(window, @"\sty=(\w+)").Groups[1].Value is var type
            && (int.TryParse(type, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number is > 0 and < 100 or >= 1000 and < 2000
                : type.Length == 0 || type.Contains("APPLICATION", StringComparison.Ordinal) && type != "APPLICATION_OVERLAY");
        // Anything else an app lays over the screen, by the same size as ShownMediaPackages: the Wallet handle does not count.
        // A size that cannot be read does.
        bool Large(string window) => Regex.Match(window, @"Requested w=(\d+) h=(\d+)") is not { Success: true } size
            || !displays.TryGetValue(Regex.Match(window, @"\smDisplayId=(\d+)").Groups[1].Value, out var screen)
            || Side(size.Groups[1]) * Side(size.Groups[2]) >= 0.25 * screen;
    }
    /// <summary>The background screens among the displays of this dump, by the name the helper gives them. Any other display counts.</summary>
    private List<string> Unseen(string dump, int timeoutMs)
    {
        var others = Regex.Matches(dump, @"(?m)^  Display: mDisplayId=(\d+)").Select(m => m.Groups[1].Value).Where(id => id is not ("0" or "1")).ToHashSet();
        return others.Count == 0 ? [] : Regex.Matches(adb.Shell("dumpsys display", timeoutMs), @"""nexus-hidden"", displayId (\d+)").Select(m => m.Groups[1].Value).Where(others.Contains).Distinct().ToList();
    }
    private void ObserveRecording(NativeScreen screen)
    {
        if (video is null || videoHold is not { Refused: false } hold || !Filming(video, hold) || ProtectedShown(screen, stateDevice) is not { Count: > 0 } shown)
            return;
        // Held: the watch has just refused it and is erasing it. This call does not wait for that.
        if (!Monitor.TryEnter(hold))
            return;
        try
        {
            hold.Refuse(VideoRefusal.Protected(string.Join(", ", shown)));
            EraseRefused(hold, videoRemote);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or TimeoutException) { presenceWarning += " Protected recording was discarded; producer cleanup is unconfirmed: " + NativeSafety.Mask(e.Message); }
        finally { Monitor.Exit(hold); }
    }
    /// <summary>Ends a refused video on the phone and erases it there.</summary>
    private void EraseRefused(VideoHold hold, string remote)
    {
        if (hold.Erased)
            return;
        // Without a selected phone, adb would act on whichever is plugged in.
        if (adb.SelectedSerial is null)
            throw new IOException("Recorded phone not connected");
        StopRemoteVideo(remote);
        adb.Shell("rm -f " + NativeSafety.Quote(remote), 3000);
        hold.Erased = true;
    }
    /// <summary>Reads the text drawn on an image: Windows OCR, replaced in tests (a build machine may have no OCR language).</summary>
    internal Func<byte[], List<OcrLine>> OcrReader { get; set; } = NativeOcr.Read;
    private (byte[] Image, List<OcrLine> Lines)? wordsRead;
    /// <summary>The words of an image, read once: one screen is asked for them by its list, its masking and the wait on it.</summary>
    private List<OcrLine> WordsOf(byte[] image)
    {
        if (wordsRead is not { } read || !ReferenceEquals(read.Image, image))
            wordsRead = read = (image, OcrReader(image));
        return read.Lines;
    }
    /// <summary>The one rule for every image that leaves the engine (screens, saved captures, message photos): the lines
    /// read on it, and the box of each one that shows a card, an IBAN, a token or a security code.</summary>
    /// <param name="shown">The elements of the same screen. A line alone has lost the rest of its sentence and does not know
    /// what the page asks: where the image speaks of a code, only what the list shows in clear at that place is left.</param>
    private (List<OcrLine> Lines, List<(int, int, int, int)> Boxes) DrawnSecrets(byte[] image, List<UiElement>? shown = null)
    {
        var lines = WordsOf(image);
        var all = string.Join(' ', lines.Select(l => l.Text));
        var (context, named, asked) = (NativeSafety.HasCodeKeyword(all), NativeSafety.NamesCode(all), ScreenParser.AsksCode(shown ?? []));
        // As in the list, a window over the app may bring a code.
        var references = shown?.Any(e => e.Window > 0) == true ? NativeSafety.NoReference : ScreenParser.References(shown ?? [], lines);
        bool Listed(OcrLine line)
        {
            var (x, y, words) = ((line.Left + line.Right) / 2, (line.Top + line.Bottom) / 2, NativeSafety.Comparable(line.Text));
            return shown?.Any(e => !e.IsOcr && x >= e.Left && x < e.Right && y >= e.Top && y < e.Bottom && (NativeSafety.Comparable(e.Text) + "\n" + NativeSafety.Comparable(e.ContentDesc)).Contains(words, StringComparison.Ordinal)) == true;
        }
        return (lines, lines.Where(l => NativeSafety.MaskCodes(NativeSafety.Mask(l.Text), context, asked || named && !Listed(l), references) != l.Text).Select(l => (l.Left, l.Top, l.Right, l.Bottom)).ToList());
    }
    private JsonObject Capture(JsonObject args)
    {
        var action = Str(args, "action", "screenshot");
        if (action is "stop" or "discard")
            return StopVideo(args);
        NativeSafety.StopGuard();
        var screen = Read();
        WaitForOwner(screen);
        begun = true;
        if (!Awake(screen))
        {
            Shell("input", "keyevent", "KEYCODE_WAKEUP");
            lastInput = DateTimeOffset.UtcNow;
            screen = Read();
        }
        screen = LiftTrustedLock(screen);
        if (Covered(screen))
            throw new InvalidOperationException(CoveredReason + "; no capture saved");
        if (Locked(screen) || !LockKnown(screen))
            throw new InvalidOperationException("Phone locked with a code or lock state unreadable; no capture saved. The agent never enters a code.");
        if (action == "screenshot")
            screen = Read(true);
        if (action == "screenshot")
        {
            var protectedShown = ProtectedShown(screen, stateDevice);
            // The tree is the one of the window in focus: a bank beside it shows on the image too.
            if (protectedShown.Count == 0)
            {
                HashSet<string>? apps = null;
                try
                {
                    var dump = adb.Shell("dumpsys window", 5000);
                    apps = FilmedApps(dump, Unseen(dump, 5000));
                }
                catch (TimeoutException) {/* asked below, like a list that cannot be read */}
                if (apps is null)
                    protectedShown.Add("apps that could not be read, maybe a protected one");
                else if (ProtectedAmong(apps, stateDevice) is { } beside)
                    protectedShown.Add(beside);
            }
            if (protectedShown.Count > 0)
                NativeSafety.Require(args, "screenshot showing " + string.Join(", ", protectedShown));
            var elements = ScreenParser.ParseXml(screen.Xml, screen.Over);
            if (elements.All(e => e.Window > 0) && !Bool(args, "unmasked"))
                throw new InvalidOperationException("UI unreadable: code masking unavailable; unmasked=true only on user's explicit agreement");
            if (screen.Image is null)
                throw new IOException("Screenshot unavailable: " + screen.Error);
            var folder = NativeSafety.PcPath(Str(args, "dest", Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Telephone")), Bool(args, "confirm"));
            Directory.CreateDirectory(folder);
            var name = CaptureName(Str(args, "name"), false);
            var boxes = elements.Where(Sensitive).Select(e => (e.Left, e.Top, e.Right, e.Bottom)).ToList();
            var unmasked = elements.All(e => e.Window > 0) ? "the screen could not be read" : "";
            try
            {
                boxes.AddRange(DrawnSecrets(screen.Image, elements).Boxes);
            }
            catch (Exception e) when (e is IOException or System.Runtime.InteropServices.COMException) { if (!Bool(args, "unmasked")) throw new IOException("OCR unavailable: unmasked=true only on explicit agreement to save a capture without drawn-code masking", e); unmasked = "Windows OCR unavailable"; }
            var image = ImageChain.ProcessEncodedImage(screen.Image, maxEdge: 16384, maxBytes: 64 * 1024 * 1024, preferredLosslessFormat: "png", maxRawPixels: 64 * 1024 * 1024, blackouts: boxes);
            var bytes = Path.GetExtension(name).ToLowerInvariant() is ".jpg" or ".jpeg" ? ImageChain.EncodeLossyJpeg(ImageChain.Decode(image.Bytes), 90) : image.Bytes;
            var target = FreePath(NativeSafety.PcPath(Path.Join(folder, name), Bool(args, "confirm")));
            File.WriteAllBytes(target, bytes);
            return Text("Screenshot saved (" + (unmasked.Length > 0 ? "codes NOT all masked: " + unmasked : "codes masked") + "): " + target + (ImageChain.Black(screen.Image) ? "\n" + BlackImage : ""), new JsonObject { ["path"] = target });
        }
        if (action != "start")
            throw new ArgumentException("Unknown capture action");
        if (video is not null && !PutVideoAside())
            throw new InvalidOperationException(VideoInTheWay() + ". Nothing started");
        if (ProtectedShown(screen, stateDevice).Count > 0)
            throw new InvalidOperationException("Video of protected apps and sites refused");
        var seconds = Math.Clamp(Num(args, "seconds", VideoPlainSeconds), 1, VideoMaxSeconds);
        var dest = NativeSafety.PcPath(Str(args, "dest", Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Telephone")), Bool(args, "confirm"));
        Directory.CreateDirectory(dest);
        var filename = CaptureName(Str(args, "name"), true);
        videoTarget = FreePath(NativeSafety.PcPath(Path.Join(dest, filename), Bool(args, "confirm")));
        videoRemote = "/data/local/tmp/nexus-record-" + Guid.NewGuid().ToString("N") + ".mp4";
        videoPhone = callTarget;
        videoKey = stateDevice;
        videoName = callTarget is null ? "the registered phone" : $"{callTarget.Name} ({callTarget.Serial})";
        if (adb.Shell("pidof screenrecord || true").Trim().Length > 0)
            throw new InvalidOperationException("Another screenrecord is active; nothing started");
        // A video still there after a day was cut off (PC asleep, engine killed) and nobody will come for it. A younger one
        // may be waiting for the stop of another server, on this PC or another. Android's find reads +1 as more than 24 hours, and
        // +0 as anything at all.
        adb.Shell("find /data/local/tmp -maxdepth 1 -name 'nexus-record-*.mp4' -mtime +1 -exec rm -f {} + 2>/dev/null || true", 5000);
        if (seconds > VideoPlainSeconds)
            CheckLongVideo(seconds);
        screen = Read();
        if (Locked(screen) || !LockKnown(screen) || ProtectedShown(screen, stateDevice).Count > 0)
            throw new InvalidOperationException("Foreground changed to a locked or protected screen; no video started");
        // The watch would refuse at its first read what these windows show: said here instead of recorded, then erased.
        var windows = adb.Shell("dumpsys window", 5000);
        var filmed = FilmedApps(windows, Unseen(windows, 5000)) ?? throw new InvalidOperationException("The apps shown on the phone cannot be read, so a protected one would not be seen: no video started");
        if (ProtectedAmong(filmed, stateDevice) is { } unsafeApp)
            throw new InvalidOperationException($"Video of protected apps and sites refused: {unsafeApp} is on the screen, or just leaving it. No video started");
        video = recorder(videoRemote, seconds, screen);
        var started = Clock.GetTimestamp();
        // The recorder's own start and end take a few seconds more.
        var length = TimeSpan.FromSeconds(seconds + 20);
        var hold = videoHold = new(NativeSafety.Session.Value ?? "stdio", DateTimeOffset.UtcNow + length, started);
        var stop = videoStop = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = video;
        var recordingRemote = videoRemote;
        var recordingPhone = videoKey;
        videoMonitoring = Task.Run(async () =>
        {
            NativeSafety.Cancellation.Value = default;
            // A read that fails here is tried again: it must not close the link under the video.
            AdbClient.KeepLink.Value = true;
            double Blind() => Clock.GetElapsedTime(hold.Seen).TotalMilliseconds;
            // Why the last read failed, null when it did not: the reason of a gap that follows.
            VideoRefusal? missing = null;
            bool TimeOver() => Clock.GetElapsedTime(started) > length;
            while (!stop.Task.IsCompleted && !hold.Refused && Filming(running, hold))
            {
                // The phone gave its list of windows, and its helper is being asked which site a browser shows.
                var listed = false;
                try
                {
                    if (Blind() > VideoBlindMs)
                        break;
                    // Without a selected phone, adb would read whichever is plugged in.
                    if (adb.SelectedSerial is null)
                        throw new IOException("Recorded phone not connected");
                    var asked = Clock.GetTimestamp();
                    var state = adb.Shell("dumpsys window", (int)Math.Clamp(VideoBlindMs - Blind(), 500, 3000));
                    if (!Filming(running, hold))
                        break;
                    var apps = FilmedApps(state, Unseen(state, 3000));
                    if (apps is null)
                    {
                        hold.Refuse(VideoRefusal.Unreadable);
                        break;
                    }
                    listed = true;
                    var shown = ProtectedAmong(apps, recordingPhone);
                    listed = false;
                    if (shown is not null)
                    {
                        hold.Refuse(VideoRefusal.Protected(shown));
                        break;
                    }
                    // What showed before this read is still unknown: a read that took too long, or during which the PC slept,
                    // does not make up for it.
                    if (Blind() > VideoBlindMs)
                        break;
                    hold.Seen = asked;
                    missing = null;
                    // adb was cut off here and nothing will tell the end: the phone is asked, and ends what still runs.
                    if (running.HasExited && TimeOver())
                    {
                        if (StoppedBlind(hold, StopRemoteVideo(recordingRemote)))
                            hold.Refuse(VideoRefusal.StoppedLate);
                        hold.Ended = true;
                    }
                }
                catch (Exception missed) when (Unanswered(missed) && Blind() <= VideoBlindMs) { missing = Missed(missed, listed); /* a dropout: read again, for VideoBlindMs at most */ }
                catch (Exception failure) when (NativeSafety.Recoverable(failure))
                {
                    /* Fail closed: an unreadable foreground refuses the recording. */
                    hold.Refuse(Missed(failure, listed));
                    break;
                }
                await stop.Task.WaitAsync(TimeSpan.FromMilliseconds(400)).ContinueWith(static _ => { }, TaskScheduler.Default);
            }
            // Whatever ended the watch (the end of the video, the stop, too long a gap): the PC may have slept, or the link
            // been lost, while the video went on. Stopped by the watch itself: already judged, at the moment it stopped.
            if (!hold.Ended && Blind() > VideoBlindMs)
                hold.Refuse(missing ?? VideoRefusal.Unwatched);
            // The link that failed may be the reason of the refusal: tried again until the phone answers or the video has ended
            // by itself, without the engine's lock. A stop ends it and does it itself.
            for (var failed = 0; hold.Refused && !hold.Erased && !stop.Task.IsCompleted && (failed < VideoEraseAttempts || !TimeOver()); failed++)
            {
                try
                {
                    lock (hold)
                        EraseRefused(hold, recordingRemote);
                    break;
                }
                catch (Exception stopFailure) when (NativeSafety.Recoverable(stopFailure))
                {
                    if (failed == 0)
                        NativeJournal.Engine("recording refused: phone-side stop or removal failed (tried again)", stopFailure);
                }
                await stop.Task.WaitAsync(TimeSpan.FromSeconds(2)).ContinueWith(static _ => { }, TaskScheduler.Default);
            }
        });
        if (video.WaitForExit(1000) && video.ExitCode is not (0 or null))
        {
            hold.Refuse(VideoRefusal.RecorderFailed);
            var error = NativeSafety.Mask(video.Error);
            try
            {
                StopVideo();
            }
            catch (InvalidOperationException stopFailure) { NativeJournal.Engine("screenrecord failed: stop afterwards failed", stopFailure); /* best-effort stop; the screenrecord failure below is what gets reported */ }
            throw new IOException("screenrecord failed before recording: " + error);
        }
        return Text($"Video started for at most {seconds}s (security codes are not masked). It is discarded if a sensitive app appears; capture(action=stop) saves it." + Earlier());
    }
    /// <summary>The start is the last word on an earlier video for a client alone in its session: its next stop is for the new one.</summary>
    private string Earlier()
    {
        var me = NativeSafety.Session.Value ?? "stdio";
        if (!videosAside.TryGetValue(me, out var aside))
            return "";
        if (Stateless)
            videosAside[me] = aside with { Announced = true };
        else
            videosAside.Remove(me);
        return " Of the earlier one: " + aside.Told;
    }
    /// <summary>Whether this phone can hold a video longer than the usual limit: its screenrecord says so in its help (Android
    /// 14 and later), and the space left on it is twice what the video takes at most.</summary>
    private void CheckLongVideo(int seconds)
    {
        if (!adb.Shell("screenrecord --help 2>&1 || true", 5000).Contains("remove the time limit", StringComparison.Ordinal))
            throw new InvalidOperationException($"This phone records {VideoPlainSeconds} s at most per video (longer ones need Android 14): nothing started. Use seconds={VideoPlainSeconds}, then start again");
        var free = Regex.Match(adb.Shell("df -k /data/local/tmp", 5000), @"\s(\d+)\s+\d+%");
        if (!free.Success || long.Parse(free.Groups[1].Value, CultureInfo.InvariantCulture) < seconds * 1000L)
            throw new InvalidOperationException($"Not enough free space on the phone for {seconds} s of video ({seconds} MB asked, twice its largest size): nothing started");
    }
    private static string CaptureName(string value, bool video)
    {
        var name = value.Trim();
        if (name.Length == 0)
        {
            name = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + (video ? ".mp4" : ".png");
        }
        if (Path.GetFileName(name) != name || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Trim('.').Length == 0 || name.EndsWith('.'))
            throw new ArgumentException("name must be a filename without folder or invalid Windows characters");
        var ext = Path.GetExtension(name).ToLowerInvariant();
        if (ext.Length == 0)
            return name + (video ? ".mp4" : ".png");
        if (video ? ext != ".mp4" : ext is not (".png" or ".jpg" or ".jpeg"))
            throw new ArgumentException("Unsupported capture extension");
        return name;
    }
    /// <summary>Ends the video, then copies it to the PC ("stop") or only erases it ("discard").</summary>
    /// <param name="within">The time its copy may take, when another call waits for it.</param>
    private JsonObject StopVideo(JsonObject? args = null, TimeSpan? within = null)
    {
        if (video is null)
            throw new InvalidOperationException("No video recording");
        if (videoHold is not { } hold || hold.Owner != (NativeSafety.Session.Value ?? "stdio"))
            throw new InvalidOperationException("This recording belongs to another MCP session");
        var discard = args is not null && Str(args, "action") == "discard";
        // The two internal callers (a failed start, a client gone) get the failure as it is.
        var told = args is not null && !discard;
        // Judged before anything stops: a folder refused here leaves the video as it is.
        if (told)
            MoveVideoTarget(args!);
        // Its recorder ended by itself: whatever happens from here, nothing more is recorded.
        var over = !Filming(video, hold);
        videoStop?.TrySetResult();
        // Still in a read after all this time: what showed meanwhile is unknown.
        if (videoMonitoring?.Wait(VideoBlindMs) == false)
            hold.Refuse(VideoRefusal.Unwatched);
        var client = NativeSafety.Cancellation.Value;
        var kept = false;
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        NativeSafety.Cancellation.Value = cleanup.Token;
        try
        {
            try
            {
                // The phone records until this stop reaches it, and nobody watches any more. One that had ended is already judged.
                long stopped;
                try
                {
                    stopped = StopRemoteVideo(videoRemote);
                }
                // The phone may go on recording, unwatched: never delivered, and kept for a stop that reaches it.
                catch (Exception e) when (args is not null && e is not RecorderStuck && Unanswered(e))
                {
                    if (!over)
                        hold.Refuse(VideoRefusal.StopUnanswered);
                    kept = !hold.Erased;
                    throw;
                }
                if (StoppedBlind(hold, stopped) && !over && !hold.Ended)
                    hold.Refuse(VideoRefusal.StoppedLate);
                if (!video.WaitForExit(5000))
                {
                    video.Kill(true);
                    throw new RecorderStuck("Recording stop unconfirmed; not saved");
                }
                // Finished on the phone, even if adb was cut off here: from now on it only waits for its copy.
                hold.Ended = true;
                if (discard)
                    return Text("Video erased from the phone, nothing saved");
                if (hold.Refusal is { } why)
                    throw new InvalidOperationException("Video discarded because " + why.Told);
                over = true;
                var target = CopyVideo(within, client);
                return Text("Video saved: " + target, new JsonObject { ["path"] = target });
            }
            // The recording itself is good: losing it to a Wi-Fi drop or a full disk would mean playing the whole scene again.
            catch (Exception e) when (over && !discard && !hold.Refused && e is not VideoGone && NativeSafety.Recoverable(e))
            {
                kept = true;
                throw new IOException("Video not copied to the PC, still on the phone: capture(action=stop) tries again (dest= for another folder), action=discard erases it. " + e.Message, e);
            }
            // Refused already, and the phone does not answer the stop: the reason comes first.
            catch (Exception e) when (told && hold.Refused && Unanswered(e))
            {
                throw new IOException($"Video discarded because {hold.Refusal!.Told}. {(kept ? "It may still be recording: capture(action=stop) again ends and erases it once the phone answers. " : "")}{e.Message}", e);
            }
            catch (Exception e) when (discard && kept)
            {
                throw new IOException("Video not erased, the phone did not answer, and it may still be recording: capture(action=discard) again ends and erases it. " + e.Message, e);
            }
        }
        finally
        {
            NativeSafety.Cancellation.Value = client;
            try
            {
                if (!kept)
                    ForgetVideo();
            }
            // Must not take the place of the reason.
            catch (Exception e) when (told && hold.Refused && Unanswered(e)) { NativeJournal.Engine("discarded video not erased from the phone", e); }
        }
    }
    /// <summary>The phone answered, but its recorder did not end as it should.</summary>
    private sealed class RecorderStuck(string message) : IOException(message);
    private sealed class VideoGone() : IOException("The video is no longer on the phone: nothing saved");
    /// <summary>Another folder or name given at the stop, for a video the first ones cannot take.</summary>
    private void MoveVideoTarget(JsonObject args)
    {
        var (dest, name) = (Str(args, "dest"), Str(args, "name"));
        var folder = Path.GetDirectoryName(videoTarget)!;
        // The folder of the start, given again, was accepted then.
        if (dest.Length > 0 && !NativeSafety.PcPath(dest, true).Equals(folder, StringComparison.OrdinalIgnoreCase))
            folder = NativeSafety.PcPath(dest, Bool(args, "confirm"));
        else if (name.Length == 0)
            return;
        else
            dest = "";
        Directory.CreateDirectory(folder);
        var target = Path.Join(folder, name.Length > 0 ? CaptureName(name, true) : Path.GetFileName(videoTarget));
        if (!target.Equals(videoTarget, StringComparison.OrdinalIgnoreCase))
            videoTarget = FreePath(NativeSafety.PcPath(target, Bool(args, "confirm") || dest.Length == 0));
    }
    /// <summary>Copies the finished video to the PC. Given up when nothing arrives any more, when the client cancels or on the
    /// user's emergency stop: the phone is not held for a copy that goes nowhere. Returns the file: another name when the
    /// one of the start was taken meanwhile.</summary>
    private string CopyVideo(TimeSpan? within, CancellationToken client)
    {
        long size;
        try
        {
            _ = long.TryParse(adb.Shell("stat -c %s " + NativeSafety.Quote(videoRemote), 5000).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out size);
        }
        catch (Exception e) when (AdbFailure.CauseOf(e)?.StartsWith("no such file", StringComparison.Ordinal) == true) { throw new VideoGone(); }
        // Two minutes, and one more second per megabyte for slow Wi-Fi.
        var patience = within ?? TimeSpan.FromSeconds(120 + size / 1_000_000);
        var clock = Stopwatch.StartNew();
        using var copy = CancellationTokenSource.CreateLinkedTokenSource(client);
        NativeSafety.Cancellation.Value = copy.Token;
        Task? pull = null;
        string? target = null;
        try
        {
            NativeSafety.StopGuard();
            Directory.CreateDirectory(Path.GetDirectoryName(videoTarget)!);
            target = ReserveFile(videoTarget);
            pull = Task.Run(() => adb.RunAdbArgs(["pull", videoRemote, target], (int)patience.TotalMilliseconds), CancellationToken.None);
            var (received, since) = (0L, Stopwatch.StartNew());
            while (Task.WaitAny([pull], 250, client) < 0)
            {
                NativeSafety.StopGuard();
                if (clock.Elapsed > within)
                    throw new TimeoutException("Too long a copy while another call waits");
                if (new FileInfo(target) is { Exists: true } file && file.Length != received)
                    (received, since) = (file.Length, Stopwatch.StartNew());
                else if (since.Elapsed > CopyStall)
                    throw new TimeoutException("Nothing arrived for " + CopyStall.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture) + " s");
            }
            pull.GetAwaiter().GetResult();
            return target;
        }
        catch (Exception e) when (NativeSafety.Recoverable(e))
        {
            copy.Cancel();
            try
            {
                pull?.Wait(5000, CancellationToken.None);
            }
            catch (AggregateException) {/* its own failure, or the cancellation above: e is what is told */}
            try
            {
                if (target is not null)
                    File.Delete(target);
            }
            catch (Exception left) when (left is IOException or UnauthorizedAccessException) { NativeJournal.Engine("half a video left on the PC: its folder does not answer", left); }
            throw;
        }
    }
    /// <summary>Creates an empty file for a copy that overwrites what it finds: under this name, or the next free one, never
    /// one that someone else created.</summary>
    private static string ReserveFile(string path)
    {
        while (true)
        {
            var free = FreePath(path);
            try
            {
                using (new FileStream(free, FileMode.CreateNew))
                    return free;
            }
            catch (IOException) when (File.Exists(free)) {/* created in between: the next free name */}
        }
    }
    /// <summary>The end of a recording, saved or not: erased from the phone, and this server free for another one.</summary>
    private void ForgetVideo()
    {
        var previous = NativeSafety.Cancellation.Value;
        using (video)
        {
            try
            {
                using var erase = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                NativeSafety.Cancellation.Value = erase.Token;
                adb.Shell("rm -f " + NativeSafety.Quote(videoRemote), 5000);
            }
            finally
            {
                video = null;
                videoRemote = "";
                videoHold = null;
                videoStop = null;
                videoMonitoring = null;
                NativeSafety.Cancellation.Value = previous;
            }
        }
    }
    /// <summary>Whether a video stopped at this moment went on for too long after the last good read of the foreground.</summary>
    private bool StoppedBlind(VideoHold hold, long stopped) => Clock.GetElapsedTime(hold.Seen, stopped).TotalMilliseconds > VideoBlindMs;
    /// <summary>Ends the recorder on the phone and waits for its file. Returns when it was known to film no more (<see cref="Clock"/>):
    /// before the end of the file is written, which takes seconds and shows nothing.</summary>
    private long StopRemoteVideo(string remote)
    {
        // Match an actual screenrecord process and its unique argument, never a
        // shell whose command line mentions it (pkill -f can kill that shell).
        if (!Regex.IsMatch(remote, @"^/data/local/tmp/nexus-record-[a-f0-9]{32}\.mp4$"))
            throw new InvalidOperationException("Unknown recording identity; no process stopped");
        // Android may need up to the reference recorder's fifteen-second finish
        // window to flush the MP4 after SIGINT; a four-second cutoff destroyed it.
        var prior = NativeSafety.Cancellation.Value;
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        NativeSafety.Cancellation.Value = cleanup.Token;
        try
        {
            List<string> Owned() => adb.Shell("ps -A -o PID,ARGS", 2000).Split('\n').Select(line => Regex.Match(line, @"^\s*(\d+)\s+(.+)$")).Where(match => match.Success && match.Groups[2].Value.StartsWith("screenrecord ", StringComparison.Ordinal) && match.Groups[2].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Contains(remote, StringComparer.Ordinal)).Select(match => match.Groups[1].Value).ToList();
            foreach (var pid in Owned())
                try
                {
                    adb.Shell("kill -2 " + pid, 3000);
                }
                catch (AdbFailure e) when (!AdbClient.LinkLost(e.Message)) {/* It may have just ended by itself: the wait below judges. */}
            var stopped = Clock.GetTimestamp();
            var until = DateTime.UtcNow.AddSeconds(15);
            while (Owned().Count > 0)
            {
                if (DateTime.UtcNow >= until)
                {
                    foreach (var pid in Owned())
                    {
                        adb.Shell("kill -9 " + pid, 2000);
                    }

                    if (Owned().Count > 0)
                        throw new RecorderStuck("Owned screenrecord process did not stop; capture is not delivered");
                    throw new RecorderStuck("Recording required forced termination and is discarded");
                }
                Thread.Sleep(80);
            }
            return stopped;
        }
        finally { NativeSafety.Cancellation.Value = prior; }
    }
    /// <param name="only">This video alone, not another one of the same session.</param>
    private void DiscardVideo(string session, VideoHold? only = null)
    {
        lock (gate)
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var previous = NativeSafety.Cancellation.Value;
            NativeSafety.Cancellation.Value = cleanup.Token;
            var priorSession = NativeSafety.Session.Value;
            NativeSafety.Session.Value = session;
            try
            {
                using var lease = new PhoneLease(phoneLockPath);
                if (video is not null && videoHold is { } hold && hold.Owner == session && (only is null || hold == only))
                {
                    hold.Refuse(VideoRefusal.Abandoned);
                    try
                    {
                        StopVideo();
                    }
                    catch (InvalidOperationException) {/* best-effort stop during session cleanup */}
                }
            }
            finally
            {
                NativeSafety.Session.Value = priorSession;
                NativeSafety.Cancellation.Value = previous;
            }
        }
    }
}
