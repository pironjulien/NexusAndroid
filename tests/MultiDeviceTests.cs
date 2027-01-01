using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NexusAndroid.Tests.Connection;

namespace NexusAndroid.Tests;

/// <summary>Two phones on ADB at once (the registered one and another): before the device argument, every call went to
/// the registered phone and the other could not be reached at all.</summary>
public sealed class MultiDeviceTests
{
    private const string Boot = "00000000-0000-0000-0000-000000000002";

    private static FakeAdb TwoPhones()
    {
        var adb = new FakeAdb { State = new JsonObject { ["serialno"] = "MY-HARDWARE", ["usb"] = "MY-USB" } };
        adb.Devices = [new("MY-USB", "device", "Fixture", true), new("OTHER-USB", "device", "Fixture", true)];
        adb.Ids["MY-USB"] = "MY-HARDWARE";
        adb.Ids["OTHER-USB"] = "OTHER-HARDWARE";
        adb.Names["MY-USB"] = "Main Phone";
        adb.Names["OTHER-USB"] = "Redmi A5";
        return adb;
    }

    [Fact]
    public void ANamedPhoneIsUsedForItsCallThenTheRegisteredPhoneComesBack()
    {
        var adb = TwoPhones();
        var before = adb.State.ToJsonString();
        var other = adb.ResolveDevice("redmi a5");
        Assert.Equal("OTHER-USB", other?.Serial);
        Assert.Equal("Redmi A5", other?.Name);
        adb.RequestedSerial = other!.Serial;
        Assert.True(adb.EnsureDevice());
        Assert.Equal("OTHER-USB", adb.SelectedSerial);
        // Its identity proof is accepted for this call and never replaces the registered phone.
        Assert.True(adb.EnsureDevice());
        adb.AcceptStatusObservation("OTHER-USB", "OTHER-HARDWARE", Boot);
        adb.RequestedSerial = null;
        Assert.True(adb.EnsureDevice());
        Assert.Equal("MY-USB", adb.SelectedSerial);
        Assert.Equal(before, adb.State.ToJsonString());
        Assert.Equal(0, adb.Saves);
    }

    [Fact]
    public void NamingTheRegisteredPhoneKeepsItsUsualRoute()
    {
        var adb = TwoPhones();
        Assert.Null(adb.ResolveDevice("Main Phone"));
        Assert.Null(adb.ResolveDevice(null));
        // A blank name is a mistake, never silently the registered phone.
        Assert.Throws<ArgumentException>(() => adb.ResolveDevice("   "));
    }

    /// <summary>NEXUS_ANDROID_SERIAL took the call to its own phone although the registered one was named.</summary>
    [Fact]
    public void NamingTheRegisteredPhoneWinsOverTheForcedSerial()
    {
        var adb = TwoPhones();
        adb.Forced = "OTHER-USB";
        adb.RequestedSerial = adb.ResolveDevice("Main Phone")?.Serial;
        Assert.True(adb.EnsureDevice());
        Assert.Equal("MY-USB", adb.SelectedSerial);
        adb.Forced = "MY-USB";
        Assert.Null(adb.ResolveDevice("Main Phone"));
    }

    [Fact]
    public void NamesMatchWithoutAccentsCaseOrSpaces()
    {
        var adb = TwoPhones();
        adb.Names["OTHER-USB"] = "Téléphone Pro";
        Assert.Equal("OTHER-USB", adb.ResolveDevice("telephone pro")?.Serial);
        Assert.Equal("OTHER-USB", adb.ResolveDevice("TELEPHONEPRO")?.Serial);
    }

    [Fact]
    public void TheRegisteredPhoneStaysItselfWhenItsIdentityIsUnreadable()
    {
        var adb = TwoPhones();
        adb.Ids.Remove("MY-USB");
        var phones = adb.Phones();
        Assert.True(phones.Single(p => p.Serial == "MY-USB").Registered);
        Assert.Null(adb.ResolveDevice("MY-USB"));
    }

    [Fact]
    public void ThePhoneListNamesEachPhoneOnce()
    {
        var adb = TwoPhones();
        adb.Devices.Add(new("192.0.2.9:40000", "device", "Fixture", false));
        adb.Ids["192.0.2.9:40000"] = "OTHER-HARDWARE";
        adb.Names["192.0.2.9:40000"] = "Redmi A5";
        var list = AdbClient.Describe(adb.Phones());
        Assert.Equal(1, Regex.Count(list, "Redmi A5"));
        Assert.Contains("Redmi A5 (USB, serial OTHER-USB)", list);
    }

