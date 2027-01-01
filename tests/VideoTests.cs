using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NexusAndroid.Tests.Engine;

namespace NexusAndroid.Tests.Video;

/// <summary>Length, room and collection of a screen video, on a phone that answers from a script.</summary>
public sealed class VideoTests
{
    private const string LongHelp = "--time-limit TIME\n    Set the maximum recording time, in seconds.  Default is 180. Set to 0\n    to remove the time limit.\n";
    private const string ShortHelp = "--time-limit TIME\n    Set the maximum recording time, in seconds.  Default / maximum is 180.\n";

    private sealed class Phone(Adb adb) : IAndroidQuery
    {
        public NativeScreen Screen(bool image) => new($"mCurrentFocus=Window{{1 u0 {adb.Shown}/.Main}}\nmWakefulness=Awake\nisKeyguardShowing=false", $"<hierarchy><node text='Open' package='{adb.Shown}' class='android.widget.Button' bounds='[0,0][1080,1920]' enabled='true' clickable='true'/></hierarchy>", 1080, 1920, null);
        public NativeScreen AllWindows() => adb.HelperFails is { } failure ? throw failure() : Screen(false);
        public List<Dictionary<string, string>> Query(string uri, string projection = "", string where = "", string sort = "") => [];
    }
    private sealed class Adb(Dictionary<string, TimeSpan>? files = null) : AdbClient("fixture-adb.exe", ConnectionFixtureState.New())
    {
        public readonly List<string> Commands = [];
        /// <summary>The videos on the phone, by age; shared by the servers that drive the same phone.</summary>
        public readonly Dictionary<string, TimeSpan> Files = files ?? [];
        public string Recording = "";
        public long Size = 5_000_000;
        /// <summary>The app on the screen that a look reads.</summary>
        public string Shown = "com.example.app";
        /// <summary>What the foreground watch reads, or throws.</summary>
        public Func<string> Front = () => "mCurrentFocus=Window{1 u0 com.example.app/.Main}";
        /// <summary>The helper that reads every window fails, while adb goes on answering.</summary>
        public volatile Func<Exception>? HelperFails;
        /// <summary>The same read, given as it is instead.</summary>
        public volatile string? Raw;
        /// <summary>Stands for a pull that goes on: until its cancellation, writing or not.</summary>
        public Action<string>? Pulling;
        public string Help = LongHelp;
        public long FreeKb = 100_000_000;
        public int PullsLost;
        /// <summary>screenrecord goes on there, the link up or not, until it is told to stop.</summary>
        public volatile bool OnPhone;
        /// <summary>Nothing reaches the phone.</summary>
        public volatile bool Down;
        /// <summary>Called as a command leaves for the phone, before the phone does anything.</summary>
        public Action<string>? Sent;
        public override List<DeviceInfo> GetDevices() => [new("fixture-device", "device", "Fixture Phone", true)];
        public override bool EnsureDevice() => PickDevice()?.State == "device";
        public override DeviceInfo? PickDevice()
        {
            SelectedSerial = "fixture-device";
            return GetDevices()[0];
        }
        public override string Shell(string command, int timeoutMs = 15000)
        {
            lock (Commands)
                Commands.Add(command.Replace("'", ""));
            if (Down)
                throw new IOException("ADB transport lost");
            Sent?.Invoke(command);
            if (command == "kill -2 4242")
                OnPhone = false;
            return command switch
            {
                "ps -A -o PID,ARGS" => OnPhone ? "4242 screenrecord --time-limit 60 " + Files.Keys.Single() : "",
                "dumpsys window" => Raw ?? Windows.Behind(Front()),
                "pidof screenrecord || true" => Recording,
                _ when command.StartsWith("find /data/local/tmp -maxdepth 1 -name", StringComparison.Ordinal) && Regex.Match(command, @"-mtime \+(\d+) -exec rm") is { Success: true } age => Erase(f => Files[f] > TimeSpan.FromDays(int.Parse(age.Groups[1].Value, CultureInfo.InvariantCulture))),
                _ when command.StartsWith("rm -f ", StringComparison.Ordinal) => Erase(f => command.Replace("'", "") == "rm -f " + f || command.Contains('*')),
                _ when command.StartsWith("stat -c %s ", StringComparison.Ordinal) => Files.ContainsKey(command.Replace("'", "")[11..]) ? Size + "\n" : throw new AdbFailure(1, "stat: '/data/local/tmp/x': No such file or directory"),
                "df -k /data/local/tmp" => $"Filesystem 1K-blocks Used Available Use% Mounted on\n/dev/block/dm-9 231743488 62250244 {FreeKb} 27% /data/user/0\n",
                _ => command.StartsWith("screenrecord --help", StringComparison.Ordinal) ? Help : command.Contains("ro.serialno", StringComparison.Ordinal) ? "fixture-hardware" : "",
            };
        }
        private string Erase(Func<string, bool> judge)
        {
            foreach (var file in Files.Keys.Where(judge).ToList())
                Files.Remove(file);
            return "";
        }
        public override (string Stdout, string Stderr) RunAdb(string arguments, int timeoutMs = 15000) => ("", "");
        public override (string Stdout, string Stderr) RunAdbArgs(IReadOnlyList<string> arguments, int timeoutMs = 15000)
        {
            Commands.Add(string.Join(' ', arguments));
            if (arguments[0] == "pull")
                Pulling?.Invoke(arguments[2]);
            if (arguments[0] == "pull" && PullsLost-- > 0)
            {
                File.WriteAllText(arguments[2], "half a video");
                throw new IOException("adb: error: failed to copy: device offline");
            }
            return ("", "");
        }
    }
    /// <summary>A PC clock that also counts the sleeps it is given.</summary>
    private sealed class PcClock : TimeProvider
    {
        private long slept;
        public void Sleep(double seconds) => Interlocked.Add(ref slept, TimeSpan.FromSeconds(seconds).Ticks);
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Stopwatch.GetElapsedTime(0).Ticks + Interlocked.Read(ref slept);
    }
    private sealed class Recorder : IVideoRecorder
    {
        public bool HasExited { get; set; }
        public int? ExitCode { get; set; }
        public bool WaitForExit(int milliseconds) => HasExited || milliseconds >= 5000 && (HasExited = true);
        /// <summary>What action=record waits for.</summary>
        public Task Ending = Task.CompletedTask;
        public Action? Awaited;
        public Task WaitForExitAsync(CancellationToken cancellation)
        {
            Awaited?.Invoke();
            return Ending;
        }
        public void Kill(bool children) => HasExited = true;
        public void Dispose() { }
    }

    private static (NativeEngine Engine, Adb Adb, List<int> Started) Start(Adb? given = null, Recorder? recorder = null)
    {
        var adb = given ?? new Adb();
        var phone = new Phone(adb);
        List<int> started = [];
        return (new NativeEngine(adb, phone, Path.Join(TestPaths.Root, "video-" + Guid.NewGuid().ToString("N")), null, (remote, seconds, _) =>
        {
            started.Add(seconds);
            adb.Files[remote] = TimeSpan.FromMinutes(1);
            return recorder ?? new Recorder();
        }), adb, started);
    }
    private static readonly string Videos = Path.Join(TestPaths.Transfers, "videos");
    private static string Capture(NativeEngine engine, string action, int? seconds = null, string? dest = null)
    {
        var args = new JsonObject { ["action"] = action };
        if (action != "stop" || dest is not null)
            (args["dest"], args["name"], args["confirm"]) = (dest ?? Videos, Guid.NewGuid().ToString("N"), true);
        if (seconds is not null)
            args["seconds"] = seconds;
        return engine.Execute("capture", args)["content"]![0]!["text"]!.ToString();
    }

