using System.Text.Json.Nodes;
using NexusAndroid.Tests.Engine;

namespace NexusAndroid.Tests;

/// <summary>An app opened out of the user's sight: what goes to the hidden screen, and that nothing goes to theirs.</summary>
public sealed class HiddenScreenTests
{
    private const string App = "com.example.app";
    private static string Node(string text, int top, string extra = "clickable='true'", string cls = "android.widget.Button", int left = 0) =>
        $"<node text='{text}' content-desc='' resource-id='' package='{App}' class='{cls}' bounds='[{left},{top}][{left + 200},{top + 100}]' enabled='true' {extra}/>";
    private static string Page(params string[] nodes) => $"<hierarchy><node text='' content-desc='' resource-id='' package='{App}' class='android.widget.FrameLayout' bounds='[0,0][1080,2000]' enabled='true'>{string.Concat(nodes)}</node></hierarchy>";
    private static string Box(string name, int top, bool on) => Node(name, top, $"clickable='true' checkable='true' checked='{(on ? "true" : "false")}'", "android.widget.CheckBox");

    // The user's own phone: asleep, locked with a code. Nothing of the hidden work may depend on it.
    private static JsonObject Phone(JsonObject hidden) => new()
    {
        ["state"] = "mWakefulness=Dozing\nisKeyguardShowing=true\nmCurrentFocus=Window{user u0 NotificationShade}",
        ["shell"] = new JsonObject { ["cmd package"] = App + "/.Main", ["pm list packages"] = "package:" + App, ["dumpsys trust"] = "(current): deviceLocked=1" },
        ["hidden"] = hidden,
    };
    private static (string, JsonObject) Opened => ("launch", new JsonObject { ["app"] = App });
    private static JsonObject Run(string tool, string args, JsonObject phone, params (string Tool, JsonObject Args)[] before) =>
        FixtureDriver.Call(new JsonObject { ["tool"] = tool, ["args"] = JsonNode.Parse(args)!.AsObject(), ["fixture"] = phone.DeepClone() }, before);
    private static string Said(JsonObject result) => string.Join("\n", result["response"]!["result"]!["content"]!.AsArray().Select(b => b!["text"]?.ToString() ?? ""));
    private static List<string> Hidden(JsonObject result) => result["hidden"]!.AsArray().Select(c => c!.ToString()).ToList();
    private static void UserLeftAlone(JsonObject result) =>
        Assert.DoesNotContain(result["commands"]!.AsArray().Select(c => c!.ToString()), c => c.Contains("input ", StringComparison.Ordinal) || c.Contains("am start", StringComparison.Ordinal) || c.Contains("dismiss-keyguard", StringComparison.Ordinal) || c.Contains("screen_off_timeout", StringComparison.Ordinal) || c.Contains("'input'", StringComparison.Ordinal) || c.Contains("'am'", StringComparison.Ordinal));

    [Fact]
    public void AnAppOpensOutOfSightByDefaultEvenOnALockedPhone()
    {
        var result = Run("launch", $$"""{"app": "{{App}}"}""", Phone(new() { ["xml"] = Page(Node("Hello", 100)) }));
        Assert.Contains("Opened in the background: " + App, Said(result));
        Assert.Contains("background screen", Said(result));
        Assert.Contains("Hello", Said(result));
        Assert.StartsWith("start " + App + " -W -a android.intent.action.MAIN", Hidden(result).Single());
        UserLeftAlone(result);
    }

    [Fact]
    public void GesturesFollowTheAppThere()
    {
        var phone = Phone(new() { ["xml"] = Page(Node("Open", 100)), ["xml_after_input"] = Page(Node("Page two", 100)) });
        var result = Run("act", """{"steps": [{"do": "tap", "target": "Open"}]}""", phone, Opened);
        Assert.Contains("✓ tap", Said(result));
        Assert.Contains("Page two", Said(result));
        Assert.Equal("tap 100 150 | 0 100 200 200 android.widget.Button ", Hidden(result)[^1]);
        UserLeftAlone(result);
    }