    [Fact]
    public void AnUnknownOrAmbiguousNameIsRefusedNeverGuessed()
    {
        var adb = TwoPhones();
        adb.Names["MY-USB"] = "Redmi Note";
        var none = Assert.Throws<IOException>(() => adb.ResolveDevice("pixel"));
        Assert.Contains("No connected phone matches", none.Message);
        Assert.Contains("Redmi A5", none.Message);
        var several = Assert.Throws<IOException>(() => adb.ResolveDevice("redmi"));
        Assert.Contains("Several phones match", several.Message);
        Assert.Null(adb.SelectedSerial);
        Assert.Equal(0, adb.Saves);
        // Its exact serial still names one.
        Assert.Equal("OTHER-USB", adb.ResolveDevice("OTHER-USB")?.Serial);
    }

    [Fact]
    public void TheSamePhoneOverUsbAndWifiIsOnePhoneUsbFirst()
    {
        var adb = TwoPhones();
        adb.Devices.Add(new("192.0.2.9:40000", "device", "Fixture", false));
        adb.Ids["192.0.2.9:40000"] = "OTHER-HARDWARE";
        adb.Names["192.0.2.9:40000"] = "Redmi A5";
        Assert.Equal("OTHER-USB", adb.ResolveDevice("Redmi A5")?.Serial);
    }

    [Fact]
    public void ARequestedPhoneThatLeftIsNeverReplacedByAnother()
    {
        var adb = TwoPhones();
        adb.RequestedSerial = "OTHER-USB";
        adb.Devices.RemoveAll(d => d.Serial == "OTHER-USB");
        var error = Assert.Throws<IOException>(() => adb.EnsureDevice());
        Assert.Contains("no longer connected", error.Message);
        Assert.Null(adb.SelectedSerial);
    }

    [Fact]
    public void AnAccordGivenForOnePhoneNeverActsOnAnother()
    {
        string Token(Action run) => Regex.Match(Assert.Throws<NativeSafety.GuardRefusal>(run).Message, "accord=([0-9a-f]{48})").Groups[1].Value;
        NativeSafety.Device.Value = "Redmi A5 (OTHER-USB)";
        try
        {
            var refusal = Assert.Throws<NativeSafety.GuardRefusal>(() => NativeSafety.Require(new JsonObject(), "send message to Bob", outward: true));
            Assert.Contains("on phone Redmi A5 (OTHER-USB)", refusal.Message);
            var token = Token(() => NativeSafety.Require(new JsonObject(), "send message to Bob", outward: true));
            NativeSafety.Device.Value = null;
            // The same words on the registered phone: the token does not apply, a new agreement is asked.
            Assert.NotEqual(token, Token(() => NativeSafety.Require(new JsonObject { ["confirm"] = true, ["accord"] = token }, "send message to Bob", outward: true)));
            NativeSafety.Device.Value = "Redmi A5 (OTHER-USB)";
            var again = Token(() => NativeSafety.Require(new JsonObject(), "send message to Bob", outward: true));
            NativeSafety.Require(new JsonObject { ["confirm"] = true, ["accord"] = again }, "send message to Bob", outward: true);
        }
        finally { NativeSafety.Device.Value = null; }
    }

    [Fact]
    public void EveryToolTakesTheDeviceArgument()
    {
        foreach (var tool in NativeSchemas.Tools().OfType<JsonObject>())
        {
            var name = tool["name"]!.ToString();
            Assert.NotNull(tool["inputSchema"]?["properties"]?["device"]);
            var args = new JsonObject { ["device"] = "Redmi A5" };
            foreach (var required in tool["inputSchema"]?["required"]?.AsArray() ?? [])
                args[required!.ToString()] = Sample(tool["inputSchema"]!["properties"]![required.ToString()]!.AsObject());
            NativeSchemas.Validate(name, args);
            args["device"] = "";
            Assert.Throws<ArgumentException>(() => NativeSchemas.Validate(name, args));
        }
    }

    [Fact]
    public void ALookOnOnePhoneNeverTargetsAnother()
    {
        var phone = new Engine.ConfiguredPhone(new JsonObject
        {
            ["xml"] = "<hierarchy><node text='Open' content-desc='' resource-id='open' package='com.example.app' class='android.widget.Button' bounds='[100,1500][500,1600]' enabled='true' clickable='true'/></hierarchy>",
            ["shell"] = new JsonObject(),
        });
        var adb = new TwoPhoneAdb(phone);
        var engine = new NativeEngine(adb, phone, Path.Join(TestPaths.Root, "multi-device-" + Guid.NewGuid().ToString("N")), () => new Engine.ConfiguredControl(phone));
        engine.Execute("look", new JsonObject());
        JsonObject Tap(string? device) => new() { ["steps"] = new JsonArray(new JsonObject { ["do"] = "tap", ["target"] = "[1]" }), ["device"] = device };
        // The [1] of the registered phone's look, sent to the other phone: refused there, nothing typed or tapped.
        var crossed = engine.Execute("act", Tap("Redmi A5")).ToJsonString();
        Assert.Contains("look again", crossed);
        Assert.DoesNotContain(adb.Sent, s => s.Serial == "other-device" && s.Command.Replace("'", "").StartsWith("input ", StringComparison.Ordinal));
        // Its own look makes its [1] valid, on that phone only.
        engine.Execute("look", new JsonObject { ["device"] = "Redmi A5" });
        engine.Execute("act", Tap("Redmi A5"));
        Assert.Contains(adb.Sent, s => s.Serial == "other-device" && s.Command.Replace("'", "") == "input tap 300 1550");
        // Back to the registered phone without naming it: its own look still stands.
        adb.Sent.Clear();
        engine.Execute("act", Tap(null));
        Assert.Contains(adb.Sent, s => s.Serial == "fixture-device" && s.Command.Replace("'", "") == "input tap 300 1550");
    }

