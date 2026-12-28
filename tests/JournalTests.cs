using System.Globalization;
using System.Text.Json.Nodes;
using NexusAndroid.Tests.Engine;

namespace NexusAndroid.Tests.Journal;

/// <summary>The common Nexus journal (NexusShared\journal\FORMAT.md, v1): a real MCP tool call through the server writes
/// its line under NEXUS_JOURNAL_HOME (a folder of this run, never the real ~\.nexus\journal), in the shared format and
/// without the text the agent passed, whatever ends the call: a result, a guard-rail refusal, or a failure before any
/// gesture. A journal that goes silent breaks these tests instead of going unnoticed.</summary>
public sealed class JournalTests
{
    private const string Typed = "Typed words that never reach the journal";
    private static readonly string[] Outcomes = ["✓", "=", "~", "✗", "refus", "différé", "arrêt"];
    private const string App = "com.example.app";

    private static string Screen(string node) => $"<hierarchy>{node}</hierarchy>";
    private static readonly string Field = Screen($"<node text='' content-desc='' resource-id='field' package='{App}' class='android.widget.EditText' bounds='[0,200][1080,400]' enabled='true' clickable='true' focusable='true'/>");
    private static readonly string SendButton = Screen($"<node text='Send' content-desc='' resource-id='send' package='{App}' class='android.widget.Button' bounds='[100,1500][500,1600]' enabled='true' clickable='true'/>");

    /// <summary>No phone at all: adb lists no device.</summary>
    private sealed class AbsentAdb() : AdbClient("fixture-adb.exe", ConnectionFixtureState.New())
    {
        public override List<DeviceInfo> GetDevices() => [];
        public override bool EnsureDevice() => false;
        public override DeviceInfo? PickDevice() => null;
        public override string Shell(string command, int timeoutMs = 15000) => throw new IOException("no device");
    }