    [Fact]
    public void AVideoGoesPastThreeMinutesUpToHalfAnHour()
    {
        foreach (var (asked, given) in new (int?, int)[] { (900, 900), (90_000, 1800), (null, 180) })
        {
            var (engine, _, started) = Start();
            Assert.Contains($"at most {given}s", Capture(engine, "start", asked));
            Assert.Equal([given], started);
            Assert.Contains("Video saved", Capture(engine, "stop"));
        }
    }

    private static T As<T>(string session, Func<T> call)
    {
        var before = NativeSafety.Session.Value;
        NativeSafety.Session.Value = session;
        try
        {
            return call();
        }
        finally { NativeSafety.Session.Value = before; }
    }

    /// <summary>A finished video that its client never came for refused every other one, for 27 minutes or without end.</summary>
    [Theory]
    [InlineData("stop")]
    [InlineData("discard")]
    public void AFinishedVideoLeavesRoomForAnotherAndStaysItsClients(string late)
    {
        var first = new Recorder();
        List<Recorder> recorders = [first, new()];
        var adb = new Adb();
        var engine = new NativeEngine(adb, new Phone(adb), Path.Join(TestPaths.Root, "video-" + Guid.NewGuid().ToString("N")), null, (remote, _, _) =>
        {
            adb.Files[remote] = TimeSpan.FromMinutes(1);
            return recorders[adb.Files.Count == 1 && first.HasExited ? 1 : 0];
        });
        string? binned = null;
        engine.Recycle = path =>
        {
            binned = path;
            return true;
        };
        As("s1", () => Capture(engine, "start", 30));
        // Still recording: never touched.
        Assert.Contains("is recording", As("s2", () => Assert.Throws<InvalidOperationException>(() => Capture(engine, "start", 30)).Message));
        (first.HasExited, first.ExitCode) = (true, 0);
        recorders[0] = recorders[1];
        Assert.Contains("Video started", As("s2", () => Capture(engine, "start", 30)));
        var remote = Assert.Single(adb.Files.Keys);  // the first one left the phone
        var told = As("s1", () => engine.Execute("capture", new JsonObject { ["action"] = late }))["content"]![0]!["text"]!.ToString();
        var saved = Regex.Match(told, @"\S+\.mp4").Value;
        Assert.True(File.Exists(saved), told);
        Assert.Equal(late == "discard" ? saved : null, binned);
        // The new one goes on, and its own client collects it.
        Assert.Equal(remote, Assert.Single(adb.Files.Keys));
        Assert.Contains("Video saved", As("s2", () => Capture(engine, "stop")));
        Assert.Contains("No video recording", As("s1", () => Assert.Throws<InvalidOperationException>(() => Capture(engine, "stop")).Message));
    }

    [Fact]
    public void AFinishedVideoThatCannotBeCopiedStaysAndStillRefuses()
    {
        var recorder = new Recorder();
        var (engine, adb, started) = Start(recorder: recorder);
        As("s1", () => Capture(engine, "start", 30));
        (recorder.HasExited, recorder.ExitCode) = (true, 0);
        adb.PullsLost = 1;
        Assert.Contains("A finished video waits", As("s2", () => Assert.Throws<InvalidOperationException>(() => Capture(engine, "start", 30)).Message));
        Assert.Single(started);
        Assert.Contains("Video saved", As("s1", () => Capture(engine, "stop")));
    }

    /// <summary>The conversations of an AI app may share a session: the late stop of one is not for the recording of another.</summary>
    [Fact]
    public void ALateStopDoesNotEndTheVideoOfAnotherConversationOfTheSameClient()
    {
        var first = new Recorder();
        var (engine, adb, started) = Start(recorder: first);
        As("stateless-claude", () => Capture(engine, "start", 30));
        (first.HasExited, first.ExitCode) = (true, 0);
        Assert.Contains("Of the earlier one: Video saved", As("stateless-claude", () => Capture(engine, "start", 30)));
        Assert.Equal(2, started.Count);
        var late = As("stateless-claude", () => Capture(engine, "stop"));
        Assert.Contains("stop again if that one is yours", late);
        Assert.Single(adb.Files);
        var own = As("stateless-claude", () => Capture(engine, "stop"));
        Assert.StartsWith("Video saved", own, StringComparison.Ordinal);
        Assert.NotEqual(Regex.Match(late, @"\S+\.mp4").Value, Regex.Match(own, @"\S+\.mp4").Value);
        Assert.Empty(adb.Files);
    }

    /// <summary>The path of the earlier video was given at the start of the newer one: a discard is for neither without a word.</summary>
    [Fact]
    public void ADiscardErasesNoVideoAlreadyGivenAsSaved()
    {
        var first = new Recorder();
        var (engine, adb, _) = Start(recorder: first);
        var binned = 0;
        engine.Recycle = _ => ++binned > 0;
        string Discard() => As("stateless-claude", () => Capture(engine, "discard"));
        As("stateless-claude", () => Capture(engine, "start", 30));
        (first.HasExited, first.ExitCode) = (true, 0);
        var saved = Regex.Match(As("stateless-claude", () => Capture(engine, "start", 30)), @"\S+\.mp4").Value;
        (first.HasExited, first.ExitCode) = (false, null);
        var refused = Assert.Throws<InvalidOperationException>(() => Discard()).Message;
        Assert.Contains(saved, refused);
        Assert.Contains("discard again if that one is yours", refused);
        Assert.Single(adb.Files);
        Assert.Contains("Video erased from the phone", Discard());
        Assert.Empty(adb.Files);
        Assert.Equal(0, binned);
        Assert.True(File.Exists(saved));
    }

    /// <summary>The call that waits for the end of its video is the one that collects it.</summary>
    [Fact]
    public void AVideoThatItsRecordWaitsForIsNotPutAside()
    {
        var recorder = new Recorder();
        var (engine, adb, started) = Start(recorder: recorder);
        string? other = null;
        recorder.Awaited = () =>
        {
            (recorder.HasExited, recorder.ExitCode) = (true, 0);
            other = Assert.Throws<InvalidOperationException>(() => As("s2", () => Capture(engine, "start", 30))).Message;
        };
        Assert.StartsWith("Video saved", As("s1", () => Capture(engine, "record", 30)), StringComparison.Ordinal);
        Assert.Contains("try again in a moment", other);
        Assert.Single(started);
        Assert.Empty(adb.Files);
    }

