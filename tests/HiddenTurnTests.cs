using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NexusAndroid.Tests.Engine;

namespace NexusAndroid.Tests;

/// <summary>What is kept for a conversation goes back once its work is over, not after a time: its background screen, and the phone itself
/// while it waits for the user.</summary>
public sealed class HiddenTurnTests
{
    private const string App = "com.example.app", Claude = "stateless-claude";
    private static string Node(string text, int top, string extra = "", string cls = "android.widget.Button") =>
        $"<node text='{text}' content-desc='' resource-id='' package='{App}' class='{cls}' bounds='[0,{top}][400,{top + 100}]' enabled='true' clickable='true' {extra}/>";
    private static string Page(params string[] nodes) => $"<hierarchy><node text='' content-desc='' resource-id='' package='{App}' class='android.widget.FrameLayout' bounds='[0,0][1080,1920]' enabled='true'>{string.Concat(nodes)}</node></hierarchy>";

    private readonly ConfiguredPhone phone;
    private readonly ConfiguredAdb adb;
    private readonly NativeEngine engine;

    public HiddenTurnTests()
    {
        phone = new ConfiguredPhone(new JsonObject
        {
            ["state"] = $"mWakefulness=Awake\nisKeyguardShowing=false\nmCurrentFocus=Window{{user u0 {App}/.Main}}",
            ["xml"] = Page(Node("Mine", 100), Node("Next", 300)),
            ["xml_after_input"] = Page(Node("Mine", 100), Node("Next", 300), Node("Changed", 500)),
            ["shell"] = new JsonObject { ["cmd package"] = App + "/.Main", ["pm list packages"] = "package:" + App, ["cmd role"] = App },
            ["hidden"] = new JsonObject { ["xml"] = Page(Node("Open", 100), Node("Send", 300), Node("hello", 500, "focused='true'", "android.widget.EditText")), ["one_holder"] = true },
        });
        adb = new ConfiguredAdb(phone) { Touched = () => DateTimeOffset.UtcNow.AddMinutes(-5) };
        engine = new NativeEngine(adb, phone, Path.Join(TestPaths.Root, "turns-" + Guid.NewGuid().ToString("N")), () => new ConfiguredControl(phone)) { HeldAppSeconds = 0 };
    }

    private string Call(string tool, string args, string session = Claude, string meta = "{}")
    {
        var before = NativeSafety.Session.Value;
        NativeSafety.Session.Value = session;
        NativeEngine.Caller.Value = engine.CallerOf(JsonNode.Parse(meta)!.AsObject());
        try
        {
            return string.Join("\n", engine.Execute(tool, JsonNode.Parse(args)!.AsObject())["content"]!.AsArray().Select(b => b!["text"]?.ToString() ?? ""));
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException) { return "✗ " + e.Message; }
        finally
        {
            NativeSafety.Session.Value = before;
            NativeEngine.Caller.Value = null;
        }
    }
    private void Tell(string conversation, string what, string more = "") => TellAsync(conversation, what, more);
    private Task TellAsync(string conversation, string what, string more = "") =>
        engine.ConversationEvent(JsonNode.Parse($$"""{"session_id": "{{conversation}}", "hook_event_name": "{{what}}"{{more}}}""")!.AsObject());
    private const string NoTask = ", \"background_tasks\": [{\"type\": \"shell\"}]", Launch = $$"""{"app": "{{App}}", "screen": "background"}""";
    /// <summary>A call of Claude Code: its hook tells it first, and it gives the same id.</summary>
    private string Told(string conversation, string tool, string args, string agent = "")
    {
        var id = "toolu_" + Guid.NewGuid().ToString("N");
        Tell(conversation, "PreToolUse", $$""", "tool_use_id": "{{id}}", "tool_name": "mcp__nexus-android__{{tool}}", "tool_input": {{args}}{{(agent.Length > 0 ? $", \"agent_id\": \"{agent}\"" : "")}}""");
        return Call(tool, args, meta: $$"""{"claudecode/toolUseId": "{{id}}"}""");
    }
    private string Opened(string conversation, string tool = "launch", string args = Launch) => Name(Told(conversation, tool, args));
    private static string Name(string said)
    {
        var name = Regex.Match(said, "Give screen=\"(b[a-z]{6})\"").Groups[1].Value;
        Assert.True(name.Length > 0, said);
        return name;
    }
    /// <summary>As Claude Code gives them: neither says what is left at work.</summary>
    private const string Interrupted = ", \"source\": \"user\", \"reason\": \"stop\", \"via\": \"client\"", Failed = ", \"error\": \"rate_limit\", \"last_assistant_message\": \"API Error\"";
    private bool Taken => Call("launch", Launch).Contains("Opened in the background", StringComparison.Ordinal);