    private static JsonObject Call(McpServer server, int id, string method, JsonObject parameters) =>
        server.HandleRequest(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters })!;

    private static JsonObject Tool(string name, JsonObject arguments) => new() { ["name"] = name, ["arguments"] = arguments };

    /// <summary>Runs <paramref name="body"/> with the journal on, under a folder of this run: the common journal
    /// (NEXUS_JOURNAL_HOME) and the profile engine.log lives in (USERPROFILE). The folder is set before the switch is
    /// turned on and the switch turned off before the folder is put back, so no line can reach the real profile.</summary>
    internal static string WithJournal(Action<string> body)
    {
        var home = Path.Join(TestPaths.Root, "journal-" + Guid.NewGuid().ToString("N"));
        var saved = (Switch: Environment.GetEnvironmentVariable("NEXUS_JOURNAL"), Home: Environment.GetEnvironmentVariable("NEXUS_JOURNAL_HOME"), Profile: Environment.GetEnvironmentVariable("USERPROFILE"), Agent: NativeJournal.Agent.Value);
        try
        {
            Environment.SetEnvironmentVariable("NEXUS_JOURNAL_HOME", home);
            Environment.SetEnvironmentVariable("USERPROFILE", Path.Join(home, "profile"));
            Environment.SetEnvironmentVariable("NEXUS_JOURNAL", "1");
            body(home);
        }
        finally
        {
            Environment.SetEnvironmentVariable("NEXUS_JOURNAL", saved.Switch);
            Environment.SetEnvironmentVariable("NEXUS_JOURNAL_HOME", saved.Home);
            Environment.SetEnvironmentVariable("USERPROFILE", saved.Profile);
            NativeJournal.Agent.Value = saved.Agent;
        }
        return home;
    }

    /// <summary>The tool calls on a fresh server initialized by <paramref name="client"/>; returns the journal folder and
    /// each call's result.</summary>
    private static (string Home, List<JsonObject> Results) Session(string screen, bool phoneAbsent, string client, JsonObject? shell, params JsonObject[] calls)
    {
        var results = new List<JsonObject>();
        var home = WithJournal(home =>
        {
            var phone = new ConfiguredPhone(new JsonObject { ["xml"] = screen, ["shell"] = shell ?? new JsonObject() });
            AdbClient adb = phoneAbsent ? new AbsentAdb() : new ConfiguredAdb(phone);
            var server = new McpServer(new NativeEngine(adb, phone, Path.Join(home, "engine"), () => new ConfiguredControl(phone)));
            Call(server, 1, "initialize", new JsonObject { ["protocolVersion"] = "2025-11-25", ["clientInfo"] = new JsonObject { ["name"] = client, ["version"] = "1" } });
            for (var i = 0; i < calls.Length; i++)
                results.Add(Call(server, i + 2, "tools/call", calls[i]));
        });
        return (home, results);
    }

    /// <summary>Runs the tool calls as Claude on a fresh server under a journal folder of its own, then returns every
    /// journal line, each checked against the v1 format, and checks that the typed text never reached the file.</summary>
    private static List<JsonObject> Journal(string screen, bool phoneAbsent, params JsonObject[] calls) => Rows(Session(screen, phoneAbsent, "claude-code", null, calls).Home, "claude");

    private static List<JsonObject> Rows(string home, string agent)
    {
        var folder = Path.Join(home, "android", agent);
        var file = Path.Join(folder, DateTimeOffset.UtcNow.ToString("yyyy-MM", CultureInfo.InvariantCulture) + ".jsonl");
        Assert.True(File.Exists(file), "no journal line written under " + folder);
        var content = File.ReadAllText(file);
        Assert.DoesNotContain(Typed, content, StringComparison.Ordinal);
        Assert.DoesNotContain("fixture-device", content, StringComparison.Ordinal);
        var rows = content.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line)!.AsObject()).ToList();
        foreach (var row in rows)
        {
            Assert.Equal(1, row["v"]!.GetValue<int>());
            Assert.Equal(agent, row["agent"]!.GetValue<string>());
            Assert.Equal(Program.Version, row["outil"]!.GetValue<string>());
            Assert.Contains(row["issue"]!.GetValue<string>(), Outcomes);
            Assert.True(row["ms"]!.GetValue<int>() >= 0, "negative duration");
            foreach (var key in new[] { "appel", "app", "erreur", "action" })
                Assert.True(row.ContainsKey(key), "missing key " + key);
            Assert.True(DateTimeOffset.TryParseExact(row["ts"]!.GetValue<string>(), "yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _), "ts is not ISO 8601 UTC");
            if (row["erreur"]?.GetValue<string>() is { } error)
                Assert.InRange(error.Length, 1, 80);
            if (row["detail"]?.GetValue<string>() is { } detail)
                Assert.InRange(detail.Length, 1, 80);
        }
        return rows;
    }

    [Fact]
    public void AWaitThatExpiresIsJournaledAsATimeout()
    {
        // 24/11/2026: a `wait` that ran out (TimeoutException "Expected screen condition not observed") was journaled
        // as "error", its message holding no "timeout".
        var home = Path.Join(TestPaths.Root, "journal-" + Guid.NewGuid().ToString("N"));
        var saved = (Switch: Environment.GetEnvironmentVariable("NEXUS_JOURNAL"), Home: Environment.GetEnvironmentVariable("NEXUS_JOURNAL_HOME"), Agent: NativeJournal.Agent.Value);
        try
        {
            Environment.SetEnvironmentVariable("NEXUS_JOURNAL", "1");
            Environment.SetEnvironmentVariable("NEXUS_JOURNAL_HOME", home);
            NativeJournal.Agent.Value = "claude";
            NativeJournal.Write("wait", null, "✗", 15282, new TimeoutException("Expected screen condition not observed"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("NEXUS_JOURNAL", saved.Switch);
            Environment.SetEnvironmentVariable("NEXUS_JOURNAL_HOME", saved.Home);
            NativeJournal.Agent.Value = saved.Agent;
        }
        var file = Path.Join(home, "android", "claude", DateTimeOffset.UtcNow.ToString("yyyy-MM", CultureInfo.InvariantCulture) + ".jsonl");
        var row = JsonNode.Parse(File.ReadAllLines(file).Single())!.AsObject();
        Assert.Equal("timeout", row["erreur"]!.GetValue<string>());
    }

    [Fact]
    public void AJournalFileThatCannotBeWrittenNeverFailsTheCall()
    {
        // A read-only month file answers UnauthorizedAccessException, not IOException: uncaught, it turned a gesture
        // already sent into an error (the agent would send it again).
        var home = Path.Join(TestPaths.Root, "journal-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Join(home, "android", "claude");
        var file = Path.Join(folder, DateTimeOffset.UtcNow.ToString("yyyy-MM", CultureInfo.InvariantCulture) + ".jsonl");
        Directory.CreateDirectory(folder);
        File.WriteAllText(file, "");
        File.SetAttributes(file, FileAttributes.ReadOnly);
        var saved = (Switch: Environment.GetEnvironmentVariable("NEXUS_JOURNAL"), Home: Environment.GetEnvironmentVariable("NEXUS_JOURNAL_HOME"), Agent: NativeJournal.Agent.Value);
        try
        {
            Environment.SetEnvironmentVariable("NEXUS_JOURNAL", "1");
            Environment.SetEnvironmentVariable("NEXUS_JOURNAL_HOME", home);
            NativeJournal.Agent.Value = "claude";
            NativeJournal.Write("tap", null, "✓", 12);
        }
        finally
        {
            Environment.SetEnvironmentVariable("NEXUS_JOURNAL", saved.Switch);
            Environment.SetEnvironmentVariable("NEXUS_JOURNAL_HOME", saved.Home);
            NativeJournal.Agent.Value = saved.Agent;
            File.SetAttributes(file, FileAttributes.Normal);
        }
        Assert.Equal("", File.ReadAllText(file));
    }

    private static JsonObject Line(List<JsonObject> rows, string action) => Assert.Single(rows, r => r["action"]!.GetValue<string>() == action);

    [Fact]
    public void AToolCallWritesOneLineInTheCommonFormatWithoutTheTypedText()
    {
        // A failing action (no recipient) carrying an SMS body, then a typed text: both must stay out of the journal.
        var rows = Journal(Field, false,
            Tool("draft", new JsonObject { ["to"] = "", ["text"] = Typed }),
            Tool("act", new JsonObject { ["steps"] = new JsonArray(new JsonObject { ["do"] = "type", ["target"] = "id:field", ["text"] = Typed }) }));
        var draft = Line(rows, "draft");
        Assert.Equal("✗", draft["issue"]!.GetValue<string>());
        Assert.Equal("invalid arguments", draft["erreur"]!.GetValue<string>());
        Line(rows, "act");
    }

    [Fact]
    public void AFailureBeforeAnyGestureStillWritesItsLine()
    {
        // No phone: the call fails before the tool runs, and the journal still says so (no serial, no text).
        var rows = Journal(Field, true, Tool("act", new JsonObject { ["steps"] = new JsonArray(new JsonObject { ["do"] = "type", ["target"] = "id:field", ["text"] = Typed }) }));
        var act = Line(rows, "act");
        Assert.Equal("✗", act["issue"]!.GetValue<string>());
        Assert.Equal("no device", act["erreur"]!.GetValue<string>());
    }

    // The emergency stop file lives in the real profile and the user-presence wait lasts 20 s: neither is triggered
    // here, so the mapping of the errors the engine raises for them is checked on the journal writer itself.
    public static TheoryData<string, string, string> Interruptions => new()
    {
        { "stop", "arrêt", "emergency stop" },
        { "user", "différé", "user active" },
        { "refusal", "refus", "accord required" },
    };

    [Theory, MemberData(nameof(Interruptions))]
    public void InterruptionsHaveTheirOwnOutcome(string kind, string issue, string cause)
    {
        Exception error = kind switch
        {
            "stop" => new NativeSafety.EmergencyStop("Emergency stop requested by the user: no action for 120 seconds; do not bypass."),
            "user" => new NativeSafety.UserActive("The user is using the phone right now; no action sent"),
            _ => new NativeSafety.GuardRefusal("Exact action requiring the user's agreement: " + Typed),
        };
        var home = Path.Join(TestPaths.Root, "journal-" + Guid.NewGuid().ToString("N"));
        var saved = (Switch: Environment.GetEnvironmentVariable("NEXUS_JOURNAL"), Home: Environment.GetEnvironmentVariable("NEXUS_JOURNAL_HOME"), Agent: NativeJournal.Agent.Value);
        try
        {
            Environment.SetEnvironmentVariable("NEXUS_JOURNAL", "1");
            Environment.SetEnvironmentVariable("NEXUS_JOURNAL_HOME", home);
            NativeJournal.Agent.Value = "codex";
            NativeJournal.Write("tap", App, "✗", 12.4, error);
        }
        finally
        {
            Environment.SetEnvironmentVariable("NEXUS_JOURNAL", saved.Switch);
            Environment.SetEnvironmentVariable("NEXUS_JOURNAL_HOME", saved.Home);
            NativeJournal.Agent.Value = saved.Agent;
        }
        var content = File.ReadAllText(Path.Join(home, "android", "codex", DateTimeOffset.UtcNow.ToString("yyyy-MM", CultureInfo.InvariantCulture) + ".jsonl"));
        Assert.DoesNotContain(Typed, content, StringComparison.Ordinal);
        var row = Assert.Single(content.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line)!.AsObject()));
        Assert.Equal(issue, row["issue"]!.GetValue<string>());
        Assert.Equal(cause, row["erreur"]!.GetValue<string>());
        Assert.Equal(12, row["ms"]!.GetValue<int>());
    }

    [Fact]
    public void AGuardRailRefusalIsRefusNotAFailure()
    {
        // A send gesture without the user's accord: nothing reaches the phone, the step is journaled as refus.
        var rows = Journal(SendButton, false, Tool("act", new JsonObject { ["steps"] = new JsonArray(new JsonObject { ["do"] = "tap", ["target"] = "Send" }) }));
        var tap = Line(rows, "tap");
        Assert.Equal("refus", tap["issue"]!.GetValue<string>());
        Assert.Equal("accord required", tap["erreur"]!.GetValue<string>());
        // The act was stopped by the refusal: its own line says so, not "~" (not read back).
        var act = Line(rows, "act");
        Assert.Equal("refus", act["issue"]!.GetValue<string>());
        Assert.Equal("accord required", act["erreur"]!.GetValue<string>());
        // Nothing reached the phone: no technique on the refused step.
        Assert.Null(tap["technique"]);
    }

    private static readonly string OkButton = Screen($"<node text='OK' content-desc='' resource-id='ok' package='{App}' class='android.widget.Button' bounds='[100,1500][500,1600]' enabled='true' clickable='true'/>");
    private static readonly string FocusedField = Screen($"<node text='' content-desc='' resource-id='field' package='{App}' class='android.widget.EditText' bounds='[0,200][1080,400]' enabled='true' clickable='true' focusable='true' focused='true'/>");

    [Fact]
    public void AFailedStepAndItsActShareOneCallIdAndTheActIsAFailure()
    {
        // 01/12/2026 audit: every line had its own `appel`, so a ✗ step could not be tied to its act, and the act itself
        // was journaled "~" (unverified) although a step had failed.
        var rows = Journal(OkButton, false,
            Tool("act", new JsonObject { ["steps"] = new JsonArray(new JsonObject { ["do"] = "tap", ["target"] = "Missing" }) }),
            Tool("look", new JsonObject()));
        var tap = Line(rows, "tap");
        var act = Line(rows, "act");
        Assert.Equal("✗", tap["issue"]!.GetValue<string>());
        Assert.Equal("✗", act["issue"]!.GetValue<string>());
        Assert.Equal("invalid arguments", act["erreur"]!.GetValue<string>());
        var id = tap["appel"]!.GetValue<string>();
        Assert.Equal(id, act["appel"]!.GetValue<string>());
        Assert.NotEqual(id, Line(rows, "look")["appel"]!.GetValue<string>());
    }

    /// <summary>The app of a call's line and of its steps' lines, after a look at <see cref="App"/>. The first input brings
    /// com.example.next to the front.</summary>
    private static List<(string Action, string? App)> AppsAfterALook(params JsonObject[] calls)
    {
        const string Next = "com.example.next";
        var home = WithJournal(home =>
        {
            var phone = new ConfiguredPhone(new JsonObject
            {
                ["xml"] = OkButton,
                ["state_after_input"] = $"mCurrentFocus=Window{{fixture u0 {Next}/.Main}}\nmWakefulness=Awake\nisKeyguardShowing=false",
                ["xml_after_input"] = OkButton.Replace(App, Next, StringComparison.Ordinal),
                ["shell"] = new JsonObject { ["cmd package"] = Next + "/.Main" },
            });
            NativeJournal.Agent.Value = "claude";
            var engine = new NativeEngine(new ConfiguredAdb(phone), phone, Path.Join(home, "engine"), () => new ConfiguredControl(phone));
            engine.Execute("look", new JsonObject());
            foreach (var call in calls)
                Record.Exception(() => engine.Execute(call["name"]!.ToString(), call["arguments"]!.AsObject()));
        });
        return Rows(home, "claude").Skip(1).Select(r => (r["action"]!.GetValue<string>(), r["app"]?.GetValue<string>())).ToList();
    }
    private static JsonObject Steps(params JsonObject[] steps) => Tool("act", new JsonObject { ["then"] = "none", ["steps"] = new JsonArray(steps) });

    [Fact]
    public void ABatchThatShowsNothingIsFiledUnderTheAppItReached()
    {
        // The app came from the last look: a key home with then=none was filed under the app it had left.
        Assert.Equal([("key", "com.example.next"), ("act", "com.example.next")], AppsAfterALook(Steps(new JsonObject { ["do"] = "key", ["keys"] = "home" })));
    }

    [Fact]
    public void AFailedStepIsFiledUnderTheAppItFailedIn()
    {
        var rows = AppsAfterALook(Steps(new JsonObject { ["do"] = "key", ["keys"] = "home" }, new JsonObject { ["do"] = "tap", ["target"] = "Missing" }));
        Assert.Contains(("tap", "com.example.next"), rows);
    }

    [Fact]
    public void AnOpenedLinkIsFiledUnderTheAppItOpened()
    {
        var rows = AppsAfterALook(Steps(new JsonObject { ["do"] = "key", ["keys"] = "home" }, new JsonObject { ["do"] = "open_url", ["text"] = "https://example.org/x" }));
        Assert.Contains(("open_url", "com.example.next"), rows);
    }

    [Fact]
    public void AStepWhoseLinkDroppedIsFiledUnderTheAppItWasSentTo()
    {
        // No look before: only the read of the step itself says the app.
        var home = WithJournal(home =>
        {
            var phone = new ConfiguredPhone(new JsonObject { ["xml"] = OkButton, ["link_lost_on_input"] = true });
            NativeJournal.Agent.Value = "claude";
            new NativeEngine(new ConfiguredAdb(phone), phone, Path.Join(home, "engine"), () => new ConfiguredControl(phone))
                .Execute("act", new JsonObject { ["steps"] = new JsonArray(new JsonObject { ["do"] = "tap", ["target"] = "id:ok" }) });
        });
        var tap = Line(Rows(home, "claude"), "tap");
        Assert.Equal(("~", App), (tap["issue"]!.GetValue<string>(), tap["app"]?.GetValue<string>()));
    }

    [Fact]
    public void ACallThatReadsNoScreenNamesNoApp()
    {
        // The app of the call before is not the one of this call.
        Assert.Equal([("draft", null)], AppsAfterALook(Tool("draft", new JsonObject { ["to"] = "", ["text"] = Typed })));
    }

    [Fact]
    public void ACauseKeepsTheExceptionTypeAndTheMaskedStartOfItsMessage()
    {
        // The stable category alone ("error") said nothing about which failure it was. What follows a colon, a quote or a
        // bracket may come from the screen or the agent: cut; a phone number before it: masked.
        var home = WithJournal(_ =>
        {
            NativeJournal.Agent.Value = "claude";
            NativeJournal.Write("tap", App, "✗", 3, new InvalidOperationException("Target is covered by another element: " + Typed));
            NativeJournal.Write("draft", App, "✗", 3, new IOException("Contact 0612345678 unreachable \"" + Typed + "\""));
            NativeJournal.Write("look", App, "✗", 3, new IOException("[" + Typed + "]"));
        });
        var rows = Rows(home, "claude");
        Assert.Equal("InvalidOperationException", rows[0]["exception"]!.GetValue<string>());
        Assert.Equal("Target is covered by another element", rows[0]["detail"]!.GetValue<string>());
        Assert.Equal("IOException", rows[1]["exception"]!.GetValue<string>());
        Assert.StartsWith("Contact [number masked]", rows[1]["detail"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Null(rows[2]["detail"]);
        Assert.DoesNotContain("0612345678", File.ReadAllText(Directory.GetFiles(Path.Join(home, "android", "claude")).Single()), StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnknownClientStillWritesItsLinesUnderUnknown()
    {
        // A client the journal did not recognize left no line at all.
        var (home, _) = Session(Field, true, "some-other-ide", null, Tool("look", new JsonObject()));
        var look = Line(Rows(home, "unknown"), "look");
        Assert.Equal("✗", look["issue"]!.GetValue<string>());
        Assert.Equal("no device", look["erreur"]!.GetValue<string>());
    }

    [Fact]
    public void EachLineNamesTheWayTheGestureTook()
    {
        // `technique` was "native:adb" on every line, whatever reached the phone.
        var tap = Line(Journal(OkButton, false, Tool("act", new JsonObject { ["steps"] = new JsonArray(new JsonObject { ["do"] = "tap", ["target"] = "id:ok" }) })), "tap");
        Assert.Equal("adb:input", tap["technique"]!.GetValue<string>());
        var rows = Journal(FocusedField, false, Tool("act", new JsonObject { ["steps"] = new JsonArray(new JsonObject { ["do"] = "type", ["target"] = "id:field", ["text"] = Typed }) }));
        Assert.Equal("helper:paste", Line(rows, "type")["technique"]!.GetValue<string>());
        Assert.Equal("helper:paste", Line(rows, "act")["technique"]!.GetValue<string>());
    }

    [Fact]
    public void AnErrorTheEngineGoesOnAfterReachesTheEngineLog()
    {
        // The app functions listing failed silently (no hint, no trace anywhere): now a line of engine.log.
        var shell = new JsonObject { ["list-app-functions"] = "{not json " + Typed };
        var (home, results) = Session(OkButton, false, "claude-code", shell, Tool("look", new JsonObject()));
        Assert.Null(results[0]["result"]?["isError"]);
        var log = File.ReadAllText(Path.Join(home, "profile", ".nexus", "nexus-android", "engine.log"));
        Assert.Contains("app functions not listed", log, StringComparison.Ordinal);
        Assert.Matches(@"· Json\w*Exception", log);
        Assert.DoesNotContain(Typed, log, StringComparison.Ordinal);
    }

    [Fact]
    public void TheEngineLogIsBounded()
    {
        var home = WithJournal(_ =>
        {
            var limit = NativeJournal.EngineLogLimit;
            NativeJournal.EngineLogLimit = 200;
            try
            {
                for (var i = 0; i < 10; i++)
                    NativeJournal.Engine("restart requested, stopping once idle");
            }
            finally { NativeJournal.EngineLogLimit = limit; }
        });
        var log = Path.Join(home, "profile", ".nexus", "nexus-android", "engine.log");
        Assert.True(File.Exists(log + ".1"), "no rotation");
        Assert.InRange(new FileInfo(log).Length, 1, 400);
        Assert.InRange(new FileInfo(log + ".1").Length, 1, 400);
    }

    [Fact]
    public void LogsToolReadsTheServerJournalWithoutAPhone()
    {
        // `logs` read the phone's logcat only: nothing read the server's own journal, so an AI could not find its
        // failed calls. kind=tool answers with no phone at all, failures only, and never the typed text.
        var (_, results) = Session(Field, true, "claude-code", null,
            Tool("draft", new JsonObject { ["to"] = "", ["text"] = Typed }),
            Tool("logs", new JsonObject { ["kind"] = "tool", ["failures"] = true, ["since"] = "1h" }));
        var answer = results[1]["result"]!.AsObject();
        Assert.Null(answer["isError"]);
        var text = answer["content"]![0]!["text"]!.GetValue<string>();
        Assert.Contains("claude", text, StringComparison.Ordinal);
        Assert.Contains("draft ✗", text, StringComparison.Ordinal);
        Assert.Contains("no device", text, StringComparison.Ordinal);
        Assert.Contains("IOException", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Typed, text, StringComparison.Ordinal);
        Assert.Contains("Engine log", text, StringComparison.Ordinal);
    }

    [Fact]
    public void LogsToolCountsTheLinesItGives()
    {
        // The count was taken before the older lines were left out for the budget.
        var text = "";
        WithJournal(_ =>
        {
            for (var i = 0; i < 100; i++)
                NativeJournal.Engine($"engine line {i} " + new string('x', 180));
            text = NativeEngine.ToolLogs(new JsonObject { ["kind"] = "tool" })["content"]![0]!["text"]!.GetValue<string>();
        });
        var given = text.Split('\n').Count(line => line.Contains("engine line ", StringComparison.Ordinal));
        Assert.InRange(given, 1, 99);
        Assert.Contains($"Engine log, {given} line(s)", text, StringComparison.Ordinal);
    }

    /// <summary>An adb that ends with an error: cmd.exe in its place, printing what adb would and leaving with its code.</summary>
    private static InvalidOperationException AdbError(string script) =>
        Assert.ThrowsAny<InvalidOperationException>(() => new AdbClient(Path.Join(Environment.SystemDirectory, "cmd.exe"), ConnectionFixtureState.New()).RunAdbArgs(["/c", script]));

    [Theory]
    [InlineData("adb.exe: device 'fixture-device' not found", "device not found, exit 1")]
    [InlineData("adb.exe: device offline", "offline, exit 1")]
    [InlineData("adb.exe: device unauthorized.\nThis adb server's $ADB_VENDOR_KEYS is not set", "unauthorized, exit 1")]
    [InlineData("cmd: Can't find service: app_function", "unknown service, exit 1")]
    [InlineData("java.lang.SecurityException: Permission Denial: writing " + Typed, "permission denied, exit 1")]
    [InlineData("adb: error: failed to copy '" + Typed + "': remote No space left on device", "no space, exit 1")]
    [InlineData("* daemon not running; starting now at tcp:5037\n* daemon started successfully\n" + Typed, "exit 1")]
    public void AnAdbFailureKeepsItsCauseFromAClosedList(string words, string cause)
    {
        // 18 to 21/12/2026: 45 lines said "ADB failed" and nothing else; the cut that protects private text took the cause.
        Exception[] errors = [new AdbFailure(1, words), new AdbReadFailure(1, words), new NativeSafety.LinkLost("lost", new AdbFailure(1, words))];
        var home = WithJournal(_ =>
        {
            NativeJournal.Agent.Value = "claude";
            foreach (var error in errors)
            {
                NativeJournal.Write("tap", App, "✗", 3, error);
                NativeJournal.Engine("something kept going", error);
            }
        });
        var rows = Rows(home, "claude");  // checks that no typed text is there
        Assert.All(rows, row => Assert.Equal(cause, row["adb"]!.GetValue<string>()));
        Assert.Equal("ADB failed: " + cause, rows[0]["detail"]!.GetValue<string>());
        var log = File.ReadAllLines(Path.Join(home, "profile", ".nexus", "nexus-android", "engine.log"));
        Assert.Equal(errors.Length, log.Length);
        Assert.All(log, line => Assert.EndsWith(cause, line, StringComparison.Ordinal));
        Assert.DoesNotContain(Typed, string.Join('\n', log), StringComparison.Ordinal);
    }

    [Fact]
    public void AnAdbErrorIsTypedAndCarriesNoTransferProgress()
    {
        // 21/12/2026: a cut photo pull answered "ADB failed (exit 1): [  4%] /sdcard/...", its reason after or missing.
        var cut = AdbError("(echo [  4%] /sdcard/DCIM/photo.jpg& echo adb: error: device offline) 1>&2& exit 1");
        Assert.Equal("ADB failed (exit 1): adb: error: device offline", cut.Message.TrimEnd());
        Assert.Equal("offline, exit 1", AdbFailure.CauseOf(cut));
        Assert.True(AdbClient.LinkLost(cut.Message));
        var silent = AdbError("echo [  4%] /sdcard/DCIM/photo.jpg& exit 3");
        Assert.Equal("ADB failed (exit 3): adb gave no reason", silent.Message);
        Assert.Equal("exit 3", AdbFailure.CauseOf(silent));
    }

    [Fact]
    public void ARefusalNamesItsRuleAndAHeldCallItsWait()
    {
        var home = WithJournal(_ =>
        {
            NativeJournal.Agent.Value = "claude";
            var call = NativeJournal.Current.Value = new NativeJournal.Call();
            try
            {
                call.WaitedMs += 4200.4;
                NativeJournal.Write("tap", App, "✓", 5000);
                NativeJournal.Write("key", App, "✗", 3, new NativeSafety.GuardRefusal("Exact action requiring the user's agreement: " + Typed, "enter"));
                call.WaitedMs += 1000;
                NativeJournal.WriteCall("act", App, "✗", 6000, new NativeSafety.GuardRefusal("Exact action requiring the user's agreement: " + Typed));
            }
            finally { NativeJournal.Current.Value = null; }
        });
        var rows = Rows(home, "claude");
        // Each step has its own share of the wait, the call the total; a line without a wait or a rule has no such key.
        Assert.Equal([4200, null, 5200], rows.Select(r => r["attente_ms"]?.GetValue<int>()));
        Assert.Equal([null, "enter", null], rows.Select(r => r["motif"]?.GetValue<string>()));
        Assert.False(rows[1].ContainsKey("attente_ms"));
    }

    [Fact]
    public void ARepeatedFailureIsLoggedOncePerCause()
    {
        // 21/12/2026: the idle timer wrote the same "screen timeout not restored" line every 2 minutes.
        var home = WithJournal(_ =>
        {
            const string What = "fixture timer failed";
            var (offline, gone) = (new AdbFailure(1, "device offline"), new AdbFailure(1, "device 'x' not found"));
            foreach (var error in new[] { offline, offline, gone, gone, offline })
                NativeJournal.EngineOnce(What, error);
            NativeJournal.EngineSettled(What);
            NativeJournal.EngineOnce(What, offline);
            NativeJournal.EngineSettled(What);
        });
        var log = File.ReadAllLines(Path.Join(home, "profile", ".nexus", "nexus-android", "engine.log"));
        Assert.Equal(["offline", "device not found", "offline", "offline"], log.Select(l => l.Split("ADB failed: ")[1].Split(',')[0]));
    }
}