    /// <summary>Its video gone meanwhile, a record neither ends nor takes the one that another conversation of its client has started since.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARecordNeverTakesTheVideoOfAnother(bool cancelled)
    {
        var recorder = new Recorder { Ending = cancelled ? Task.FromCanceled(new CancellationToken(true)) : Task.CompletedTask };
        var (engine, adb, started) = Start(recorder: recorder);
        recorder.Awaited = () =>
        {
            Capture(engine, "discard");
            recorder.HasExited = false;
            Capture(engine, "start", 30);
        };
        var error = As("stateless-claude", () => Assert.ThrowsAny<Exception>(() => Capture(engine, "record", 30)));
        Assert.Equal(cancelled, error is OperationCanceledException);
        Assert.Equal(2, started.Count);
        Assert.Single(adb.Files);
        Assert.StartsWith("Video saved", As("stateless-claude", () => Capture(engine, "stop")), StringComparison.Ordinal);
    }

    /// <summary>A video of half an hour takes minutes to copy: the call that finds it in its way does not hold the phone so long.</summary>
    [Fact]
    public void ALongCopyIsLeftToTheClientOfTheVideo()
    {
        var recorder = new Recorder();
        var adb = new Adb();
        var phone = new Phone(adb);
        var engine = new NativeEngine(adb, phone, Path.Join(TestPaths.Root, "video-" + Guid.NewGuid().ToString("N")), null, (remote, _, _) =>
        {
            adb.Files[remote] = TimeSpan.FromMinutes(1);
            return recorder;
        })
        { AsideCopy = TimeSpan.FromMilliseconds(500) };
        As("s1", () => Capture(engine, "start", 30));
        (recorder.HasExited, recorder.ExitCode) = (true, 0);
        var pulls = 0;
        adb.Pulling = target =>
        {
            pulls++;
            var until = Stopwatch.StartNew();
            for (var size = 1; !NativeSafety.Cancellation.Value.IsCancellationRequested && until.Elapsed < TimeSpan.FromSeconds(6); size++)
            {
                File.WriteAllText(target, new string('x', size));
                Thread.Sleep(50);
            }
            NativeSafety.Cancellation.Value.ThrowIfCancellationRequested();
        };
        for (var i = 0; i < 2; i++)
            Assert.Contains("A finished video waits", As("s2", () => Assert.Throws<InvalidOperationException>(() => Capture(engine, "start", 30)).Message));
        Assert.Equal(1, pulls);
        adb.Pulling = null;
        Assert.StartsWith("Video saved", As("s1", () => Capture(engine, "stop")), StringComparison.Ordinal);
    }

    /// <summary>The recorder ended between the list of processes and its signal: the video, whole, was erased.</summary>
    [Fact]
    public void AStopThatFindsTheRecorderJustGoneSavesTheVideo()
    {
        var (engine, adb, _) = Start();
        adb.OnPhone = true;
        Capture(engine, "start", 30);
        adb.Sent = command =>
        {
            if (command != "kill -2 4242")
                return;
            adb.OnPhone = false;
            throw new AdbFailure(1, "/system/bin/sh: kill: 4242: No such process");
        };
        Assert.Contains("Video saved", Capture(engine, "stop"));
    }