    [Theory]
    [InlineData("Stop", NoTask)]
    [InlineData("Stop", ", \"background_tasks\": [{\"type\": \"monitor\"}, {\"type\": \"MCP task\", \"server\": \"plugin:nexus-relay:nexus-relay\", \"tool\": \"wait_reply\"}]")]
    [InlineData("Interrupt", Interrupted)]
    [InlineData("StopFailure", Failed)]
    public void ATurnThatEndsLeavesItsAppToTheOthersAtOnce(string what, string more)
    {
        var name = Opened("one");
        Assert.False(Taken);
        Tell("two", what, more);  // another conversation's
        Assert.False(Taken);
        Tell("one", what, more);
        Assert.DoesNotContain("close", phone.HiddenCalls);
        Assert.True(Taken);
        // The first one hears it, and presses nothing on the page of the other.
        Assert.Contains("closed", Call("act", $$"""{"screen": "{{name}}", "steps": [{"do": "tap", "target": "Open"}]}"""));
        Assert.DoesNotContain(phone.HiddenCalls, c => c.StartsWith("tap", StringComparison.Ordinal));
    }

    [Fact]
    public void TheNextTurnTakesItsScreenUpAgain()
    {
        var name = Opened("one");
        Tell("one", "Stop", NoTask);
        Assert.Contains("Open", Call("look", $$"""{"screen": "{{name}}"}"""));
        Assert.False(Taken);
        Tell("one", "Stop", NoTask);
        Assert.True(Taken);
    }

    [Theory]
    [InlineData("Stop", ", \"background_tasks\": [{\"type\": \"subagent\"}]")]
    [InlineData("Stop", "")]  // an older Claude Code, which does not say
    [InlineData("Stop", ", \"background_tasks\": [{\"type\": \"workflow\"}]")]
    [InlineData("Stop", ", \"background_tasks\": [{\"type\": \"MCP task\"}]")]
    [InlineData("Stop", ", \"background_tasks\": [{\"type\": \"MCP task\", \"server\": \"plugin:nexus-android:nexus-android\", \"tool\": \"act\"}]")]
    public void AScreenIsNotLeftWhileAnAgentOfTheConversationMayWorkThere(string what, string tasks)
    {
        Opened("one");
        Tell("one", what, tasks);
        Assert.False(Taken);
        Tell("one", "Stop", NoTask);
        Assert.True(Taken);
    }

    [Theory]
    [InlineData("Interrupt", Interrupted, true)]
    [InlineData("StopFailure", Failed, true)]
    [InlineData("Interrupt", Interrupted, false)]  // the sub-agent was stopped and says nothing
    public void ATurnCutShortLeavesItsScreenOnceItsSubAgentsAreDone(string what, string more, bool told)
    {
        // The last one stops listed in its own background_tasks.
        const string Itself = ", \"background_tasks\": [{\"type\": \"subagent\", \"status\": \"running\"}]";
        Opened("one");
        Tell("one", "SubagentStart", ", \"agent_id\": \"a1\"");
        Tell("one", "SubagentStart", ", \"agent_id\": \"a2\"");
        Tell("one", "SubagentStop", ", \"agent_id\": \"a1\"" + Itself);
        Tell("one", what, more);
        Assert.False(Taken);
        if (told)
            Tell("one", "SubagentStop", ", \"agent_id\": \"a2\"" + Itself);
        else
            Tell("one", "Stop", NoTask);
        Assert.True(Taken);
    }