    [Fact]
    public void AnInputOnOnePhoneIsNeverTakenForTheEchoOfATouchOnAnother()
    {
        var shell = new JsonObject { ["lastUserActivityTime"] = "lastUserActivityTime=1 (60000 ms ago)" };
        var phone = new Engine.ConfiguredPhone(new JsonObject
        {
            ["xml"] = "<hierarchy><node text='Open' content-desc='' resource-id='open' package='com.example.app' class='android.widget.Button' bounds='[100,1500][500,1600]' enabled='true' clickable='true'/></hierarchy>",
            ["shell"] = shell,
        });
        var adb = new TwoPhoneAdb(phone);
        var engine = new NativeEngine(adb, phone, Path.Join(TestPaths.Root, "multi-device-" + Guid.NewGuid().ToString("N")), () => new Engine.ConfiguredControl(phone));
        JsonObject Tap(string? device) => new() { ["steps"] = new JsonArray(new JsonObject { ["do"] = "tap", ["target"] = "Open" }), ["device"] = device };
        engine.Execute("act", Tap(null));
        Assert.Contains(adb.Sent, s => s.Serial == "fixture-device" && s.Command.Replace("'", "") == "input tap 300 1550");
        // The user touches the other phone half a second later: the agent's tap on the first one is not that touch.
        shell["lastUserActivityTime"] = "lastUserActivityTime=1 (500 ms ago)";
        var held = engine.Execute("act", Tap("Redmi A5")).ToJsonString();
        Assert.Contains("using the phone", held);
        Assert.DoesNotContain(adb.Sent, s => s.Serial == "other-device" && s.Command.Replace("'", "").StartsWith("input ", StringComparison.Ordinal));
    }

    [Fact]
    public void AnUnknownDeviceStopsTheCallBeforeAnyCommand()
    {
        var phone = new Engine.ConfiguredPhone(new JsonObject { ["xml"] = "<hierarchy/>", ["shell"] = new JsonObject() });
        var adb = new TwoPhoneAdb(phone);
        var engine = new NativeEngine(adb, phone, Path.Join(TestPaths.Root, "multi-device-" + Guid.NewGuid().ToString("N")), () => new Engine.ConfiguredControl(phone));
        var error = Assert.Throws<IOException>(() => engine.Execute("settings", new JsonObject { ["name"] = "wifi", ["value"] = "off", ["device"] = "Pixel" }));
        Assert.Contains("Main Phone", error.Message);
        // Only the read-only listing of the phones (devices, then each phone's names) ran.
        Assert.All(adb.Sent, s => Assert.True(s.Command == "devices -l" || s.Command.Contains("@@NEXUS-NAME@@", StringComparison.Ordinal), s.Command));
    }

    private static (TwoPhoneAdb Adb, NativeEngine Engine, string State) VideoEngine(Func<IVideoRecorder> recorder)
    {
        var phone = new Engine.ConfiguredPhone(new JsonObject
        {
            ["xml"] = "<hierarchy><node text='Open' content-desc='' resource-id='open' package='com.example.app' class='android.widget.Button' bounds='[100,1500][500,1600]' enabled='true' clickable='true'/></hierarchy>",
            ["shell"] = new JsonObject { ["dumpsys window"] = Windows.Behind("mCurrentFocus=Window{1 u0 com.example.app/.Main}\n  mFocusedApp=ActivityRecord{2 u0 com.example.app/.Main t1}"), ["getprop ro.serialno"] = "fixture-hardware", ["get system screen_off_timeout"] = "1800000" },
        });
        var adb = new TwoPhoneAdb(phone);
        var state = Path.Join(TestPaths.Root, "multi-device-" + Guid.NewGuid().ToString("N"));
        return (adb, new NativeEngine(adb, phone, state, () => new Engine.ConfiguredControl(phone), (remote, seconds, screen) => recorder()), state);
    }