    // Android 14 (a dialog of the system) and One UI (a row of its Settings): the slider is the background screen's own.
    [Theory]
    [InlineData("com.android.systemui", "slider", "id:slider")]
    [InlineData("com.android.settings", "brightness_seekbar", "id:brightness_seekbar")]
    [InlineData("com.android.settings", "brightness_seekbar", "300,130")]
    public void TheBrightnessOfTheUnseenScreenIsNotThatOfThePhone(string package, string id, string target)
    {
        string Bar(string text) => $"<hierarchy><node package='{package}' class='android.widget.FrameLayout' bounds='[0,0][1080,2000]' enabled='true'><node package='{package}' class='android.widget.FrameLayout' resource-id='{package}:id/brightness_slider' bounds='[40,60][1040,200]' enabled='true'>"
            + $"<node text='{text}' package='{package}' class='android.widget.SeekBar' resource-id='{package}:id/{id}' bounds='[50,80][1030,180]' clickable='true' focused='true' enabled='true'/></node>"
            + $"<node text='Volume' package='{package}' class='android.widget.SeekBar' resource-id='{package}:id/volume' bounds='[50,800][1030,900]' clickable='true' enabled='true'/></node></hierarchy>";
        var phone = Phone(new() { ["xml"] = Bar("0"), ["xml_after_input"] = Bar("80") });
        Assert.Contains("not of the phone", Said(Run("look", "{}", phone, Opened)));
        Assert.DoesNotContain("not of the phone", Said(Run("look", "{}", Phone(new() { ["xml"] = Page(Node("Hello", 100)) }), Opened)));
        foreach (var step in new[] { $$"""{"do": "drag", "target": "{{target}}", "to": "900,130"}""", $$"""{"do": "tap", "target": "{{target}}"}""", $$"""{"do": "scroll", "direction": "right", "target": "{{target}}"}""", """{"do": "key", "keys": "right"}""" })
        {
            var result = Run("act", $$"""{"steps": [{{step}}]}""", phone, ("launch", new JsonObject { ["app"] = App, ["then"] = "both" }));
            Assert.Contains("nothing sent", Said(result));
            Assert.Contains("settings(name=", Said(result));
            Assert.DoesNotContain(Hidden(result), c => !c.StartsWith("start ", StringComparison.Ordinal));
        }
        // On the user's own screen, it is the phone's.
        var seen = Run("act", $$"""{"screen": "phone", "steps": [{"do": "tap", "target": "{{target}}"}]}""", new JsonObject { ["xml"] = Bar("0"), ["xml_after_input"] = Bar("80") }, ("look", new JsonObject { ["screen"] = "phone", ["show"] = "both" }));
        Assert.DoesNotContain("not of the phone", Said(seen));
        Assert.Contains("✓ tap", Said(seen));
        Assert.Contains(Hidden(Run("act", """{"steps": [{"do": "tap", "target": "id:volume"}]}""", phone, Opened)), c => c.StartsWith("tap", StringComparison.Ordinal));
    }

    // MobileWorld bench, 01/01/2027: the page drawn anew under the finger, just after the size of the texts changed.
    [Theory]
    [InlineData(1, "✓ scroll: \"Security\" found", 2)]
    [InlineData(9, "Android dropped this scroll", 4)]
    public void ADroppedScrollIsNeitherTheEndOfAListNorASuccess(int times, string outcome, int sent)
    {
        static string List(string row) => Page($"<node class='androidx.recyclerview.widget.RecyclerView' package='{App}' bounds='[0,0][1080,2000]' scrollable='true' enabled='true'>{Node(row, 500)}</node>");
        JsonObject Dropping() => Phone(new() { ["xml"] = List("Display"), ["xml_after_input"] = List("Security"), ["dropped"] = times });
        var searched = Run("act", """{"steps": [{"do": "scroll", "until": "Security"}]}""", Dropping(), Opened);
        Assert.Contains(outcome, Said(searched));
        Assert.DoesNotContain("end of the list", Said(searched));
        Assert.Equal(sent, Hidden(searched).Count(c => c.StartsWith("scroll ", StringComparison.Ordinal)));
        var plain = Said(Run("act", """{"steps": [{"do": "scroll", "direction": "down"}]}""", Dropping(), Opened));
        Assert.Contains("✗ scroll: Android dropped this scroll", plain);
    }

    [Fact]
    public void AListTooLongKeepsWhatHasAPlace()
    {
        var gone = string.Concat(Enumerable.Range(0, 320).Select(i => $"<node text='former {i}' package='{App}' class='android.widget.TextView' bounds='[0,0][0,0]' enabled='true'/>"));
        var said = Said(Run("look", "{}", Phone(new() { ["xml"] = Page(Node("Cart", 1800), gone, Node("Search", 100)) }), Opened));
        Assert.Contains("Cart", said);
        Assert.Contains("Search", said);
        Assert.DoesNotContain("former", said);
        Assert.Contains("320 more elements not listed", said);
    }

    [Fact]
    public void AScrollGoesThereToo()
    {
        var phone = Phone(new() { ["xml"] = Page(Node("One", 100)), ["xml_after_input"] = Page(Node("Two", 100)) });
        var result = Run("act", """{"steps": [{"do": "scroll", "direction": "down"}]}""", phone, Opened);
        Assert.Contains("✓ scroll", Said(result));
        Assert.StartsWith("scroll 540 ", Hidden(result)[^1]);
        UserLeftAlone(result);
    }