    [Fact]
    public void ASubAgentThatEndsDoesNotEndTheTurn()
    {
        Opened("one");
        Tell("one", "SubagentStart", ", \"agent_id\": \"a1\"");
        Tell("one", "SubagentStop", ", \"agent_id\": \"a1\"" + NoTask);
        Assert.False(Taken);
        // Nor once a new turn has followed the one cut short.
        Tell("one", "SubagentStart", ", \"agent_id\": \"a2\"");
        Tell("one", "Interrupt", Interrupted);
        Told("one", "look", """{"screen": "phone"}""");
        Tell("one", "SubagentStop", ", \"agent_id\": \"a2\"" + NoTask);
        Assert.False(Taken);
    }

    /// <summary>A conversation opened with the plugin of 1.6.13: its calls are told after them.</summary>
    [Fact]
    public void AnOlderPluginStillTellsItsCalls()
    {
        var said = Call("launch", Launch);
        Tell("one", "PostToolUse", ", \"tool_input\": {}, \"tool_response\": " + new JsonArray(new JsonObject { ["type"] = "text", ["text"] = said }).ToJsonString());
        Assert.False(Taken);
        Tell("one", "Stop", NoTask);
        Assert.True(Taken);
    }

    private const string CodexOne = """{"threadId": "t1", "sessionId": "t1"}""", CodexTwo = """{"threadId": "t2", "sessionId": "t2"}""";
    private const string AgyOne = """{"antigravity.google/root_conversation_id": "t1"}""", AgyTwo = """{"antigravity.google/root_conversation_id": "t2"}""";
    /// <summary>The desktop app of Codex has no session, its command line one per conversation, Antigravity one for all of its own.</summary>
    [Theory]
    [InlineData("stateless-codex", "stateless-codex", CodexOne, CodexTwo)]
    [InlineData("s1", "s2", CodexOne, CodexTwo)]
    [InlineData("s1", "s1", AgyOne, AgyTwo)]
    [InlineData("stateless-antigravity", "stateless-antigravity", AgyOne, AgyTwo)]
    public void EachConversationKeepsItsScreenDuringItsTurn(string session, string other, string one, string two)
    {
        var name = Name(Call("launch", $$"""{"app": "{{App}}"}""", session, one));
        Assert.Contains("Open", Call("look", $$"""{"screen": "{{name}}"}""", session, one));
        Assert.Contains($"Give screen=\"{name}\" (", Call("look", "{}", session, one));
        // The other one is never offered it, and is refused if it names it.
        var held = Call("launch", $$"""{"app": "{{App}}"}""", other, two);
        Assert.Contains("Another conversation is at work in this app", held);
        Assert.DoesNotContain(name, held);
        Assert.DoesNotContain(name, Call("look", "{}", other, two));
        foreach (var (tool, rest) in new[] { ("act", """ "steps": [{"do": "tap", "target": "Open"}]"""), ("launch", $$""" "app": "{{App}}" """) })
            Assert.Matches("^✗ .*(another conversation|is closed)", Call(tool, $$"""{"screen": "{{name}}",{{rest}}}""", other, two));
        Assert.DoesNotContain(phone.HiddenCalls, c => c.StartsWith("tap", StringComparison.Ordinal));
        engine.ConversationEvent(NativeEngine.TurnEnded("t2"));
        Assert.Contains("Another conversation", Call("launch", $$"""{"app": "{{App}}"}""", other, two));
        engine.ConversationEvent(NativeEngine.TurnEnded("t1"));
        Assert.Contains("Opened in the background", Call("launch", $$"""{"app": "{{App}}"}""", other, two));
        Assert.Contains("closed", Call("look", $$"""{"screen": "{{name}}"}""", session, one));
    }