    [Fact]
    public void AVideoKeepsCallsOnItsPhoneUntilThatPhoneLeaves()
    {
        var recorder = new RunningRecorder();
        var (adb, engine, state) = VideoEngine(() => recorder);
        var previous = NativeSafety.Session.Value;
        NativeSafety.Session.Value = "video-" + Guid.NewGuid().ToString("N");
        try
        {
            engine.Execute("capture", new JsonObject { ["action"] = "start", ["seconds"] = 30, ["dest"] = Path.Join(TestPaths.Transfers, "multi-video"), ["confirm"] = true, ["device"] = "Redmi A5" });
            var refused = Assert.Throws<InvalidOperationException>(() => engine.Execute("look", new JsonObject()));
            Assert.Contains("A video is recording on Redmi A5", refused.Message);
            Assert.Equal("other-device", adb.SelectedSerial);
            // The recorded phone leaves ADB: the video is abandoned and the registered phone answers again.
            adb.Devices.RemoveAll(d => d.Serial == "other-device");
            engine.Execute("look", new JsonObject());
            Assert.True(recorder.Killed);
            Assert.Equal("fixture-device", adb.SelectedSerial);
        }
        finally { NativeSafety.Session.Value = previous; }
    }

    [Fact]
    public void AFinishedVideoOnOnePhoneIsCopiedFromItThenTheOtherAnswers()
    {
        var recorder = new RunningRecorder();
        var (adb, engine, _) = VideoEngine(() => recorder);
        engine.Execute("capture", new JsonObject { ["action"] = "start", ["seconds"] = 30, ["dest"] = Path.Join(TestPaths.Transfers, "multi-video"), ["confirm"] = true, ["device"] = "Redmi A5" });
        recorder.Stopped = true;
        engine.Execute("look", new JsonObject());
        Assert.Equal("fixture-device", adb.SelectedSerial);
        Assert.Equal("other-device", Assert.Single(adb.Sent, s => s.Command.StartsWith("pull ", StringComparison.Ordinal)).Serial);
        Assert.Contains(".mp4", engine.Execute("capture", new JsonObject { ["action"] = "stop" })["structuredContent"]!["path"]!.ToString());
    }

    [Fact]
    public void TheIdleTimerNeverMovesTheSelectionUnderARunningVideo()
    {
        var recorder = new RunningRecorder();
        var (adb, engine, state) = VideoEngine(() => recorder);
        var previous = NativeSafety.Session.Value;
        NativeSafety.Session.Value = "video-" + Guid.NewGuid().ToString("N");
        try
        {
            engine.Execute("capture", new JsonObject { ["action"] = "start", ["seconds"] = 30, ["dest"] = Path.Join(TestPaths.Transfers, "multi-video"), ["confirm"] = true, ["device"] = "Redmi A5" });
            // The registered phone's raised screen timeout expired while the video records the other phone.
            File.WriteAllText(Path.Join(state, "awake.json"), "{\"active\":true,\"original\":30000,\"last\":0,\"poked\":0,\"pid\":1,\"serial\":\"fixture-device\",\"phone\":\"fixture-hardware\"}");
            adb.Sent.Clear();
            engine.RestoreAwake();
            Assert.Equal("other-device", adb.SelectedSerial);
            Assert.DoesNotContain(adb.Sent, s => s.Command.Contains("screen_off_timeout", StringComparison.Ordinal));
            engine.Execute("capture", new JsonObject { ["action"] = "stop" });
            // Once it is stopped, the timer restores the registered phone's timeout on that phone.
            adb.Sent.Clear();
            engine.RestoreAwake();
            Assert.Equal("fixture-device", adb.SelectedSerial);
            Assert.Contains(adb.Sent, s => s.Serial == "fixture-device" && s.Command.Contains("screen_off_timeout", StringComparison.Ordinal));
        }
        finally { NativeSafety.Session.Value = previous; }
    }

    [Fact]
    public void StoppingAVideoFindsItsPhoneAtItsNewAddress()
    {
        var recorder = new RunningRecorder();
        var (adb, engine, _) = VideoEngine(() => recorder);
        var previous = NativeSafety.Session.Value;
        NativeSafety.Session.Value = "video-" + Guid.NewGuid().ToString("N");
        try
        {
            engine.Execute("capture", new JsonObject { ["action"] = "start", ["seconds"] = 30, ["dest"] = Path.Join(TestPaths.Transfers, "multi-video"), ["confirm"] = true, ["device"] = "Redmi A5" });
            // Unplugged, still on Wi-Fi: same phone, new serial.
            adb.Devices = [adb.Devices[0], new("192.0.2.9:40000", "device", "Other Phone", false)];
            engine.Execute("capture", new JsonObject { ["action"] = "stop" });
            Assert.True(recorder.Stopped);
            Assert.Contains(adb.Sent, s => s.Serial == "192.0.2.9:40000" && s.Command.StartsWith("pull ", StringComparison.Ordinal));
            engine.Execute("look", new JsonObject());
            Assert.Equal("fixture-device", adb.SelectedSerial);
        }
        finally { NativeSafety.Session.Value = previous; }
    }