    // Fold, 2026-12-31: asleep, Samsung's Settings scroll by whole pages; "Security", under the search bar that floats at the
    // bottom of the list, left by the top without having been seen clear, and was told missing.
    [Theory]
    [InlineData(1870, true)]   // under the bar: the finger's own notch
    [InlineData(2300, false)]  // not there yet: a page will do
    public void WhatABarHidesIsNotJumpedOverByAPage(int at, bool finger)
    {
        static string Row(string text, int top) => top >= 2000 ? "" : $"<node text='{text}' package='com.example.app' class='android.widget.TextView' bounds='[178,{top}][725,{top + 60}]' enabled='true' drawing-order='1'/>";
        static string List(int at) => Page("<node class='androidx.recyclerview.widget.RecyclerView' package='com.example.app' bounds='[0,0][1080,2000]' scrollable='true' enabled='true' drawing-order='1'>" + Row("Display", at - 900) + Row("Security", at)
            + "</node><node class='android.widget.LinearLayout' package='com.example.app' resource-id='search_plate' bounds='[0,1830][1080,1990]' clickable='true' enabled='true' drawing-order='2'/>");
        var phone = Phone(new() { ["xml"] = List(at), ["xml_after_input"] = List(at - 1000) });
        var result = Run("act", """{"steps": [{"do": "scroll", "until": "Security"}]}""", phone, Opened);
        Assert.Contains("✓ scroll: \"Security\" found", Said(result));
        Assert.Matches(finger ? @"^scroll \d+ \d+ \d+ \d+ 1$" : @"^scroll \d+ \d+ \d+ \d+$", Hidden(result)[^1]);
    }

    [Fact]
    public void AGestureThatASleepingPhoneDropsWakesItOnceAndSaysSo()
    {
        var phone = Phone(new() { ["xml"] = Page(Node("Open", 100)), ["xml_after_input"] = Page(Node("Page two", 100)), ["asleep"] = 1 });
        var result = Run("act", """{"steps": [{"do": "tap", "target": "Open"}]}""", phone, Opened);
        Assert.Contains("✓ tap", Said(result));
        Assert.Contains("its screen was turned on", Said(result));
        Assert.Single(result["commands"]!.AsArray(), c => c!.ToString() == "input keyevent KEYCODE_WAKEUP");
        Assert.Single(Hidden(result), c => c.StartsWith("tap ", StringComparison.Ordinal));
    }

    [Fact]
    public void TextIsWrittenWithoutTheUsersClipboard()
    {
        const string cls = "android.widget.EditText";
        var phone = Phone(new() { ["xml"] = Page(Node("", 100, "clickable='true' editable='true' focused='true'", cls)), ["xml_after_input"] = Page(Node("été", 100, "clickable='true' editable='true' focused='true'", cls)) });
        var result = Run("act", """{"steps": [{"do": "type", "text": "été"}]}""", phone, Opened);
        Assert.Contains("✓ type", Said(result));
        Assert.Equal("type été", Hidden(result)[^1]);
        UserLeftAlone(result);
    }

    [Fact]
    public void AnOutwardGestureStillNeedsTheUsersYes()
    {
        var result = Run("act", """{"steps": [{"do": "tap", "target": "Send"}]}""", Phone(new() { ["xml"] = Page(Node("Send", 100)) }), Opened);
        Assert.Contains("✗ tap", Said(result));
        Assert.DoesNotContain(Hidden(result), c => c.StartsWith("tap", StringComparison.Ordinal));
    }

    [Fact]
    public void HomeClosesIt()
    {
        var result = Run("act", """{"steps": [{"do": "key", "keys": "home"}]}""", Phone(new() { ["xml"] = Page(Node("Open", 100)) }), Opened);
        Assert.Contains("background screen closed", Said(result));
        Assert.Equal("close", Hidden(result)[^1]);
        UserLeftAlone(result);
    }

    [Fact]
    public void AClosedScreenIsSaidAndNeverReplacedByTheUsers()
    {
        var phone = Phone(new() { ["xml"] = Page(Node("Open", 100)), ["gone"] = true });
        var result = Run("act", """{"steps": [{"do": "tap", "target": "Open"}]}""", phone, Opened);
        Assert.Contains("launch the app again", Said(result));
        UserLeftAlone(result);
    }