    /// <summary>Whoever used it last, and whoever ends first.</summary>
    [Theory]
    [InlineData(false, "t1", "t1-sub")]
    [InlineData(false, "t1-sub", "t1")]
    [InlineData(true, "t1", "t1-sub")]
    [InlineData(true, "t1-sub", "t1")]
    public void AScreenSharedWithASubAgentOfCodexIsLeftOnceBothAreDone(bool again, string first, string last)
    {
        const string Sub = """{"threadId": "t1-sub", "sessionId": "t1"}""";
        var name = Name(Call("launch", Launch, "stateless-codex", CodexOne));
        var look = $$"""{"screen": "{{name}}"}""";
        Assert.Contains("Open", Call("look", look, "stateless-codex", Sub));
        if (again)
            Assert.Contains("Open", Call("look", look, "stateless-codex", CodexOne));
        engine.ConversationEvent(NativeEngine.TurnEnded(first));
        Assert.False(Taken);
        engine.ConversationEvent(NativeEngine.TurnEnded(last));
        Assert.True(Taken);
    }

    /// <summary>A screen an earlier engine opened for the whole session of Antigravity, without a name: its conversation does not know it has
    /// lost it, and must not go on on the user's.</summary>
    [Fact]
    public void AScreenWithoutANameIsClosedOnceConversationsAreToldApart()
    {
        Assert.Contains("Opened in the background", Call("launch", Launch, "s1"));
        Assert.Contains("Open", Call("look", "{}", "s1"));
        foreach (var (tool, args) in new[] { ("look", "{}"), ("act", """{"steps": [{"do": "tap", "target": "Mine"}]}""") })
            Assert.Matches("^✗ .*is closed", Call(tool, args, "s1", AgyOne));
        Assert.Equal(0, Taps);
        Assert.Contains("Mine", Call("look", """{"screen": "phone"}""", "s1", AgyOne));
    }

    [Theory]
    [InlineData("codex-mcp-client", true)]
    [InlineData("codex-mcp-client", false)]
    [InlineData("claude-code", true)]
    [InlineData("antigravity", false)]
    public void TheHooksOfCodexReachAToolItsModelDoesNotSee(string client, bool stateless)
    {
        var server = new McpServer(engine);
        var codex = client.StartsWith("codex", StringComparison.Ordinal);
        var before = NativeSafety.Session.Value;
        NativeSafety.Session.Value = stateless ? "stateless-codex" : "s1";
        try
        {
            JsonObject Ask(string method, string more = "", string meta = "")
            {
                var modern = stateless ? $$""" "{{StatelessMcp.MetaVersion}}": "{{StatelessMcp.Version}}", "{{StatelessMcp.MetaClientInfo}}": {"name": "{{client}}", "version": "1"} """ : "";
                return server.AnswerStdio(JsonNode.Parse($$"""{"jsonrpc": "2.0", "id": 1, "method": "{{method}}", "params": {"_meta": { {{modern}}{{(modern.Length > 0 && meta.Length > 0 ? "," : "")}}{{meta}} }{{more}} } }""")!.AsObject())!["result"]!.AsObject();
            }
            if (!stateless)
                Ask("initialize", $$""", "protocolVersion": "2025-06-18", "clientInfo": {"name": "{{client}}", "version": "1"}""");
            var tools = Ask("tools/list")["tools"]!.AsArray();
            Assert.Equal(codex ? 19 : 18, tools.Count);
            var internals = tools.Where(t => t!["name"]!.ToString() == "turn_ended").ToList();
            Assert.Equal(codex ? 1 : 0, internals.Count);
            // openai/codex 0.180.0, tool_is_model_visible: hidden unless the list names the model.
            Assert.All(internals, t => Assert.Equal("""["app"]""", t!["_meta"]!["ui"]!["visibility"]!.ToJsonString()));

            const string Mine = """ "threadId": "t1", "sessionId": "t1" """;
            var opened = Ask("tools/call", $$""", "name": "launch", "arguments": {"app": "{{App}}"}""", Mine);
            Assert.Contains("Opened in the background", opened.ToJsonString());
            Assert.False(Taken);
            var ended = Ask("tools/call", """, "name": "turn_ended", "arguments": {}""", """ "threadId": "t1" """);
            Assert.Equal(!codex, ended["isError"]?.GetValue<bool>() == true);
            if (codex)
                Assert.Equal("", Assert.Single(ended["content"]!.AsArray())!["text"]!.ToString());
            Assert.Equal(codex, Taken);
        }
        finally { NativeSafety.Session.Value = before; }
    }