    /// <summary>An update stopped the shared server as soon as no call ran: a video being recorded was lost to its client.</summary>
    [Fact]
    public async Task ARestartRequestWaitsForTheVideo()
    {
        string[] variables = ["NEXUS_MCP_TOKEN_FILE", "NEXUS_ANDROID_RESTART_REQUEST"];
        var saved = variables.Select(Environment.GetEnvironmentVariable).ToArray();
        var folder = Path.Join(TestPaths.Root, "video-restart-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var (token, request) = (Path.Join(folder, "token.txt"), Path.Join(folder, "restart.request"));
        File.WriteAllText(token, "synthetic-video-token");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        try
        {
            Environment.SetEnvironmentVariable(variables[0], token);
            Environment.SetEnvironmentVariable(variables[1], request);
            var (engine, _, _) = Start();
            Capture(engine, "start", 600);
            File.WriteAllText(request, "force");
            var running = new McpServer(engine).RunHttpAsync(0, stop.Token);
            await Task.Delay(3000, stop.Token);
            Assert.False(File.Exists(request));
            Assert.False(running.IsCompleted, "server stopped under a video");
            Assert.Contains("Video saved", Capture(engine, "stop"));
            await running.WaitAsync(TimeSpan.FromSeconds(10), stop.Token);
        }
        finally
        {
            stop.Cancel();
            for (var i = 0; i < variables.Length; i++)
                Environment.SetEnvironmentVariable(variables[i], saved[i]);
        }
    }

    [Fact]
    public void ALongVideoIsRefusedByAnOlderAndroidOrAFullPhone()
    {
        var (engine, adb, started) = Start();
        adb.Help = ShortHelp;
        Assert.Contains("180 s at most per video (longer ones need Android 14)", Assert.Throws<InvalidOperationException>(() => Capture(engine, "start", 600)).Message);
        adb.Help = LongHelp;
        adb.FreeKb = 500_000;
        Assert.Contains("Not enough free space", Assert.Throws<InvalidOperationException>(() => Capture(engine, "start", 600)).Message);
        // record keeps the client waiting for its whole length.
        Assert.Contains("start (up to 1800 s), then stop", Assert.Throws<ArgumentException>(() => Capture(engine, "record", 600)).Message);
        Assert.Empty(started);
        // The usual length asks for none of this.
        adb.Help = ShortHelp;
        Capture(engine, "start", 180);
        Assert.Equal([180], started);
        Capture(engine, "stop");
    }

    [Fact]
    public void AVideoWhoseCopyFailsStaysOnThePhoneForAnotherStop()
    {
        var (engine, adb, _) = Start();
        Capture(engine, "start", 600);
        adb.Commands.Clear();
        adb.PullsLost = 1;
        Assert.Contains("still on the phone: capture(action=stop) tries again", Assert.Throws<IOException>(() => Capture(engine, "stop")).Message);
        var pull = adb.Commands.Single(c => c.StartsWith("pull ", StringComparison.Ordinal)).Split(' ', 3);
        Assert.Equal(pull[1], Assert.Single(adb.Files).Key);
        Assert.False(File.Exists(pull[2]), "half a video left on the PC");
        Assert.Contains("Video saved", Capture(engine, "stop"));
        Assert.Contains("rm -f " + pull[1], adb.Commands);
        Assert.Contains("No video recording", Assert.Throws<InvalidOperationException>(() => Capture(engine, "stop")).Message);
    }

    [Fact]
    public void AStartErasesOnlyVideosLeftForADay()
    {
        // Two servers on one phone (Claude and Codex, or this PC and another): the first one's video ended by itself.
        var recorder = new Recorder();
        var (claude, first, _) = Start(recorder: recorder);
        Capture(claude, "start", 180);
        recorder.HasExited = true;
        var finished = Assert.Single(first.Files).Key;
        const string Left = "/data/local/tmp/nexus-record-0123456789abcdef0123456789abcdef.mp4";
        first.Files[Left] = TimeSpan.FromHours(25);
        var (codex, second, _) = Start(new Adb(first.Files));
        Capture(codex, "start", 30);
        Assert.DoesNotContain(Left, first.Files.Keys);
        Assert.Contains(finished, first.Files.Keys);
        Assert.Contains("Video saved", Capture(claude, "stop"));
        Capture(codex, "stop");
        Assert.Empty(first.Files);
        // One recording at a time, and nothing erased under it.
        first.Files[Left] = TimeSpan.FromHours(25);
        second.Recording = "4242";
        Assert.Contains("Another screenrecord is active; nothing started", Assert.Throws<InvalidOperationException>(() => Capture(codex, "start", 30)).Message);
        Assert.Contains(Left, first.Files.Keys);
    }

    [Fact]
    public void ACopyThatCannotSucceedIsSentElsewhereOrGivenUp()
    {
        var (engine, adb, _) = Start();
        Capture(engine, "start", 30);
        adb.PullsLost = 3;  // the copy that the next start tries too
        Assert.Throws<IOException>(() => Capture(engine, "stop"));
        var waiting = Assert.Throws<InvalidOperationException>(() => Capture(engine, "start", 30)).Message;
        Assert.Contains("A finished video waits", waiting);
        Assert.Contains("action=discard", waiting);
        // The folder has gone and its name is taken by a file: the reason is told, not the clean-up's own failure.
        var other = Path.Join(TestPaths.Transfers, "videos-" + Guid.NewGuid().ToString("N"));
        Assert.Contains("still on the phone", Assert.Throws<IOException>(() => Capture(engine, "stop", dest: other)).Message);
        Directory.Delete(other, true);
        File.WriteAllText(other, "");
        // The clean-up alone would fail with a DirectoryNotFoundException.
        Assert.IsType<IOException>(Assert.Throws<IOException>(() => Capture(engine, "stop")).InnerException);
        Assert.Single(adb.Files);
        var last = Path.Join(TestPaths.Transfers, "videos-" + Guid.NewGuid().ToString("N"));
        Assert.Contains("Video saved: " + last, Capture(engine, "stop", dest: last));

        Capture(engine, "start", 30);
        adb.PullsLost = 1;
        Assert.Throws<IOException>(() => Capture(engine, "stop"));
        Assert.Contains("erased from the phone, nothing saved", Capture(engine, "discard"));
        Assert.Empty(adb.Files);

        // Erased from the phone by someone else: nothing to wait for.
        Capture(engine, "start", 30);
        adb.Files.Clear();
        Assert.Contains("no longer on the phone", Assert.ThrowsAny<IOException>(() => Capture(engine, "stop")).Message);
        Capture(engine, "start", 30);
        Capture(engine, "stop");
    }

    [Fact]
    public void ACopyThatReceivesNothingOrIsCancelledFreesThePhone()
    {
        var (engine, adb, _) = Start();
        engine.CopyStall = TimeSpan.FromMilliseconds(600);
        Capture(engine, "start", 1800);
        // As adb.exe does on a link that hangs without closing.
        adb.Pulling = target =>
        {
            File.WriteAllText(target, "a first piece");
            if (!NativeSafety.Cancellation.Value.WaitHandle.WaitOne(20_000))
                throw new TimeoutException("the copy was left to run");
            throw new IOException("ADB call cancelled during transport");
        };
        var clock = Stopwatch.StartNew();
        Assert.EndsWith("Nothing arrived for 0.6 s", Assert.Throws<IOException>(() => Capture(engine, "stop")).Message);
        Assert.InRange(clock.Elapsed.TotalSeconds, 0.6, 10);

        // The client gives up during a copy that would go on.
        engine.CopyStall = TimeSpan.FromMinutes(1);
        using var client = new CancellationTokenSource(700);
        var previous = NativeSafety.Cancellation.Value;
        NativeSafety.Cancellation.Value = client.Token;
        clock.Restart();
        try
        {
            Assert.Contains("still on the phone", Assert.Throws<IOException>(() => Capture(engine, "stop")).Message);
        }
        finally { NativeSafety.Cancellation.Value = previous; }
        Assert.InRange(clock.Elapsed.TotalSeconds, 0.5, 10);
        // A slow copy that goes on is left to end.
        engine.CopyStall = TimeSpan.FromMilliseconds(600);
        adb.Pulling = target =>
        {
            for (var i = 1; i <= 8; i++)
            {
                File.WriteAllText(target, new string('x', i));
                Thread.Sleep(200);
            }
        };
        Assert.Contains("Video saved", Capture(engine, "stop"));
    }

    [Fact]
    public void ALongVideoKeepsItsSilentSessionOpen()
    {
        var (engine, _, _) = Start();
        var server = new McpServer(engine);
        var now = DateTimeOffset.UtcNow;
        var (filming, silent) = (server.OpenSession(), server.OpenSession());
        var previous = NativeSafety.Session.Value;
        NativeSafety.Session.Value = filming;
        try
        {
            Capture(engine, "start", 1800);
            // Another client connects at the 28th minute, then 25 minutes after the end of the video.
            Assert.Equal([silent], server.StaleSessions(now.AddMinutes(28)));
            Assert.Equal([silent], server.StaleSessions(now.AddMinutes(55)));
            // Nobody came for it in the time any session is given.
            Assert.Contains(filming, server.StaleSessions(now.AddMinutes(58)));
            Capture(engine, "stop");
            Assert.Contains(filming, server.StaleSessions(now.AddMinutes(28)));
        }
        finally { NativeSafety.Session.Value = previous; }
    }

    [Fact]
    public void AMissedReadOfTheForegroundIsForgivenForFiveSeconds()
    {
        static bool Discarded(NativeEngine engine) => Record.Exception(() => Capture(engine, "stop")) is InvalidOperationException { Message: var why } && why.Contains("discarded", StringComparison.Ordinal);
        const string App = "mCurrentFocus=Window{1 u0 com.example.app/.Main}";
        // Two reads in a row fail, as on a Wi-Fi dropout.
        var (engine, adb, _) = Start();
        var reads = 0;
        adb.Front = () => ++reads is 2 or 3 ? throw new TimeoutException("fixture") : App;
        Capture(engine, "start", 60);
        Assert.True(SpinWait.SpinUntil(() => reads >= 5, 10_000));
        Assert.False(Discarded(engine));

        // The link stays down, and adb has ended here with an error: the phone may go on recording, unwatched.
        var recorder = new Recorder();
        (engine, adb, _) = Start(recorder: recorder);
        var down = false;
        adb.Front = () => Volatile.Read(ref down) ? throw new IOException("ADB transport lost") : App;
        Capture(engine, "start", 60);
        (recorder.ExitCode, recorder.HasExited) = (255, true);
        Volatile.Write(ref down, true);
        Thread.Sleep(3000);
        Assert.Single(adb.Files);
        Assert.True(SpinWait.SpinUntil(() => adb.Files.Count == 0, 10_000), "recorded unwatched for more than 5 s");
        Assert.True(Discarded(engine));

        // A protected app is never forgiven.
        (engine, adb, _) = Start();
        Capture(engine, "start", 60);
        adb.Front = () => "mCurrentFocus=Window{1 u0 com.revolut.revolut/.Main}";
        Assert.True(SpinWait.SpinUntil(() => adb.Files.Count == 0, 2000));
        Assert.True(Discarded(engine));
    }

    private const string App = "mCurrentFocus=Window{1 u0 com.example.app/.Main}";
    private const string Bank = "mCurrentFocus=Window{1 u0 com.revolut.revolut/.Main}";
    private static void AssertDiscarded(NativeEngine engine, Adb adb)
    {
        Assert.Contains("discarded", Assert.ThrowsAny<Exception>(() => Capture(engine, "stop")).Message);
        lock (adb.Commands)
            Assert.DoesNotContain(adb.Commands, c => c.StartsWith("pull ", StringComparison.Ordinal));
        Assert.Empty(adb.Files);
    }
    /// <summary>Waits for the watch to read the foreground <paramref name="times"/> times more.</summary>
    private static void Watched(Adb adb, int times = 2)
    {
        int Reads()
        {
            lock (adb.Commands)
                return adb.Commands.Count(c => c == "dumpsys window");
        }
        var before = Reads();
        Assert.True(SpinWait.SpinUntil(() => Reads() >= before + times, 5000), "the foreground is no longer watched");
    }

    // The app of the lower half has no focus line of its own (Android 13 and 17, read on real screens).
    private static string Split(params string[] windows) => App + "\n" + Windows.Display + Windows.StatusBar + Windows.Of("com.example.app") + string.Concat(windows) + Windows.End;

    private static string Android80(string window) => Regex.Replace(window, @"[^\n]*(?:isOnScreen|isVisible)=\w+\n", "");

    [Fact]
    public void AScreenshotOfAProtectedAppShownWithoutTheFocusAsksConfirm()
    {
        var (engine, adb, _) = Start();
        adb.Front = () => Split(Windows.Of("com.revolut.revolut"));
        Assert.Contains("com.revolut.revolut", Assert.ThrowsAny<InvalidOperationException>(() => engine.Execute("capture", new() { ["action"] = "screenshot" })).Message);
        foreach (var unread in new Func<string>[] { () => "mCurrentFocus=null", () => throw new TimeoutException("fixture") })
        {
            adb.Front = unread;
            Assert.Contains("could not be read", Assert.ThrowsAny<InvalidOperationException>(() => engine.Execute("capture", new() { ["action"] = "screenshot" })).Message);
        }
        adb.Front = () => Split(Windows.Of("com.example.other"));
        Assert.DoesNotContain("confirm", Record.Exception(() => engine.Execute("capture", new() { ["action"] = "screenshot" }))?.Message ?? "");
    }

    [Fact]
    public void AProtectedAppShownWithoutTheFocusDiscardsTheVideo()
    {
        const string Revolut = "com.revolut.revolut", Wallet = "com.samsung.android.spay";
        foreach (var (name, window, kept) in new[]
        {
            ("other half of a split screen", Windows.Of(Revolut), false),
            ("its dialog", Windows.Of(Revolut, "APPLICATION", 300, 200), false),
            ("its menu", Windows.Of(Revolut, "APPLICATION_PANEL", 300, 200), false),
            ("its menu, numbered", Windows.Of(Revolut, "1000", 300, 200), false),
            ("small floating window or picture-in-picture", Windows.Of(Revolut, w: 300, h: 200), false),
            ("still drawn while it closes", Windows.Of(Revolut, visible: false), false),
            ("types numbered by an older Android", Windows.Of(Revolut, "1", 300, 200), false),
            ("large overlay", Windows.Of(Wallet, "2634", 1200, 900), false),
            ("overlay of unknown size", Windows.Of(Wallet, "APPLICATION_OVERLAY", -1, -1), false),
            ("handle of the Samsung Wallet", Windows.Of(Wallet, "2634", 559, 67), true),
            ("small overlay", Windows.Of(Wallet, "APPLICATION_OVERLAY", 559, 67), true),
            ("same handle, with a tiny second display", "  Display: mDisplayId=1\n    init=260x512 cur=260x512 app=260x512\n" + Windows.Of(Wallet, "2634", 559, 67), true),
            ("large overlay of a tiny second display", "  Display: mDisplayId=1\n    init=260x512 cur=260x512 app=260x512\n" + Windows.Of(Wallet, "2634", 260, 400, display: 1), false),
            ("overlay on a display of unknown size", Windows.Of(Wallet, "2634", 559, 67, display: 7), false),
            ("open but hidden", Windows.Of(Revolut, visible: false, drawn: false), true),
            ("open but hidden, before lines about other windows", Windows.Of(Revolut, visible: false, drawn: false) + "\n  Hiding System Alert Windows:\n  #0 Window{1a u0 X}\n    isVisible=true", true),
            ("on Android 8.0", Android80(Windows.Of(Revolut)), false),
            ("hidden on Android 8.0", Android80(Windows.Of(Revolut, visible: false, drawn: false)).Replace("isReadyForDisplay()=true", "isReadyForDisplay()=false", StringComparison.Ordinal), true),
            ("an ordinary app", Windows.Of("com.example.other"), true),
        })
        {
            // Refused at the start, before anything is recorded.
            var (engine, adb, started) = Start();
            adb.Front = () => Split(window);
            var refusal = Record.Exception(() => Capture(engine, "start", 60));
            Assert.True(refusal is null == kept, name + " at the start: " + refusal?.Message);
            Assert.Equal(kept ? 1 : 0, started.Count);
            Assert.True(kept || refusal!.Message.Contains("is on the screen", StringComparison.Ordinal), refusal?.Message);

            // Shown later, while the video runs.
            (engine, adb, _) = Start();
            Capture(engine, "start", 60);
            adb.Front = () => Split(window);
            if (kept)
            {
                Watched(adb);
                Assert.Contains("Video saved", Capture(engine, "stop"));
            }
            else
            {
                Assert.True(SpinWait.SpinUntil(() => adb.Files.Count == 0, 3000), name + " was recorded");
                AssertDiscarded(engine, adb);
            }
        }
    }

    [Theory]
    [InlineData("mCurrentFocus=null\n  Window #0 Window{1 u0 com.example.app/.Main}:\n    package=com.example.app appop=NONE\n    isOnScreen=true\n    isVisible=true\n" + Windows.End)]
    [InlineData(App + "\nno window list")]
    // Cut before its end: the windows that follow are unknown.
    [InlineData(App + "\n  Window #0 Window{1 u0 com.example.app/.Main}:\n    package=com.example.app appop=NONE\n    isOnScreen=true\n    isVisible=true\n")]
    [InlineData(App + "\n  Window #0 Window{1 u0 com.example.app/.Main}:\n    package=com.example.app appop=NONE\n    renamed=true\n" + Windows.End)]
    [InlineData(App + "\n  Window #0 Window{1 u0 com.example.app/.Main}:\n    isOnScreen=true\n    isVisible=true\n" + Windows.End)]
    public void AVideoNeedsTheListOfWindows(string dump)
    {
        Assert.Null(NativeEngine.FilmedApps(dump));
        var (engine, adb, started) = Start();
        adb.Raw = dump;
        Assert.Contains("cannot be read", Assert.Throws<InvalidOperationException>(() => Capture(engine, "start", 60)).Message);
        Assert.Empty(started);
        (engine, adb, _) = Start();
        Capture(engine, "start", 60);
        adb.Raw = dump;
        Assert.True(SpinWait.SpinUntil(() => adb.Files.Count == 0, 3000), "recorded without knowing what shows");
        AssertDiscarded(engine, adb);
    }

    [Theory]
    // The PC sleeps until after the end of the video, which its adb saw or not; then wakes before that end.
    [InlineData(0, 3600)]
    [InlineData(255, 3600)]
    [InlineData(0, 30)]
    public void AVideoThatWentOnWhileThePcSleptIsDiscarded(int exit, int slept)
    {
        var (recorder, clock) = (new Recorder(), new PcClock());
        var (engine, adb, _) = Start(recorder: recorder);
        engine.Clock = clock;
        Capture(engine, "start", 600);
        // Put to sleep during a read of the foreground.
        using var asleep = new ManualResetEventSlim();
        using var awake = new ManualResetEventSlim();
        adb.Front = () =>
        {
            asleep.Set();
            awake.Wait(10_000, TestContext.Current.CancellationToken);
            return App;
        };
        Assert.True(asleep.Wait(5000, TestContext.Current.CancellationToken));
        clock.Sleep(slept);
        (recorder.ExitCode, recorder.HasExited) = (exit, true);
        awake.Set();
        AssertDiscarded(engine, adb);
    }

    [Fact]
    public void AVideoIsWatchedUntilItsRecorderEnds()
    {
        // The recorder's clock stops while the phone sleeps: the video ends later than expected.
        var (recorder, clock) = (new Recorder(), new PcClock());
        var (engine, adb, _) = Start(recorder: recorder);
        engine.Clock = clock;
        Capture(engine, "start", 30);
        for (var i = 0; i < 20; i++)
        {
            clock.Sleep(3);
            Watched(adb);
        }
        Assert.Contains("A video is recording", Assert.Throws<InvalidOperationException>(() => Capture(engine, "start", 30)).Message);
        adb.Front = () => Bank;
        Assert.True(SpinWait.SpinUntil(() => adb.Files.Count == 0, 5000), "a bank was recorded after the expected end");
        AssertDiscarded(engine, adb);
    }

    [Fact]
    public void ARecorderCutOffFromThePcIsStoppedOnceItsTimeIsOver()
    {
        // adb ended here with an error, the link is back, and the phone still records after the expected end.
        var (recorder, clock) = (new Recorder(), new PcClock());
        var (engine, adb, _) = Start(recorder: recorder);
        engine.Clock = clock;
        adb.OnPhone = true;
        Capture(engine, "start", 30);
        (recorder.ExitCode, recorder.HasExited) = (255, true);
        for (var i = 0; i < 25 && adb.OnPhone; i++)
        {
            clock.Sleep(3);
            SpinWait.SpinUntil(() => !adb.OnPhone, 900);
        }
        Assert.False(adb.OnPhone, "the phone goes on recording unwatched");
        Assert.Contains("Video saved", Capture(engine, "stop"));
    }

    [Fact]
    public void AVideoThatEndedLongAgoIsStillSaved()
    {
        var (recorder, clock) = (new Recorder(), new PcClock());
        var (engine, adb, _) = Start(recorder: recorder);
        engine.Clock = clock;
        Capture(engine, "start", 30);
        Watched(adb);
        (recorder.ExitCode, recorder.HasExited) = (0, true);
        Thread.Sleep(1000);
        // Neither the time that passes nor the bank opened since then changes what it shows.
        adb.Front = () => Bank;
        clock.Sleep(7200);
        Assert.Contains("Video saved", Capture(engine, "stop"));
    }

    [Fact]
    public void AForegroundReadThatTookTooLongDiscardsTheVideo()
    {
        var (engine, adb, _) = Start();
        var clock = new PcClock();
        engine.Clock = clock;
        Capture(engine, "start", 600);
        var slow = 0;
        adb.Front = () =>
        {
            if (Interlocked.Exchange(ref slow, 1) == 0)
                clock.Sleep(8);
            return App;
        };
        Assert.True(SpinWait.SpinUntil(() => adb.Files.Count == 0, 3000), "the gap was forgotten by the read that ended it");
        AssertDiscarded(engine, adb);
    }

    [Theory]
    // Each read is short enough, but the screen may have been read as it began: twice in a row, a bank fits in between.
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void ForegroundReadsCountFromTheirBeginning(int slow, bool discarded)
    {
        var (engine, adb, _) = Start();
        var clock = new PcClock();
        engine.Clock = clock;
        Capture(engine, "start", 600);
        Watched(adb);
        adb.Front = () =>
        {
            if (Interlocked.Decrement(ref slow) >= 0)
                clock.Sleep(2.9);
            return App;
        };
        if (discarded)
        {
            Assert.True(SpinWait.SpinUntil(() => adb.Files.Count == 0, 5000), "a bank may have shown for 6 s between two slow reads");
            AssertDiscarded(engine, adb);
            return;
        }
        Watched(adb, 4);
        Assert.Contains("Video saved", Capture(engine, "stop"));
    }

    [Theory]
    // The phone records until it is told to stop; the end of its file is written afterwards and shows nothing more.
    [InlineData("ps -A -o PID,ARGS", true, 300, true)]
    [InlineData("kill -2 4242", true, 300, true)]
    [InlineData("ps -A -o PID,ARGS", false, 14, false)]
    public void AStopThatReachesThePhoneTooLateDiscardsTheVideo(string during, bool recording, int slept, bool discarded)
    {
        var (engine, adb, _) = Start();
        var clock = new PcClock();
        engine.Clock = clock;
        adb.OnPhone = true;
        Capture(engine, "start", 600);
        Watched(adb);
        adb.Sent = command =>
        {
            if (command == during && adb.OnPhone == recording)
                clock.Sleep(slept);
        };
        if (discarded)
            AssertDiscarded(engine, adb);
        else
            Assert.Contains("Video saved", Capture(engine, "stop"));
    }

    [Fact]
    public void ACutOffRecorderStoppedTooLateDiscardsTheVideo()
    {
        var (recorder, clock) = (new Recorder(), new PcClock());
        var (engine, adb, _) = Start(recorder: recorder);
        engine.Clock = clock;
        adb.OnPhone = true;
        Capture(engine, "start", 30);
        (recorder.ExitCode, recorder.HasExited) = (255, true);
        // The PC sleeps while it stops what the phone still records.
        adb.Sent = command =>
        {
            if (command == "kill -2 4242")
                clock.Sleep(300);
        };
        for (var i = 0; i < 25 && adb.OnPhone; i++)
        {
            clock.Sleep(3);
            SpinWait.SpinUntil(() => !adb.OnPhone, 900);
        }
        Assert.False(adb.OnPhone, "the phone goes on recording unwatched");
        AssertDiscarded(engine, adb);
    }

    [Theory]
    [InlineData(0)]
    // adb was cut off here during the video: only the phone knows that its recorder has stopped.
    [InlineData(255)]
    public void AStoppedVideoThatWaitsForItsCopyIsNoLongerRecording(int exit)
    {
        var recorder = new Recorder();
        var (engine, adb, _) = Start(recorder: recorder);
        Capture(engine, "start", 600);
        (recorder.ExitCode, recorder.HasExited) = (exit, true);
        adb.PullsLost = 2;  // the copy that the next start tries too
        Assert.Contains("still on the phone", Assert.Throws<IOException>(() => Capture(engine, "stop")).Message);
        Assert.Contains("A finished video waits", Assert.Throws<InvalidOperationException>(() => Capture(engine, "start", 30)).Message);
        // The link is lost again, then the user opens their bank.
        adb.Down = true;
        Assert.Contains("still on the phone", Assert.Throws<IOException>(() => Capture(engine, "stop")).Message);
        adb.Down = false;
        adb.Shown = "com.revolut.revolut";
        engine.Execute("look", new JsonObject());
        Assert.Single(adb.Files);
        Assert.Contains("Video saved", Capture(engine, "stop"));
    }

    [Fact]
    public void AStopThatFindsTheWatchStuckInAReadDiscardsTheVideo()
    {
        var (engine, adb, _) = Start();
        Capture(engine, "start", 600);
        using var stuck = new ManualResetEventSlim();
        using var answered = new ManualResetEventSlim();
        adb.Front = () =>
        {
            stuck.Set();
            answered.Wait(20_000, TestContext.Current.CancellationToken);
            return App;
        };
        Assert.True(stuck.Wait(5000, TestContext.Current.CancellationToken));
        AssertDiscarded(engine, adb);
        answered.Set();
    }

    [Fact]
    public void AFileCreatedDuringTheVideoIsNeitherOverwrittenNorErased()
    {
        var (engine, adb, _) = Start();
        var folder = Path.Join(TestPaths.Transfers, "videos-" + Guid.NewGuid().ToString("N"));
        engine.Execute("capture", new JsonObject { ["action"] = "start", ["seconds"] = 30, ["dest"] = folder, ["name"] = "scene", ["confirm"] = true });
        var own = Path.Join(folder, "scene.mp4");
        File.WriteAllText(own, "the user's own");
        adb.Pulling = target => File.WriteAllText(target, "the video");
        adb.PullsLost = 1;
        Assert.Contains("still on the phone", Assert.Throws<IOException>(() => Capture(engine, "stop")).Message);
        Assert.Equal([own], Directory.GetFiles(folder));
        Assert.Equal("the user's own", File.ReadAllText(own));
        Assert.EndsWith("scene (1).mp4", Capture(engine, "stop"));
        Assert.Equal("the user's own", File.ReadAllText(own));
        Assert.Equal("the video", File.ReadAllText(Path.Join(folder, "scene (1).mp4")));
    }

    [Fact]
    public void ADiscardedVideoIsStoppedAsSoonAsThePhoneAnswersAgain()
    {
        var (engine, adb, _) = Start();
        engine.Clock = new PcClock();
        adb.OnPhone = true;
        Capture(engine, "start", 600);
        Watched(adb);
        adb.Down = true;
        ((PcClock)engine.Clock).Sleep(6);
        Thread.Sleep(2500);
        Assert.True(adb.OnPhone);
        // Another call is answered at once meanwhile.
        adb.Down = false;
        var clock = Stopwatch.StartNew();
        engine.Execute("look", new JsonObject());
        Assert.True(clock.Elapsed.TotalSeconds < 3, "the clean-up held another call");
        Assert.True(SpinWait.SpinUntil(() => !adb.OnPhone && adb.Files.Count == 0, 6000), "the phone goes on recording a discarded video");
        AssertDiscarded(engine, adb);
    }

    [Theory]
    [InlineData("bank", "a protected app or site appeared: com.revolut.revolut", "protected app or site")]
    [InlineData("bank seen by a look", "a protected app or site appeared: com.revolut.revolut", "protected app or site")]
    [InlineData("no list of windows", "the apps on the screen could not be read", "apps unreadable")]
    [InlineData("helper down", "the apps on the screen could not be read", "apps unreadable")]
    [InlineData("helper down, stopped at once", "the apps on the screen could not be read", "apps unreadable")]
    [InlineData("helper reports the link", "the link to the phone was lost for more than 5 s", "link lost")]
    [InlineData("PC asleep", "nobody checked the screen for more than 5 s", "unwatched")]
    [InlineData("watch stuck", "nobody checked the screen for more than 5 s", "unwatched")]
    [InlineData("link lost", "the link to the phone was lost for more than 5 s", "link lost")]
    [InlineData("link still lost", "the link to the phone was lost for more than 5 s", "link lost")]
    [InlineData("late stop", "the stop reached the phone too late", "stopped too late")]
    [InlineData("late end", "the stop reached the phone too late", "stopped too late")]
    public void ADiscardedVideoSaysWhy(string what, string told, string logged)
    {
        var home = Journal.JournalTests.WithJournal(_ =>
        {
            var (recorder, clock) = (new Recorder(), new PcClock());
            var (engine, adb, _) = Start(recorder: recorder);
            engine.Clock = clock;
            adb.OnPhone = true;
            Capture(engine, "start", 30);
            Watched(adb);
            using var answered = new ManualResetEventSlim();
            var slept = 0;
            switch (what)
            {
                case "bank":
                    adb.Front = () => Bank;
                    break;
                case "bank seen by a look":
                    adb.Shown = "com.revolut.revolut";
                    engine.Execute("look", new JsonObject());
                    break;
                case "no list of windows":
                    adb.Raw = "mCurrentFocus=null";
                    break;
                case "helper down" or "helper reports the link" or "helper down, stopped at once":
                    adb.HelperFails = what == "helper reports the link" ? () => new InvalidOperationException("adb: device offline")
                        : () => new IOException("Phone helper closed the link without answering");
                    adb.Front = () => "mCurrentFocus=Window{1 u0 com.android.chrome/.Main}";
                    Watched(adb, 3);
                    // Forgiven at first, like any missed read.
                    Assert.Single(adb.Files);
                    clock.Sleep(6);
                    break;
                case "PC asleep":
                    adb.Front = () =>
                    {
                        if (Interlocked.Exchange(ref slept, 1) == 0)
                            clock.Sleep(3600);
                        return App;
                    };
                    break;
                case "watch stuck":
                    adb.Front = () =>
                    {
                        answered.Wait(20_000, TestContext.Current.CancellationToken);
                        return App;
                    };
                    Watched(adb, 1);
                    break;
                case "link lost" or "link still lost":
                    adb.Down = true;
                    Watched(adb);
                    clock.Sleep(6);
                    adb.Down = what == "link still lost";
                    break;
                case "late stop":
                    adb.Sent = command =>
                    {
                        if (command == "kill -2 4242")
                            clock.Sleep(300);
                    };
                    break;
                default:
                    // adb was cut off here: the watch itself stops the phone, once the time of the video is over.
                    (recorder.ExitCode, recorder.HasExited) = (255, true);
                    adb.Sent = command =>
                    {
                        if (command == "kill -2 4242")
                            clock.Sleep(300);
                    };
                    for (var i = 0; i < 25 && adb.OnPhone; i++)
                    {
                        clock.Sleep(3);
                        SpinWait.SpinUntil(() => !adb.OnPhone, 900);
                    }
                    break;
            }
            if (what is not ("watch stuck" or "helper down, stopped at once" or "link still lost" or "late stop"))
                Assert.True(SpinWait.SpinUntil(() => adb.Files.Count == 0, 6000), "not discarded");
            if (what == "link still lost")
                Thread.Sleep(1000);
            // Only the first reason counts: by now the stop comes too late as well.
            if (what != "late stop")
                clock.Sleep(300);
            var error = Assert.ThrowsAny<Exception>(() => Capture(engine, "stop"));
            answered.Set();
            Assert.StartsWith("Video discarded because " + told, error.Message, StringComparison.Ordinal);
            if (what == "link still lost")
                Assert.Contains("ADB transport lost", error.Message, StringComparison.Ordinal);
        });
        AssertLogged(home, logged);
    }
    [Theory]
    [InlineData("stop", 0)]
    [InlineData("discard", 0)]
    // The phone's recorder ends by itself before the link is back: nobody watched its end.
    [InlineData("stop", 1)]
    public void AStopThatThePhoneDoesNotAnswerIsToldAndTriedAgain(string action, int ended)
    {
        AssertLogged(Journal.JournalTests.WithJournal(_ =>
        {
            var recorder = new Recorder();
            var (engine, adb, _) = Start(recorder: recorder);
            adb.OnPhone = true;
            Capture(engine, "start", 600);
            Watched(adb);
            // The link drops as the stop leaves, long before the watch would give up.
            adb.Sent = command =>
            {
                if (command == "ps -A -o PID,ARGS")
                {
                    adb.Down = true;
                    throw new IOException("ADB transport lost");
                }
            };
            var error = Assert.Throws<IOException>(() => Capture(engine, action)).Message;
            Assert.Contains("ADB transport lost", error, StringComparison.Ordinal);
            if (action == "stop")
            {
                Assert.StartsWith("Video discarded because the phone did not answer the stop (link lost)", error, StringComparison.Ordinal);
                Assert.Contains("capture(action=stop) again", error, StringComparison.Ordinal);
                Assert.DoesNotContain("5 s", error, StringComparison.Ordinal);
            }
            else
                Assert.Contains("capture(action=discard) again", error, StringComparison.Ordinal);
            Assert.True(adb.OnPhone);
            Assert.Contains("stop it first", Assert.Throws<InvalidOperationException>(() =>
            {
                (adb.Down, adb.Sent) = (false, null);
                Capture(engine, "start", 30);
            }).Message, StringComparison.Ordinal);
            if (ended == 1)
                (recorder.ExitCode, recorder.HasExited, adb.OnPhone) = (0, true, false);
            if (action == "discard")
                Assert.Contains("erased from the phone", Capture(engine, "discard"), StringComparison.Ordinal);
            else
                AssertDiscarded(engine, adb);
            Assert.False(adb.OnPhone, "the phone goes on recording");
            Assert.Empty(adb.Files);
            Assert.Contains("No video recording", Assert.Throws<InvalidOperationException>(() => Capture(engine, "stop")).Message, StringComparison.Ordinal);
        }), "link lost");
    }

    [Fact]
    public void AStopWithTheLinkAlreadyDownIsToldToo()
    {
        AssertLogged(Journal.JournalTests.WithJournal(_ =>
        {
            var (engine, adb, _) = Start();
            adb.OnPhone = true;
            Capture(engine, "start", 600);
            Watched(adb);
            adb.Down = true;
            Assert.StartsWith("Video discarded because the phone did not answer the stop (link lost)", Assert.Throws<IOException>(() => Capture(engine, "stop")).Message, StringComparison.Ordinal);
            adb.Down = false;
            AssertDiscarded(engine, adb);
            Assert.False(adb.OnPhone);
        }), "link lost");
    }
    /// <summary>One line for the video, and never the app.</summary>
    private static void AssertLogged(string home, string reason)
    {
        var log = File.ReadAllLines(Path.Join(home, "profile", ".nexus", "nexus-android", "engine.log"));
        Assert.EndsWith("video discarded: " + reason, Assert.Single(log, l => l.Contains("video discarded: ", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.DoesNotContain("revolut", string.Join('\n', log), StringComparison.Ordinal);
    }

    [Fact]
    public void AVideoThatNoStopEndsLogsItsReasonToo()
    {
        AssertLogged(Journal.JournalTests.WithJournal(_ =>
        {
            var (engine, _, _) = Start(recorder: new Recorder { HasExited = true, ExitCode = 1 });
            Assert.Contains("screenrecord failed", Assert.Throws<IOException>(() => Capture(engine, "start", 30)).Message);
        }), "recorder failed");
        AssertLogged(Journal.JournalTests.WithJournal(_ =>
        {
            var (engine, adb, _) = Start(recorder: new Recorder { Ending = Task.FromCanceled(new CancellationToken(true)) });
            Assert.ThrowsAny<OperationCanceledException>(() => Capture(engine, "record", 30));
            Assert.Empty(adb.Files);
        }), "abandoned by its client");
    }
}

/// <summary>Alone: it lends its own standard input to the children of this process.</summary>
[CollectionDefinition(nameof(VideoInputTests), DisableParallelization = true)]
[Collection(nameof(VideoInputTests))]
public sealed class VideoInputTests
{
    [DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetStdHandle(int which);
    [DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool SetStdHandle(int which, nint handle);

    private sealed class ReadingAdb(string path) : AdbClient(path, ConnectionFixtureState.New())
    {
        public override string Shell(string command, int timeoutMs = 15000) => "";
        public void Select() => SelectedSerial = "fixture-device";
    }

    [Fact]
    public void NoAdbEverReadsTheServersOwnInput()
    {
        // An "adb" that ends once its input does, as adb shell passes its input on to the phone. The server's input is a
        // pipe that stays open, as a stdio client's.
        var fake = Path.Join(TestPaths.Root, "reading-adb.cmd");
        File.WriteAllText(fake, "@findstr x\r\n@exit /b 0\r\n");
        using var client = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.Out, HandleInheritability.Inheritable);
        var own = GetStdHandle(-10);
        var adb = new ReadingAdb(fake);
        adb.Select();
        Assert.True(SetStdHandle(-10, client.ClientSafePipeHandle.DangerousGetHandle()));
        try
        {
            using (var recorder = new AdbVideoRecorder(adb, "/data/local/tmp/nexus-record-x.mp4", 1, 1080, 1920))
                Ends("the recorder", recorder.WaitForExit, recorder.Kill);
            // scrcpy (zoom), then every call that waits for its answer.
            using (var scrcpy = adb.StartShell("app_process"))
                Ends("scrcpy", scrcpy.WaitForExit, scrcpy.Kill);
            adb.RunAdbArgs(["shell", "id"], 10_000);
            adb.RunAdb("shell id", 10_000);
            adb.ExecOut("id", 10_000);
        }
        finally { SetStdHandle(-10, own); }
    }
    private static void Ends(string what, Func<int, bool> wait, Action<bool> kill)
    {
        var ended = wait(10_000);
        if (!ended)
            kill(true);
        Assert.True(ended, what + " is reading the server's input");
    }

    [Fact]
    public void AdbIsStartedInOnePlaceOnly()
    {
        static string Native([System.Runtime.CompilerServices.CallerFilePath] string source = "") => Path.GetFullPath(Path.Join(Path.GetDirectoryName(source)!, "..", "native"));
        var sources = Directory.EnumerateFiles(Native(), "*.cs").SelectMany(f => File.ReadLines(f).Where(l => l.Contains("Process.Start(", StringComparison.Ordinal)).Select(l => Path.GetFileName(f))).Order(StringComparer.Ordinal);
        // Setup runs the AI apps' own command lines, never adb.
        Assert.Equal(["AdbAndQuery.cs", "Setup.cs"], sources);
    }
}