    [Fact]
    public void TheUsersScreenIsUsedWhenAskedFor()
    {
        var phone = Phone(new() { ["xml"] = Page(Node("Unseen", 100)) });
        phone["state"] = $"mWakefulness=Awake\nisKeyguardShowing=false\nmCurrentFocus=Window{{user u0 {App}/.Main}}";
        phone["xml"] = Page(Node("Seen", 100));
        var result = Run("launch", $$"""{"app": "{{App}}", "screen": "phone"}""", phone, Opened);
        Assert.Contains("Seen", Said(result));
        Assert.Equal("close", Hidden(result)[^1]);
        Assert.Contains(result["commands"]!.AsArray(), c => c!.ToString().Replace("'", "").StartsWith("am start -W", StringComparison.Ordinal));
    }

    [Fact]
    public void APhoneThatCannotFallsBackAndSaysSo()
    {
        var phone = Phone(new() { ["refused"] = "Android 12" });
        phone["state"] = $"mWakefulness=Awake\nisKeyguardShowing=false\nmCurrentFocus=Window{{user u0 {App}/.Main}}";
        phone["xml"] = Page(Node("Seen", 100));
        var result = Run("act", """{"steps": [{"do": "wait", "text": "Seen"}]}""", phone, Opened);
        Assert.Contains("✓ wait", Said(result));
        var opened = Run("launch", $$"""{"app": "{{App}}"}""", phone);
        Assert.Contains("Opened: " + App, Said(opened));
        Assert.Contains("no background screen", Said(opened));
    }

    [Fact]
    public void NothingOpenThereIsAnErrorNotTheUsersScreen()
    {
        var result = Run("look", """{"screen": "background"}""", Phone(new() { ["xml"] = Page(Node("Open", 100)) }));
        Assert.Contains("launch(app) opens it there first", Said(result));
    }

    [Fact]
    public void SeveralItemsAreCheckedInOneStepAndReadBack()
    {
        var phone = Phone(new() { ["xml"] = Page(Box("A", 100, false), Box("B", 300, false), Box("C", 500, false)), ["xml_after_input"] = Page(Box("A", 100, true), Box("B", 300, false), Box("C", 500, false)) });
        var one = Run("act", """{"steps": [{"do": "tap", "targets": ["A"]}]}""", phone, Opened);
        Assert.Contains("✓ tap: 1 of 1 changed", Said(one));
        var two = Run("act", """{"steps": [{"do": "tap", "targets": ["A", "C"]}]}""", phone, Opened);
        Assert.Contains("~ tap: 1 of 2 changed, not read back: C", Said(two));
        Assert.Equal(["tap 100 150", "tap 100 550"], Hidden(two).Skip(1).Select(c => c.Split(" |")[0]));
    }

    [Theory]
    [InlineData("""["A", "Delete"]""", "neither on nor off")]
    [InlineData("""["A", "A"]""", "named twice")]
    [InlineData("""["A", "Z"]""", "Target not found")]
    public void NothingIsPressedWhenOneOfTheItemsIsWrong(string targets, string why)
    {
        var phone = Phone(new() { ["xml"] = Page(Box("A", 100, false), Node("Delete", 300)) });
        var result = Run("act", "{\"steps\": [{\"do\": \"tap\", \"targets\": " + targets + "}]}", phone, Opened);
        Assert.Contains(why, Said(result));
        Assert.Single(Hidden(result));
    }

    /// <summary>Several engines in turn on one phone and one state folder, as when an update replaces the running one.</summary>
    private sealed class Desk(JsonObject phone)
    {
        public readonly ConfiguredPhone Phone = new(phone);
        public string Folder => folder;
        private readonly string folder = Path.Join(TestPaths.Root, "hidden-" + Guid.NewGuid().ToString("N"));
        private NativeEngine? engine;
        public ConfiguredAdb Adb = null!;
        /// <summary>How long an app at work elsewhere is waited for.</summary>
        public double Held { get; init; }
        public void NewEngine() => engine = new(Adb = new(Phone), Phone, folder, () => new ConfiguredControl(Phone)) { HeldAppSeconds = Held };
        public NativeEngine? Swap(NativeEngine? other)
        {
            var was = engine;
            engine = other;
            return was;
        }
        public void Expire(string session) => engine!.CloseSession(session);
        public string Call(string session, string tool, string args)
        {
            if (engine is null)
                NewEngine();
            var before = NativeSafety.Session.Value;
            NativeSafety.Session.Value = session;
            try
            {
                return string.Join("\n", engine!.Execute(tool, JsonNode.Parse(args)!.AsObject())["content"]!.AsArray().Select(b => b!["text"]?.ToString() ?? ""));
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException) { return "✗ " + e.Message; }
            finally { NativeSafety.Session.Value = before; }
        }
    }
    private const string Launch = $$"""{"app": "{{App}}"}""";