    [Theory]
    [InlineData("accord")]
    [InlineData("typed")]
    [InlineData("draft")]
    public async Task ATextThatWaitsForTheUsersYesIsNeitherLeftNorClosed(string kind)
    {
        var name = kind == "draft" ? Opened("one", "draft", """{"to": "0639980001", "text": "hello"}""") : Opened("one");
        var tap = $$"""{"screen": "{{name}}", "steps": [{"do": "tap", "target": "Send"}]}""";
        if (kind == "typed")
            Call("act", $$"""{"screen": "{{name}}", "steps": [{"do": "type", "target": "hello", "text": "hello you"}]}""");
        else if (kind == "accord")
            Assert.Contains("accord=", Call("act", tap));
        Tell("one", "Stop", NoTask);
        Assert.False(Taken);
        await TellAsync("one", "SessionEnd");
        Assert.DoesNotContain("close", phone.HiddenCalls);
        Assert.False(Taken);
        // Sent after the user's yes: nothing waits any more.
        Tell("one", "PostToolUse", $$""", "tool_input": {"screen": "{{name}}"}""");
        phone.HiddenTouched = () => phone.Configuration["hidden"]!["xml_after_input"] = Page(Node("Open", 100), Node("Sent", 300));
        var accord = Regex.Match(Call("act", tap), "accord=([0-9a-f]{48})").Groups[1].Value;
        Assert.Contains("✓ tap", Call("act", tap.Replace("\"Send\"", $"\"Send\", \"confirm\": true, \"accord\": \"{accord}\"", StringComparison.Ordinal)));
        Tell("one", "Stop", NoTask);
        Assert.True(Taken);
    }

    /// <summary>The hooks do not wait for the call in progress: what it leaves on the screen is only known afterwards.</summary>
    [Theory]
    [InlineData("Interrupt", false)]
    [InlineData("SessionEnd", false)]
    [InlineData("Interrupt", true)]
    public async Task ATurnCutShortInTheMiddleOfAGestureCountsWhatTheGestureLeaves(string what, bool sending)
    {
        var name = Opened("one");
        var type = $$"""{"screen": "{{name}}", "steps": [{"do": "type", "target": "hello", "text": "hello you"}]}""";
        var tap = $$"""{"screen": "{{name}}", "steps": [{"do": "tap", "target": "Send"}]}""";
        var step = type;
        if (sending)
        {
            Call("act", type);
            var accord = Regex.Match(Call("act", tap), "accord=([0-9a-f]{48})").Groups[1].Value;
            step = tap.Replace("\"Send\"", $"\"Send\", \"confirm\": true, \"accord\": \"{accord}\"", StringComparison.Ordinal);
        }
        Task? told = null;
        phone.HiddenTouched = () =>
        {
            told ??= TellAsync("one", what, what == "Interrupt" ? Interrupted : "");
            if (sending)
                phone.Configuration["hidden"]!["xml_after_input"] = Page(Node("Open", 100), Node("Sent", 300));
        };
        Assert.DoesNotContain("✗", Call("act", step));
        Assert.NotNull(told);
        await told;
        Assert.DoesNotContain("close", phone.HiddenCalls);
        // Sent: nothing waits any more, and the turn is already over.
        Assert.Equal(sending, Taken);
    }