    [Fact]
    public void OnlyThePhoneKeptAwakeIsSaidSo()
    {
        var (_, engine, state) = VideoEngine(() => new RunningRecorder());
        File.WriteAllText(Path.Join(state, "awake.json"), $"{{\"active\":true,\"original\":30000,\"last\":{DateTimeOffset.UtcNow.ToUnixTimeSeconds()},\"poked\":0,\"pid\":1,\"serial\":\"fixture-device\",\"phone\":\"fixture-hardware\"}}");
        JsonNode? Until(JsonObject args) => engine.Execute("phone", args)["structuredContent"]!["kept_awake_until"];
        Assert.NotNull(Until([]));
        Assert.Null(Until(new JsonObject { ["device"] = "Redmi A5" }));
    }

    [Fact]
    public void TheIdleTimerNeverSearchesForAnAbsentPhone()
    {
        var (adb, engine, state) = VideoEngine(() => new RunningRecorder());
        engine.Execute("look", new JsonObject { ["device"] = "Redmi A5" });
        File.WriteAllText(Path.Join(state, "awake.json"), "{\"active\":true,\"original\":30000,\"last\":0,\"poked\":0,\"pid\":1,\"serial\":\"fixture-device\",\"phone\":\"fixture-hardware\"}");
        adb.Devices.RemoveAll(d => d.Serial == "fixture-device");
        adb.Sent.Clear();
        engine.RestoreAwake();
        Assert.DoesNotContain(adb.Sent, s => s.Command.StartsWith("connect ", StringComparison.Ordinal) || s.Command == "mdns services");
        Assert.Equal("other-device", adb.SelectedSerial);
    }

    private const string LeftByADeadServer = "{\"active\":true,\"original\":30000,\"last\":0,\"poked\":0,\"pid\":1,\"serial\":\"fixture-device\",\"phone\":\"fixture-hardware\"}";
    private static bool RestoresTimeout((string? Serial, string Command) sent) => sent.Command.Replace("'", "") == "settings put system screen_off_timeout 30000";
    private static bool SearchesWifi((string? Serial, string Command) sent) => sent.Command.StartsWith("connect ", StringComparison.Ordinal) || sent.Command is "mdns services" or "reconnect offline";
    /// <summary>Waits for the pass under way: it holds the phone lock until the saved state is written.</summary>
    private static void PassEnded(string state) => new PhoneLease(Path.Join(state, "android.lock")).Dispose();
    private static bool StillOwed(string state) => JsonNode.Parse(File.ReadAllText(Path.Join(state, "awake.json")))!["active"]!.GetValue<bool>();

    [Fact]
    public async Task ANewServerRestoresTheScreenTimeoutADeadOneLeftRaised()
    {
        var (adb, engine, state) = VideoEngine(() => new RunningRecorder());
        // The process died before its idle timer: only its saved state is left.
        File.WriteAllText(Path.Join(state, "awake.json"), LeftByADeadServer);
        File.WriteAllText(Path.Join(state, "token.txt"), "awake-token");
        string[] variables = ["NEXUS_MCP_TOKEN_FILE", "NEXUS_ANDROID_RESTART_REQUEST"];
        var saved = variables.Select(Environment.GetEnvironmentVariable).ToArray();
        using var stop = new CancellationTokenSource();
        try
        {
            Environment.SetEnvironmentVariable(variables[0], Path.Join(state, "token.txt"));
            Environment.SetEnvironmentVariable(variables[1], Path.Join(state, "restart.request"));
            var running = new McpServer(engine).RunHttpAsync(0, stop.Token);
            // No tool call at all.
            var until = DateTime.UtcNow.AddSeconds(10);
            while (!adb.Sent.Any(RestoresTimeout) && DateTime.UtcNow < until)
                await Task.Delay(50, TestContext.Current.CancellationToken);
            PassEnded(state);
            await stop.CancelAsync();
            await running.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        }
        finally
        {
            for (var i = 0; i < variables.Length; i++)
                Environment.SetEnvironmentVariable(variables[i], saved[i]);
        }
        Assert.Equal("fixture-device", Assert.Single(adb.Sent, RestoresTimeout).Serial);
        Assert.DoesNotContain(adb.Sent, s => s.Serial == "other-device" || s.Command.Contains("input", StringComparison.Ordinal) || SearchesWifi(s));
        Assert.False(StillOwed(state));
    }