    [Fact]
    public void ANewEngineStillKnowsWhereTheSessionWorks()
    {
        var phone = Phone(new() { ["xml"] = Page(Node("Unseen", 100)) });
        var desk = new Desk(phone);
        desk.Call("s1", "launch", Launch);
        desk.NewEngine();
        Assert.Contains("Unseen", desk.Call("s1", "look", "{}"));
        // The helper went with the former engine: said, and never the user's screen instead.
        desk.Phone.Configuration["hidden"]!["gone"] = true;
        desk.NewEngine();
        Assert.Contains("launch the app again", desk.Call("s1", "look", "{}"));
        Assert.Contains("launch the app again", desk.Call("s1", "look", "{}"));
    }

    [Fact]
    public void ConversationsThatShareASessionNameTheirScreen()
    {
        var desk = new Desk(Phone(new() { ["xml"] = Page(Node("Unseen", 100)) }));
        var opened = desk.Call("stateless-claude", "launch", Launch);
        var name = System.Text.RegularExpressions.Regex.Match(opened, "screen=\"(b[a-z]{6})\"").Groups[1].Value;
        Assert.NotEmpty(name);
        Assert.Contains("Which screen? Give screen=\"" + name, desk.Call("stateless-claude", "look", "{}"));
        Assert.Contains("Unseen", desk.Call("stateless-claude", "look", "{\"screen\": \"" + name + "\"}"));
        Assert.Contains("closed", desk.Call("stateless-claude", "look", "{\"screen\": \"bzzzzzz\"}"));
        // Said too when no view is asked for: the next step would otherwise not know where it is.
        Assert.Matches("Give screen=\"b[a-z]{6}\"", desk.Call("stateless-claude", "launch", """{"app": "com.example.app", "then": "none"}"""));
        Assert.DoesNotContain("Give screen", desk.Call("s1", "launch", Launch));
    }

    [Fact]
    public void AnAppHeldByAScreenOfTheSameClientIsNamedWithItsScreen()
    {
        var desk = new Desk(Phone(new() { ["xml"] = Page(Node("Unseen", 100)) }));
        var name = System.Text.RegularExpressions.Regex.Match(desk.Call("stateless-claude", "launch", Launch), "screen=\"(b[a-z]{6})\"").Groups[1].Value;
        desk.Phone.Configuration["hidden"]!["busy"] = true;
        var refused = desk.Call("stateless-claude", "launch", Launch);
        Assert.Contains($"already open on the background screen {name}, unused for 9 s", refused);
        Assert.Contains($"screen=\"{name}\"", refused);
        // Nothing opened under another name: it is not offered.
        Assert.Contains($"Give screen=\"{name}\" (", desk.Call("stateless-claude", "look", "{}"));
        // Once the other is closed, the steps meant for the launch that was refused still never go to the user's screen.
        desk.Call("stateless-claude", "look", """{"screen": "phone"}""");
        desk.Call("stateless-claude", "act", $$"""{"screen": "{{name}}", "steps": [{"do": "key", "keys": "home"}]}""");
        Assert.Contains("the last launch opened nothing", desk.Call("stateless-claude", "act", """{"steps": [{"do": "key", "keys": "back"}]}"""));
        // To anyone else, neither its name nor the way in.
        foreach (var other in new[] { "stateless-codex", "s1" })
        {
            var told = desk.Call(other, "launch", Launch);
            Assert.Contains("Another conversation is at work in this app in the background, unused for 9 s", told);
            Assert.Contains("left it alone for 30 s", told);
            Assert.DoesNotContain(name, told);
        }
    }

    [Theory]
    [InlineData("stateless-claude", "{\"app\": \"com.example.app\", \"screen\": \"background\"}")]
    [InlineData("stateless-codex", Launch)]
    [InlineData("s1", Launch)]
    public void AnAppAtWorkElsewhereIsWaitedForAndOpenedOnceFree(string session, string launch)
    {
        var desk = new Desk(Phone(new() { ["xml"] = Page(Node("Unseen", 100)) })) { Held = 40 };
        desk.Call("stateless-claude", "launch", Launch);
        desk.Phone.Configuration["hidden"]!["busy_for"] = 3;
        Assert.Contains("Opened in the background", desk.Call(session, "launch", launch));
        Assert.Equal(0, desk.Phone.Configuration["hidden"]!["busy_for"]!.GetValue<int>());
        // One screen was asked for, one name is known, whatever the tries.
        if (session == "stateless-codex")
            Assert.DoesNotContain(" or ", desk.Call(session, "look", "{}").Split('(')[0]);
    }