    /// <summary>What needs confirm=true alone has no accord: the user is asked all the same.</summary>
    [Fact]
    public async Task AnActionThatWaitsForTheUsersOrderIsNeitherLeftNorClosed()
    {
        phone.Configuration["hidden"]!["xml"] = Page(Node("Uninstall", 100), Node("hello", 500, "focused='true'", "android.widget.EditText"));
        var name = Opened("one");
        var tap = $$"""{"screen": "{{name}}", "steps": [{"do": "tap", "target": "Uninstall"}]}""";
        Assert.Contains("Set confirm=true only", Call("act", tap));
        Tell("one", "Stop", NoTask);
        Assert.False(Taken);
        await TellAsync("one", "SessionEnd");
        Assert.DoesNotContain("close", phone.HiddenCalls);
        Tell("one", "PostToolUse", $$""", "tool_input": {"screen": "{{name}}"}""");
        phone.HiddenTouched = () => phone.Configuration["hidden"]!["xml_after_input"] = Page(Node("Done", 100), Node("hello", 500, "focused='true'", "android.widget.EditText"));
        Assert.Contains("✓ tap", Call("act", tap.Replace("\"Uninstall\"", "\"Uninstall\", \"confirm\": true", StringComparison.Ordinal)));
        Tell("one", "Stop", NoTask);
        Assert.True(Taken);
    }

    [Fact]
    public void AYesToSomethingElseLeavesATypedTextWaiting()
    {
        var name = Opened("one");
        Call("act", $$"""{"screen": "{{name}}", "steps": [{"do": "type", "target": "hello", "text": "hello you"}]}""");
        phone.HiddenTouched = () => phone.Configuration["hidden"]!["xml_after_input"] = Page(Node("Opened", 100), Node("hello you", 500, "focused='true'", "android.widget.EditText"));
        Assert.Contains("✓ tap", Call("act", $$"""{"screen": "{{name}}", "steps": [{"do": "tap", "target": "Open", "confirm": true}]}"""));
        Tell("one", "Stop", NoTask);
        Assert.False(Taken);
    }

    [Theory]
    [InlineData("com.example.app:id/search_bar", true)]
    [InlineData("com.example.app:id/search_recipients", false)]
    public void AWordTypedToSearchWaitsForNobody(string field, bool free)
    {
        phone.Configuration["hidden"]!["xml"] = Page(Node("Open", 100), Node("hello", 500, "focused='true'", "android.widget.EditText").Replace("resource-id=''", $"resource-id='{field}'", StringComparison.Ordinal));
        var name = Opened("one");
        Assert.Contains("type", Call("act", $$"""{"screen": "{{name}}", "steps": [{"do": "type", "target": "hello", "text": "hello you"}]}"""));
        Assert.Contains(phone.HiddenCalls, c => c.Contains("hello you", StringComparison.Ordinal));
        Tell("one", "Stop", NoTask);
        Assert.Equal(free, Taken);
    }

    [Fact]
    public async Task AConversationThatEndsClosesItsScreenAndNoOther()
    {
        Opened("one");
        await TellAsync("two", "SessionEnd");
        Assert.DoesNotContain("close", phone.HiddenCalls);
        await TellAsync("one", "SessionEnd");
        Assert.Single(phone.HiddenCalls, "close");
        Assert.True(Taken);
    }

    private static string Plugin(string file, [System.Runtime.CompilerServices.CallerFilePath] string source = "") => File.ReadAllText(Path.Join(Path.GetDirectoryName(source)!, "..", "plugin", file));

    /// <summary>Codex calls a tool of the service itself. Its hooks on the end of a session cannot, and an interruption waits for 3 s at most.</summary>
    [Fact]
    public void TheHooksOfCodexCallTheTool()
    {
        var events = JsonNode.Parse(Plugin(".codex-plugin/plugin.json"))!["hooks"]!["hooks"]!.AsObject();
        Assert.Equal(["Stop", "Interrupt", "SubagentStop"], events.Select(e => e.Key));
        foreach (var (_, groups) in events)
            Assert.Equal("""{"type":"mcp_tool","server":"nexus-android","tool":"turn_ended","timeout":3}""", Assert.Single(Assert.Single(groups!.AsArray())!["hooks"]!.AsArray())!.ToJsonString());
        Assert.Equal(900, JsonNode.Parse(Plugin(".codex-mcp.json"))!["mcpServers"]!["nexus-android"]!["tool_timeout_sec"]!.GetValue<int>());
    }