    [Fact]
    public void ANewServerWaitsForTheAbsentPhoneWithoutTouchingAnother()
    {
        var (adb, engine, state) = VideoEngine(() => new RunningRecorder());
        File.WriteAllText(Path.Join(state, "awake.json"), LeftByADeadServer);
        var main = adb.Devices[0];
        adb.Devices.Remove(main);
        engine.ResumeAwake();
        Assert.True(SpinWait.SpinUntil(() => engine.AwakeRetries == 1, TimeSpan.FromSeconds(10)), "no later attempt armed");
        PassEnded(state);
        Assert.DoesNotContain(adb.Sent, s => s.Serial is not null || SearchesWifi(s));
        Assert.Null(adb.SelectedSerial);
        Assert.True(StillOwed(state));
        // Back on ADB: the next attempt restores it, on that phone.
        adb.Devices.Add(main);
        RestoreNow(engine, adb);
        Assert.Equal("fixture-device", Assert.Single(adb.Sent, RestoresTimeout).Serial);
        Assert.False(StillOwed(state));
        Assert.Equal(0, engine.AwakeRetries);
    }

    // The timer's own pass may still be leaving its lock: a pass that finds it held does nothing.
    private static void RestoreNow(NativeEngine engine, TwoPhoneAdb adb) => Assert.True(SpinWait.SpinUntil(() =>
    {
        engine.RestoreAwake();
        return adb.Sent.Any(RestoresTimeout);
    }, TimeSpan.FromSeconds(10)), "timeout not restored");

    private const string LastAddress = "192.0.2.9:40000";

    [Fact]
    public void AWifiPhoneThatLeftAdbIsLinkedAgainAtItsLastAddress()
    {
        var (adb, engine, state) = VideoEngine(() => new RunningRecorder());
        File.WriteAllText(Path.Join(state, "awake.json"), LeftByADeadServer.Replace("fixture-device", LastAddress));
        File.WriteAllText(adb.ConnectionStatePath, "{\"serialno\":\"fixture-hardware\",\"address\":\"" + LastAddress + "\"}");
        adb.Devices = [adb.Devices[1]];
        // Out of reach: one attempt at that address, no mDNS search, the other phone untouched.
        engine.RestoreAwake();
        Assert.Equal("connect " + LastAddress, Assert.Single(adb.Sent, SearchesWifi).Command);
        Assert.Equal(1, engine.AwakeRetries);
        Assert.True(StillOwed(state));
        adb.Sent.Clear();
        // Within reach again, still not listed by adb (its server restarted): linked, then restored there.
        adb.AtAddress = "fixture-hardware";
        engine.RestoreAwake();
        Assert.Equal(LastAddress, Assert.Single(adb.Sent, RestoresTimeout).Serial);
        Assert.Equal("connect " + LastAddress, Assert.Single(adb.Sent, SearchesWifi).Command);
        Assert.DoesNotContain(adb.Sent, s => s.Command.Contains("input", StringComparison.Ordinal) || s.Serial == "other-device");
        Assert.False(StillOwed(state));
    }

    [Fact]
    public void ADeadWifiLinkClosedByAFailedAttemptIsOpenedAgainByTheNext()
    {
        var (adb, engine, state) = VideoEngine(() => new RunningRecorder());
        File.WriteAllText(Path.Join(state, "awake.json"), LeftByADeadServer.Replace("fixture-device", LastAddress));
        File.WriteAllText(adb.ConnectionStatePath, "{\"serialno\":\"fixture-hardware\",\"address\":\"" + LastAddress + "\"}");
        adb.Devices = [new(LastAddress, "device", "Fixture Phone", false)];
        adb.Silent = LastAddress;
        engine.RestoreAwake();
        Assert.Contains(adb.Sent, s => s.Command == "disconnect " + LastAddress);
        Assert.Empty(adb.Devices);
        Assert.True(StillOwed(state));
        adb.Silent = null;
        adb.AtAddress = "fixture-hardware";
        engine.RestoreAwake();
        Assert.Equal(LastAddress, Assert.Single(adb.Sent, RestoresTimeout).Serial);
        Assert.False(StillOwed(state));
    }

    [Fact]
    public void AnotherPhoneAtTheLastAddressIsLeftAlone()
    {
        var (adb, engine, state) = VideoEngine(() => new RunningRecorder());
        File.WriteAllText(Path.Join(state, "awake.json"), LeftByADeadServer.Replace("fixture-device", LastAddress));
        File.WriteAllText(adb.ConnectionStatePath, "{\"serialno\":\"fixture-hardware\",\"address\":\"" + LastAddress + "\"}");
        adb.Devices = [];
        adb.AtAddress = "stranger-hardware";
        engine.RestoreAwake();
        Assert.DoesNotContain(adb.Sent, RestoresTimeout);
        // The link opened for the check is closed.
        Assert.Contains(adb.Sent, s => s.Command == "disconnect " + LastAddress);
        Assert.Null(adb.SelectedSerial);
        Assert.True(StillOwed(state));
    }