    [Fact]
    public void TheUsersYesIsNotSpentByAnAppAtWorkElsewhere()
    {
        var desk = new Desk(Phone(new() { ["xml"] = Page(Node("Unseen", 100)) })) { Held = 40 };
        const string Call = """{"action": "android.intent.action.CALL", "data": "tel:0639980001", "app": "com.example.app", "confirm": true}""";
        var asked = desk.Call("s1", "launch", Call);
        var accord = System.Text.RegularExpressions.Regex.Match(asked, "accord=([0-9a-f]{48})").Groups[1].Value;
        Assert.True(accord.Length > 0, asked);
        desk.Phone.Configuration["hidden"]!["busy_for"] = 2;
        var agreed = Call.Replace("}", ", \"accord\": \"" + accord + "\"}", StringComparison.Ordinal);
        Assert.DoesNotContain("accord=", desk.Call("s1", "launch", agreed));
        Assert.Single(desk.Phone.HiddenCalls, c => c.Contains("CALL", StringComparison.Ordinal));
        // Used once started.
        Assert.Contains("accord=", desk.Call("s1", "launch", agreed));
        Assert.Single(desk.Phone.HiddenCalls, c => c.Contains("CALL", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("look", "")]
    [InlineData("launch", ", \"app\": \"com.example.app\"")]
    [InlineData("act", ", \"steps\": [{\"do\": \"tap\", \"target\": \"Open\"}]")]
    public void ANameGivenByASessionThatHasNoneNeverLeadsToTheUsersScreen(string tool, string more)
    {
        var phone = Phone(new() { ["xml"] = Page(Node("Unseen", 100)) });
        phone["xml"] = Page(Node("Open", 100));
        var desk = new Desk(phone);
        desk.Call("s1", "look", """{"screen": "phone"}""");
        var said = desk.Call("s1", tool, "{\"screen\": \"bcdfghj\"" + more + "}");
        Assert.Contains("for clients without sessions", said);
        Assert.DoesNotContain("Open", said);
        // Its own screen is no answer either: another was asked for.
        desk.Call("s1", "launch", Launch);
        Assert.Contains("for clients without sessions", desk.Call("s1", tool, "{\"screen\": \"bcdfghj\"" + more + "}"));
        Assert.DoesNotContain(desk.Adb.Commands, c => c.Contains("input' 'tap", StringComparison.Ordinal));
        Assert.DoesNotContain(desk.Phone.HiddenCalls, c => c.StartsWith("tap", StringComparison.Ordinal));
    }

    [Fact]
    public void AListThatMovedUnderTheItemsStopsTheStep()
    {
        static string List(params (string Name, bool On)[] rows) => Page([.. rows.Select((r, i) => $"<node text='' content-desc='{r.Name}' resource-id='' package='{App}' class='android.widget.CheckBox' bounds='[0,{100 + 200 * i}][200,{200 + 200 * i}]' enabled='true' clickable='true' checkable='true' checked='{(r.On ? "true" : "false")}'/>")]);
        var phone = Phone(new() { ["xml"] = List(("A", false), ("B", false), ("C", false)), ["xml_after_input"] = List(("New", false), ("A", true), ("B", false)) });
        var result = Run("act", """{"steps": [{"do": "tap", "targets": ["A", "C"]}]}""", phone, Opened);
        Assert.Contains("C moved or was covered after 1 of 2", Said(result));
        Assert.Single(Hidden(result), c => c.StartsWith("tap ", StringComparison.Ordinal));
    }

    [Fact]
    public void AGestureThatMayHaveActedIsNeverSentAgain()
    {
        var phone = Phone(new() { ["xml"] = Page(Node("Open", 100)), ["unconfirmed"] = true });
        var result = Run("act", """{"steps": [{"do": "tap", "target": "Open"}]}""", phone, Opened);
        Assert.Contains("? tap", Said(result));
        Assert.Single(Hidden(result), c => c.StartsWith("tap ", StringComparison.Ordinal));
        UserLeftAlone(result);
    }

    [Fact]
    public void ASessionThatExpiredAndCameBackIsNotOnTheUsersScreen()
    {
        var desk = new Desk(Phone(new() { ["xml"] = Page(Node("Unseen", 100)) }));
        desk.Call("s1", "launch", Launch);
        desk.Expire("s1");
        Assert.Equal("close", desk.Phone.HiddenCalls[^1]);
        Assert.Contains("launch the app again", desk.Call("s1", "act", """{"steps": [{"do": "tap", "target": "Unseen"}]}"""));
    }

    [Fact]
    public void NumbersOfOneScreenNameNothingOnTheOther()
    {
        var phone = Phone(new() { ["xml"] = Page(Node("Unseen", 100)) });
        phone["state"] = $"mWakefulness=Awake\nisKeyguardShowing=false\nmCurrentFocus=Window{{user u0 {App}/.Main}}";
        phone["xml"] = Page(Node("Seen", 100));
        var desk = new Desk(phone);
        desk.Call("s1", "launch", Launch);
        var number = System.Text.RegularExpressions.Regex.Match(desk.Call("s1", "look", """{"screen": "phone"}"""), @"(\[\d+\]) Button ""Seen""").Groups[1].Value;
        Assert.NotEmpty(number);
        Assert.Contains("Unknown [N]", desk.Call("s1", "act", "{\"steps\": [{\"do\": \"tap\", \"target\": \"" + number + "\"}]}"));
    }

    [Fact]
    public void TwoEnginesKeepEachOthersScreens()
    {
        var desk = new Desk(Phone(new() { ["xml"] = Page(Node("Unseen", 100)) }));
        desk.Call("s0", "look", "{}");
        var first = desk.Swap(null);
        desk.Call("s1", "launch", Launch);
        desk.Swap(first);
        desk.Call("s2", "launch", Launch);
        desk.NewEngine();
        Assert.Contains("Unseen", desk.Call("s1", "look", "{}"));
        Assert.Contains("Unseen", desk.Call("s2", "look", "{}"));
    }

    [Fact]
    public void ARowThatMovedIsToldByItsWordsAroundABoxDeepInIt()
    {
        static string Row(string name, int top, bool on) => $"<node text='' content-desc='' resource-id='' package='{App}' class='android.widget.LinearLayout' bounds='[0,{top}][1080,{top + 100}]' enabled='true'><node text='' content-desc='' resource-id='' package='{App}' class='android.widget.FrameLayout' bounds='[0,{top}][200,{top + 100}]' enabled='true'><node text='' content-desc='' resource-id='box' package='{App}' class='android.widget.CheckBox' bounds='[0,{top}][100,{top + 100}]' enabled='true' clickable='true' checkable='true' checked='{(on ? "true" : "false")}'/></node><node text='{name}' content-desc='' resource-id='' package='{App}' class='android.widget.TextView' bounds='[300,{top}][900,{top + 100}]' enabled='true'/></node>";
        static string List(params (string Name, bool On)[] rows) => $"<hierarchy><node text='' content-desc='' resource-id='' package='{App}' class='androidx.recyclerview.widget.RecyclerView' bounds='[0,0][1080,2000]' enabled='true' scrollable='true'>{string.Concat(rows.Select((r, i) => Row(r.Name, 100 + 200 * i, r.On)))}</node></hierarchy>";
        var moved = Phone(new() { ["xml"] = List(("A", false), ("B", false), ("C", false)), ["xml_after_input"] = List(("New", false), ("A", true), ("B", false)) });
        Assert.Contains("moved or was covered after 1 of 2", Said(Run("act", """{"steps": [{"do": "tap", "targets": ["50,150", "50,550"]}]}""", moved, Opened)));
        var still = Phone(new() { ["xml"] = List(("A", false), ("B", false)), ["xml_after_input"] = List(("A", true), ("B", false)) });
        Assert.Contains("✓ tap: 1 of 1", Said(Run("act", """{"steps": [{"do": "tap", "targets": ["50,150"]}]}""", still, Opened)));
    }

    [Fact]
    public void StepsMeantForAnAppThatDidNotOpenNeverReachTheUsersScreen()
    {
        var phone = Phone(new() { ["busy"] = true });
        phone["state"] = "mWakefulness=Awake\nisKeyguardShowing=false\nmCurrentFocus=Window{user u0 com.example.other/.Main}";
        phone["xml"] = Page(Node("Open", 100));
        var desk = new Desk(phone);
        Assert.Contains("Another conversation", desk.Call("s1", "launch", Launch));
        Assert.Contains("launch the app again", desk.Call("s1", "act", """{"steps": [{"do": "tap", "target": "Open"}]}"""));
        Assert.DoesNotContain(desk.Adb.Commands, c => c.Contains("input", StringComparison.Ordinal));
    }

    [Fact]
    public void AllTheItemsThatCannotBeCheckedAreNamedAtOnce()
    {
        var phone = Phone(new() { ["xml"] = Page(Box("A", 100, false)) });
        var said = Said(Run("act", """{"steps": [{"do": "tap", "targets": ["A", "Y", "Z"]}]}""", phone, Opened));
        Assert.Contains("nothing pressed, 2 of 3 cannot be: Y: Target not found; Z: Target not found", said);
    }

    [Fact]
    public void ARefusalBeforeAnythingStartsKeepsTheSessionOffTheUsersScreen()
    {
        var desk = new Desk(Phone(new() { ["xml"] = Page(Node("Unseen", 100)) }));
        Assert.Contains("not found", desk.Call("s1", "launch", """{"app": "com.example.missing"}"""));
        Assert.Contains("launch the app again", desk.Call("s1", "act", """{"steps": [{"do": "tap", "target": "Open"}]}"""));
    }

    [Fact]
    public void ASessionThatHasSeenNothingDoesNotActOnTheUsersScreen()
    {
        var phone = Phone(new() { ["xml"] = Page(Node("Unseen", 100)) });
        phone["state"] = $"mWakefulness=Awake\nisKeyguardShowing=false\nmCurrentFocus=Window{{user u0 {App}/.Main}}";
        phone["xml"] = Page(Node("Open", 100));
        phone["xml_after_input"] = Page(Node("Page two", 100));
        var desk = new Desk(phone);
        const string tap = """{"steps": [{"do": "tap", "target": "Open"}]}""";
        Assert.Contains("no screen yet", desk.Call("renewed", "act", tap));
        desk.Call("renewed", "look", "{}");
        Assert.Contains("✓ tap", desk.Call("renewed", "act", tap));
    }

    [Fact]
    public void TheFallbackIsSaidInItsOwnAnswerOnALockedPhone()
    {
        var desk = new Desk(Phone(new() { ["refused"] = "Android 12" }));
        Assert.Contains("no background screen", desk.Call("s1", "launch", Launch));
        Assert.DoesNotContain("no background screen", desk.Call("s2", "launch", """{"app": "com.example.app", "screen": "phone"}"""));
    }

    [Fact]
    public void ASteadyUseIsWrittenDownAgain()
    {
        var desk = new Desk(Phone(new() { ["xml"] = Page(Node("Unseen", 100)) }));
        desk.Call("s1", "launch", Launch);
        var file = Path.Join(desk.Folder, "hidden-screens.json");
        var written = File.ReadAllText(file);
        File.WriteAllText(file, "{}");
        desk.Call("s1", "look", "{}");
        Assert.Equal("{}", File.ReadAllText(file));  // written less than a minute ago
        Assert.Contains("s1", written);
    }

    [Fact]
    public void ADragNeverLeavesTheHiddenScreenEvenInALauncher()
    {
        var phone = Phone(new() { ["xml"] = Page(Node("One", 100), Node("Two", 900)), ["xml_after_input"] = Page(Node("Two", 100), Node("One", 900)) });
        var result = Run("act", """{"steps": [{"do": "drag", "target": "One", "to": "Two"}]}""", phone, Opened);
        Assert.StartsWith("draganddrop 100 150 100 950", Hidden(result)[^1]);
        UserLeftAlone(result);
    }

    [Fact]
    public void WebAndMapNoteFollowTheScreenOfTheirConversation()
    {
        var phone = Phone(new() { ["xml"] = Page(Node("Unseen row", 100)) });
        phone["state"] = "mWakefulness=Awake\nisKeyguardShowing=false\nmCurrentFocus=Window{user u0 com.example.chat/.Main}";
        var desk = new Desk(phone);
        var name = System.Text.RegularExpressions.Regex.Match(desk.Call("stateless-claude", "launch", Launch), "screen=\"(b[a-z]{6})\"").Groups[1].Value;
        Assert.Contains("Which screen?", desk.Call("stateless-claude", "web", "{}"));
        // Neither the list of tabs nor a numbered tab is on a screen.
        Assert.DoesNotContain("Which screen?", desk.Call("stateless-claude", "web", """{"action": "tabs"}"""));
        Assert.DoesNotContain("Which screen?", desk.Call("stateless-claude", "web", "{\"screen\": \"" + name + "\"}"));
        // The page of the agent, never the chat the user has in front.
        var noted = desk.Call("s1", "launch", Launch) + desk.Call("s1", "map", """{"action": "note", "path": "Settings > Example"}""");
        Assert.DoesNotContain("example.chat", noted);
        Assert.Contains("noted", noted);
    }

    [Fact]
    public void TheNameOfAScreenIsNeverTakenForACode()
    {
        for (var i = 0; i < 50; i++)
        {
            var desk = new Desk(Phone(new() { ["xml"] = Page(Node("Verification code", 100)) }));
            var name = System.Text.RegularExpressions.Regex.Match(desk.Call("stateless-claude", "launch", Launch), "screen=\"(\\w+)\"").Groups[1].Value;
            Assert.Equal($"Your code: screen=\"{name}\"", NativeSafety.MaskCodes($"Your code: screen=\"{name}\"", context: true));
        }
    }
}