    /// <summary>Claude Code calls the service itself: no process per event, and none for the calls that open nothing.</summary>
    [Fact]
    public void TheHooksOfThePluginStartNoProcess()
    {
        var server = JsonNode.Parse(Plugin(".mcp.json"))!["mcpServers"]!["nexus-android"]!;
        var events = JsonNode.Parse(Plugin(".claude-plugin/plugin.json"))!["hooks"]!.AsObject();
        Assert.Equal(["PreToolUse", "Stop", "StopFailure", "Interrupt", "SubagentStart", "SubagentStop", "SessionEnd"], events.Select(e => e.Key));
        foreach (var (_, groups) in events)
        {
            var hook = Assert.Single(Assert.Single(groups!.AsArray())!["hooks"]!.AsArray())!;
            Assert.Equal("http", hook["type"]!.ToString());
            Assert.Equal(server["url"]!.ToString().Replace("/mcp", "/hook", StringComparison.Ordinal), hook["url"]!.ToString());
            Assert.True(JsonNode.DeepEquals(server["headers"], hook["headers"]));
            Assert.InRange(hook["timeout"]!.GetValue<int>(), 1, 3);
        }
        var matcher = events["PreToolUse"]![0]!["matcher"]!.ToString();
        // The tools that work on a screen: those with a "screen".
        foreach (var tool in NativeSchemas.Tools())
            Assert.Equal(tool!["inputSchema"]!["properties"]!["screen"] is not null, Regex.IsMatch("mcp__plugin_nexus-android_nexus-android__" + tool["name"], matcher));
        // Codex reads hooks/hooks.json of the same folder, and would ask its user to trust hooks it cannot run.
        Assert.Throws<DirectoryNotFoundException>(() => Plugin("hooks/hooks.json"));
    }

    // ------------------------------------------------------------ the user holds their phone

    private int Taps => adb.Commands.ToArray().Count(c => c.Replace("'", "").StartsWith("input tap", StringComparison.Ordinal));
    private static CancellationToken Now => TestContext.Current.CancellationToken;
    /// <summary>A tap on the user's own screen, from another AI app.</summary>
    private Task<string> TapTheirs(string steps = """[{"do": "tap", "target": "Mine"}]""") => Task.Run(() => Call("act", $$"""{"screen": "phone", "steps": {{steps}}}""", "s1"), Now);