    [Fact]
    public void AnUnauthorizedLinkAtTheLastAddressIsNotOpenedAgain()
    {
        var (adb, engine, state) = VideoEngine(() => new RunningRecorder());
        File.WriteAllText(Path.Join(state, "awake.json"), LeftByADeadServer.Replace("fixture-device", LastAddress));
        File.WriteAllText(adb.ConnectionStatePath, "{\"serialno\":\"fixture-hardware\",\"address\":\"" + LastAddress + "\"}");
        // The device there shows its authorization prompt each time the link is opened.
        adb.Devices = [new(LastAddress, "unauthorized", "", false)];
        engine.RestoreAwake();
        Assert.DoesNotContain(adb.Sent, s => SearchesWifi(s) || s.Command.StartsWith("disconnect ", StringComparison.Ordinal) || RestoresTimeout(s));
        Assert.True(StillOwed(state));
        Assert.Equal(1, engine.AwakeRetries);
    }

    [Fact]
    public void FailedAttemptsNoLongerCountOnceAnotherServerRestored()
    {
        var (adb, engine, state) = VideoEngine(() => new RunningRecorder());
        var saved = Path.Join(state, "awake.json");
        File.WriteAllText(saved, LeftByADeadServer);
        var main = adb.Devices[0];
        adb.Devices.Remove(main);
        for (var i = 0; i < 4; i++)
            engine.RestoreAwake();
        Assert.Equal(4, engine.AwakeRetries);
        File.WriteAllText(saved, "{\"active\":false}");
        engine.RestoreAwake();
        Assert.Equal(0, engine.AwakeRetries);
        // The same when another server raised it again meanwhile: a new period, not a fifth failure.
        File.WriteAllText(saved, LeftByADeadServer);
        engine.RestoreAwake();
        Assert.Equal(1, engine.AwakeRetries);
        File.WriteAllText(saved, LeftByADeadServer.Replace("\"last\":0", "\"last\":" + DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        engine.RestoreAwake();
        Assert.Equal(0, engine.AwakeRetries);
    }

    [Fact]
    public void ADeadLinkStillListedStartsNoWifiSearch()
    {
        var (adb, engine, state) = VideoEngine(() => new RunningRecorder());
        File.WriteAllText(Path.Join(state, "awake.json"), LeftByADeadServer);
        File.WriteAllText(adb.ConnectionStatePath, "{\"serialno\":\"fixture-hardware\",\"usb\":\"fixture-device\",\"address\":\"192.0.2.9:40000\"}");
        adb.Silent = "fixture-device";
        engine.ResumeAwake();
        Assert.True(SpinWait.SpinUntil(() => engine.AwakeRetries == 1, TimeSpan.FromSeconds(10)), "no later attempt armed");
        PassEnded(state);
        Assert.DoesNotContain(adb.Sent, s => s.Serial == "other-device" || RestoresTimeout(s) || SearchesWifi(s));
        Assert.True(StillOwed(state));
    }

    [Fact]
    public void AttemptsToRestoreTheTimeoutSpreadOut()
    {
        Assert.Equal([120, 240, 480, 900, 900], new[] { 0, 1, 2, 3, 5000 }.Select(failed => NativeEngine.AwakeRetrySeconds(120, failed)));
        // Never sooner than the idle delay itself.
        Assert.Equal(3600, NativeEngine.AwakeRetrySeconds(3600, 0));
    }

    [Fact]
    public void AnUnreadableRegistrationNeverBreaksShutdown()
    {
        var (adb, engine, state) = VideoEngine(() => new RunningRecorder());
        engine.Execute("look", new JsonObject { ["device"] = "Redmi A5" });
        File.WriteAllText(Path.Join(state, "awake.json"), $"{{\"active\":true,\"original\":30000,\"last\":0,\"poked\":0,\"pid\":{Environment.ProcessId},\"serial\":\"fixture-device\",\"phone\":\"fixture-hardware\"}}");
        File.WriteAllText(adb.ConnectionStatePath, "{broken");
        engine.Shutdown();
        engine.RestoreAwake();
    }

    [Fact]
    public void APhoneThatDoesNotSayWhoItIsIsNotTargeted()
    {
        var adb = TwoPhones();
        adb.Ids.Remove("OTHER-USB");
        var error = Assert.Throws<IOException>(() => adb.ResolveDevice("Redmi A5"));
        Assert.Contains("did not report its hardware identity", error.Message);
    }

    private sealed class RunningRecorder : IVideoRecorder
    {
        public bool Killed, Stopped;
        public bool HasExited => Killed || Stopped;
        // Still recording at its start check (1 s); ended by the stop, which waits 5 s for it.
        public bool WaitForExit(int milliseconds) => HasExited || milliseconds >= 5000 && (Stopped = true);
        public Task WaitForExitAsync(CancellationToken cancellation) => Task.CompletedTask;
        public void Kill(bool children) => Killed = true;
        public void Dispose() { }
    }

    /// <summary>Two phones on one fixture screen: the registered one and "Redmi A5", each command recorded with the
    /// phone it was sent to.</summary>
    private sealed class TwoPhoneAdb(Engine.ConfiguredPhone phone) : AdbClient("fixture-adb.exe", Engine.ConnectionFixtureState.New())
    {
        private readonly Engine.ConfiguredAdb inner = new(phone);
        // Also filled from the idle timer's thread while a test reads it.
        public readonly System.Collections.Concurrent.ConcurrentQueue<(string? Serial, string Command)> Sent = new();
        public List<DeviceInfo> Devices = [new("fixture-device", "device", "Fixture Phone", true), new("other-device", "device", "Other Phone", true)];
        /// <summary>The serial of a dead link adb still lists: nothing sent there is answered.</summary>
        public string? Silent;
        /// <summary>Hardware identity of the phone answering at the Wi-Fi address; null: nothing answers there.</summary>
        public string? AtAddress;
        // The real selection (ConnectRemembered, EnsureDevice, NeedsSelection) runs: only adb's answers are faked.
        public override List<DeviceInfo> GetDevices() => [.. Devices];
        public override (string Stdout, string Stderr) RunHost(string arguments, int timeoutMs = 15000)
        {
            Sent.Enqueue((null, arguments));
            if (arguments == "devices -l")
                return ("List of devices attached\n" + string.Join('\n', Devices.Select(d => d.Serial + "\tdevice model:Fixture")) + "\n", "");
            if (arguments == "connect " + LastAddress)
            {
                if (AtAddress is null)
                    return ("failed to connect to " + LastAddress + "\n", "");
                Devices.Add(new(LastAddress, "device", "Fixture Phone", false));
                return ("connected to " + LastAddress + "\n", "");
            }
            if (arguments == "disconnect " + LastAddress)
            {
                Devices.RemoveAll(d => d.Serial == LastAddress);
                return ("disconnected " + LastAddress + "\n", "");
            }
            var parts = arguments.Split(' ', 4);
            if (parts.Length < 4 || parts[0] != "-s" || Devices.All(d => d.Serial != parts[1]))
                throw new InvalidOperationException("ADB failed (exit 1): device '" + (parts.Length > 1 ? parts[1] : "") + "' not found");
            if (parts[1] == Silent)
                throw new TimeoutException("ADB command timed out");
            var main = parts[1] == "fixture-device";
            var identity = parts[1] == LastAddress && AtAddress is not null ? AtAddress : main ? "fixture-hardware" : "other-hardware";
            var command = parts[3];
            if (command.Contains("@@NEXUS-NAME@@", StringComparison.Ordinal))
                return (identity + "\n@@NEXUS-NAME@@\n" + (main ? "Main Phone" : "Redmi A5") + "\n@@NEXUS-NAME@@\n\n@@NEXUS-NAME@@\nX1\n", "");
            if (command.Contains("@@NEXUS-DEVICE@@", StringComparison.Ordinal))
                return (identity + "\n@@NEXUS-DEVICE@@\n00000000-0000-0000-0000-000000000001\n", "");
            if (command == "getprop ro.serialno")
                return (identity + "\n", "");
            if (command.Contains("boot_id", StringComparison.Ordinal))
                return ("00000000-0000-0000-0000-000000000001\n", "");
            return ("", "");
        }
        public override string Shell(string command, int timeoutMs = 15000)
        {
            Sent.Enqueue((SelectedSerial, command));
            if (SelectedSerial == Silent && Silent is not null)
            {
                ConnectionLost(Silent);  // as the real transport does
                throw new TimeoutException("ADB command timed out");
            }
            var answer = inner.Shell(command, timeoutMs);
            return SelectedSerial == "other-device" ? answer.Replace("fixture-hardware", "other-hardware", StringComparison.Ordinal) : answer;
        }
        public override (string Stdout, string Stderr) RunAdb(string arguments, int timeoutMs = 15000)
        {
            Sent.Enqueue((SelectedSerial, arguments));
            return inner.RunAdb(arguments, timeoutMs);
        }
        public override (string Stdout, string Stderr) RunAdbArgs(IReadOnlyList<string> arguments, int timeoutMs = 15000)
        {
            Sent.Enqueue((SelectedSerial, string.Join(' ', arguments)));
            return inner.RunAdbArgs(arguments, timeoutMs);
        }
        public override byte[] ExecOut(string command, int timeoutMs = 15000)
        {
            Sent.Enqueue((SelectedSerial, command));
            return inner.ExecOut(command, timeoutMs);
        }
    }

    private static JsonNode? Sample(JsonObject schema) => schema["enum"] is JsonArray choices ? choices[0]?.DeepClone()
        : schema["type"]?.ToString() switch { "array" => new JsonArray(), "integer" or "number" => 1, "boolean" => true, "object" => new JsonObject(), _ => "x" };
}