    [Fact]
    public async Task WaitingForTheUserLeavesThePhoneToTheOthers()
    {
        var name = Opened("one");
        var busy = true;
        adb.Touched = () => DateTimeOffset.UtcNow.AddSeconds(Volatile.Read(ref busy) ? -0.1 : -60);
        var waiting = TapTheirs();
        await Task.Delay(700, Now);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Contains("Open", Call("look", $$"""{"screen": "{{name}}"}"""));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"held for {clock.Elapsed}");
        Assert.False(waiting.IsCompleted);
        Assert.Equal(0, Taps);
        await Task.Delay(2000, Now);
        Volatile.Write(ref busy, false);
        var said = await waiting;
        Assert.Contains("✓ tap", said);
        Assert.Matches(@"Waited \d s for the user", said);
        Assert.Equal(1, Taps);
    }

    [Fact]
    public async Task ABatchAlreadyBegunIsNeverStartedAgain()
    {
        DateTimeOffset? held = null;
        var tapped = DateTimeOffset.MaxValue;
        adb.Touched = () =>
        {
            if (Taps == 0)
                return DateTimeOffset.UtcNow.AddMinutes(-5);
            // The user takes the phone two seconds after our first tap, for a second.
            if (tapped == DateTimeOffset.MaxValue)
                tapped = DateTimeOffset.UtcNow;
            if (DateTimeOffset.UtcNow < tapped.AddSeconds(2))
                return tapped;
            held ??= DateTimeOffset.UtcNow;
            return DateTimeOffset.UtcNow < held.Value.AddSeconds(1) ? DateTimeOffset.UtcNow : DateTimeOffset.UtcNow.AddMinutes(-5);
        };
        var batch = TapTheirs("""[{"do": "tap", "target": "Mine"}, {"do": "wait", "timeout": 2.5}, {"do": "tap", "target": "Next"}]""");
        // Other calls come at the door meanwhile.
        for (var i = 0; i < 12 && !batch.IsCompleted; i++)
        {
            _ = Task.Run(() => Call("files", """{"action": "list"}""", "s2"), Now);
            await Task.Delay(250, Now);
        }
        var said = await batch;
        Assert.NotNull(held);
        Assert.Equal(1, Regex.Count(string.Join('\n', adb.Commands).Replace("'", ""), @"(?m)^input tap 200 150$"));
        Assert.Equal(2, Taps);
        Assert.Contains("✓ waited", said);
    }

    [Fact]
    public void TheUsersYesIsNotSpentByTheWait()
    {
        const string Ask = """{"action": "android.intent.action.CALL", "data": "tel:0639980001", "app": "com.example.app", "screen": "phone", "confirm": true}""";
        var accord = Regex.Match(Call("launch", Ask, "s1"), "accord=([0-9a-f]{48})").Groups[1].Value;
        Assert.NotEmpty(accord);
        var reads = 0;
        adb.Touched = () => DateTimeOffset.UtcNow.AddSeconds(++reads <= 2 ? -0.1 : -60);
        Assert.DoesNotContain("accord=", Call("launch", Ask.Replace("}", ", \"accord\": \"" + accord + "\"}", StringComparison.Ordinal), "s1"));
        Assert.True(reads > 2);
        Assert.Single(adb.Commands, c => c.Contains("CALL", StringComparison.Ordinal) && c.Replace("'", "").StartsWith("am start", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]  // the user's own touch in between is not hidden by ours
    public async Task AGestureInTheBackgroundIsNotTakenForTheUsers(bool again)
    {
        var name = Opened("one");
        // The phone dates both alike. Theirs was seen by the agent, which then waits 3 s after it.
        var theirs = DateTimeOffset.UtcNow;
        var ours = DateTimeOffset.MinValue;
        phone.HiddenTouched = () => ours = DateTimeOffset.UtcNow;
        adb.Touched = () => ours > theirs ? ours : theirs;
        await Task.Delay(50, Now);
        Call("look", """{"screen": "phone"}""", "s1");
        var seen = DateTimeOffset.UtcNow;
        var waiting = TapTheirs();
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); clock.Elapsed < TimeSpan.FromSeconds(7) && !waiting.IsCompleted;)
        {
            await Task.Delay(300, Now);
            if (again && clock.Elapsed > TimeSpan.FromSeconds(1.5))
                (again, theirs) = (false, DateTimeOffset.UtcNow);
            Call("act", $$"""{"screen": "{{name}}", "steps": [{"do": "tap", "target": "Open"}], "then": "none"}""");
        }
        // A touch the agent has not seen: 15 s.
        if (theirs > seen)
        {
            Assert.False(waiting.IsCompleted, "the user's touch was hidden by ours");
            adb.Touched = () => DateTimeOffset.UtcNow.AddMinutes(-5);
        }
        else
        {
            Assert.True(waiting.IsCompleted, "still waiting for a user who has left");
            Assert.True(DateTimeOffset.UtcNow - theirs >= TimeSpan.FromSeconds(3), "the user's touch was hidden by ours");
        }
        Assert.Contains("✓ tap", await waiting);
    }
}
