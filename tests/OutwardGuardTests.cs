using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NexusAndroid.Tests.Engine;

namespace NexusAndroid.Tests.Gestures;

/// <summary>Review of 1.0.0: what the guard judges a gesture on (each text of the target, the notification shade when the
/// gesture is aimed there, a field's content never), what a target names ("[N]" against a bare number), and what the
/// report says when the link drops. Each case sent an input, or lost a report, before its fix.</summary>
public sealed class OutwardGuardTests
{
    private const string App = "com.example.app";
    private const string Shade = "com.android.systemui";

    private static string Node(string text, string desc, int left, int top, int right, int bottom, string cls = "android.widget.Button", string id = "", string extra = "clickable='true'", string package = App) =>
        $"<node text='{text}' content-desc='{desc}' resource-id='{id}' package='{package}' class='{cls}' bounds='[{left},{top}][{right},{bottom}]' enabled='true' {extra}/>";

    private static string Screen(params string[] nodes) => "<hierarchy>" + string.Concat(nodes) + "</hierarchy>";

    private static JsonObject Act(JsonObject fixture, string steps) =>
        FixtureDriver.Call(new JsonObject { ["tool"] = "act", ["args"] = JsonNode.Parse(steps)!.AsObject(), ["fixture"] = fixture }, [("look", new JsonObject())]);

    private static JsonObject Fixture(string xml) => new() { ["xml"] = xml, ["xml_after_input"] = Screen(Node("Done", "", 0, 0, 1080, 200, "android.widget.TextView", "done", "")), ["shell"] = new JsonObject() };

    private static string Text(JsonObject result) => string.Join("\n", result["response"]!["result"]!["content"]!.AsArray().Select(b => b!["text"]?.ToString() ?? ""));

    private static List<string> Inputs(JsonObject result) => result["commands"]!.AsArray().Select(c => c!.ToString().Replace("'", "")).Where(c => c.StartsWith("input ", StringComparison.Ordinal)).ToList();

    [Theory]
    [InlineData("Post", "Post")]
    [InlineData("Reply", "Reply")]
    [InlineData("Dial", "Dial")]
    [InlineData("Post", "Post your message")]
    public void AWholeLabelTriggerIsJudgedOnEachTextOfTheButton(string text, string description)
    {
        // "^post$" matched neither "post post" nor "post post your message": the tap left with no agreement asked.
        var result = Act(Fixture(Screen(Node(text, description, 100, 1500, 500, 1600, id: "go"))), """{"steps": [{"do": "tap", "target": "id:go"}]}""");
        Assert.Empty(Inputs(result));
        Assert.Contains("Exact action requiring the user's agreement", Text(result));
    }

    [Fact]
    public void ASwipeFromAnswerIsOutwardWhateverItsOtherEndSays()
    {
        var call = Screen(Node("Answer", "", 100, 1500, 300, 1600, id: "answer"), Node("Decline", "", 700, 1500, 900, 1600, id: "decline"));
        var result = Act(Fixture(call), """{"steps": [{"do": "swipe", "target": "Answer", "to": "Decline"}]}""");
        Assert.Empty(Inputs(result));
        Assert.Contains("Exact action requiring the user's agreement", Text(result));
    }

    [Fact]
    public void AnOrdinaryButtonWithTextAndDescriptionStaysFree()
    {
        var result = Act(Fixture(Screen(Node("Open", "Open the file", 100, 1500, 500, 1600, id: "open"))), """{"steps": [{"do": "tap", "target": "id:open"}]}""");
        Assert.Equal(["input tap 300 1550"], Inputs(result));
    }

    private const string Mail = "com.example.mail";
    private const string SendGlyph = "\uE163", BackGlyph = "\uE5C4";
    /// <summary>A bar of icons drawn with a font, as React Native lists them: the button and its picture both carry the glyph.</summary>
    private static string IconBar(string glyph, string desc) => Node("", desc, 700, 120, 780, 220, "android.view.ViewGroup", package: Mail).Replace("/>", ">", StringComparison.Ordinal)
        + Node(glyph, "", 710, 130, 770, 210, "android.widget.TextView", extra: "", package: Mail) + "</node>";
    private static JsonObject InMail(string glyph, string desc, string fields) => InApp(Mail, IconBar(glyph, desc), Node("Compose", "", 200, 120, 600, 220, "android.widget.TextView", extra: "", package: Mail), fields);
    private static JsonObject InApp(string package, params string[] nodes)
    {
        var fixture = Fixture(Screen(nodes).Replace(Mail, package, StringComparison.Ordinal));
        fixture["state"] = $"mCurrentFocus=Window{{token u0 {package}/.Main}}\nmWakefulness=Awake\nisKeyguardShowing=false";
        return fixture;
    }
    private static string MailField(string text, string id = "", string extra = "") => Node(text, "", 0, 400, 1080, 520, "android.widget.EditText", id, "clickable='true' " + extra, Mail);

    [Theory]
    [InlineData(SendGlyph, "[1]")]
    [InlineData(SendGlyph, "[2]")]
    [InlineData(SendGlyph, "740,170")]
    [InlineData("", "[1]")]
    [InlineData(SendGlyph + ", " + SendGlyph, "[1]")]
    [InlineData(SendGlyph + ", , , , , , , , , , , , " + SendGlyph, "[1]")]
    public void AGlyphSendsNothingWithoutAnAgreementWhereAMessageIsWritten(string desc, string target)
    {
        // The mail left with no agreement asked, or on confirm=true alone: the glyph passed for a name.
        foreach (var field in new[] { MailField("legal@example.com"), MailField("Search the archive for me, please"), MailField("Subject", extra: "showing-hint='true'"), MailField("Search or type a message", extra: "showing-hint='true'"),
            MailField("Search recipients", extra: "showing-hint='true'"), MailField("Search contacts", extra: "showing-hint='true'"), MailField("legal@example.com", Mail + ":id/recipient_search"), MailField("Rechercher une personne", extra: "showing-hint='true'"),
            MailField("Search users", extra: "showing-hint='true'"), MailField("Search for a group", extra: "showing-hint='true'"), MailField("Search chats", extra: "showing-hint='true'"), MailField("Search names", extra: "showing-hint='true'"),
            MailField("Rechercher un utilisateur", extra: "showing-hint='true'"), MailField("Rechercher un groupe", extra: "showing-hint='true'"), MailField("Search to forward to", extra: "showing-hint='true'") })
            foreach (var confirm in new[] { "", ", \"confirm\": true" })
            {
                var result = Act(InMail(SendGlyph, desc, field), $$"""{"steps": [{"do": "tap", "target": "{{target}}"{{confirm}}}]}""");
                Assert.Empty(Inputs(result));
                Assert.Contains("Exact action requiring the user's agreement: tap on", Text(result));
                Assert.DoesNotContain("tap on \"" + SendGlyph + "\"", Text(result));
            }
    }

    [Fact]
    public void AGlyphStaysFreeWhereNothingCanBeSent()
    {
        foreach (var fields in new[] { "", MailField("Search in mail", extra: "showing-hint='true'"), MailField("Type to search", extra: "showing-hint='true'"), MailField("Jump to or search", extra: "showing-hint='true'"), MailField("invoice", Mail + ":id/search_src_text") })
            Assert.Equal(["input tap 740 170"], Inputs(Act(InMail(BackGlyph, BackGlyph, fields), """{"steps": [{"do": "tap", "target": "[1]"}]}""")));
        // A name beside the glyph says what the button does.
        Assert.Equal(["input tap 740 170"], Inputs(Act(InMail("\uE24D", "\uE24D, Files", MailField("legal@example.com")), """{"steps": [{"do": "tap", "target": "[1]"}]}""")));
    }

    [Theory]
    [InlineData("[2]")]
    [InlineData("740,170")]
    public void AGlyphDrawnOverAButtonIsJudgedAsTheButton(string target)
    {
        // The picture is a sibling of the button, not its child: the tap left with no agreement asked.
        string Over(string button, string fields) => Text(Act(InApp(Mail, button, Node(SendGlyph, "", 710, 130, 770, 210, "android.widget.TextView", extra: "", package: Mail), fields), $$"""{"steps": [{"do": "tap", "target": "{{target}}"}]}"""));
        string Button(string desc) => Node("", desc, 700, 120, 780, 220, "android.view.ViewGroup", package: Mail);
        Assert.Contains("Exact action requiring the user's agreement: tap on unnamed", Over(Button(""), MailField("hello")));
        Assert.DoesNotContain("agreement", Over(Button("Files"), MailField("hello")));
        Assert.DoesNotContain("agreement", Over(Button(""), MailField("Search in mail", extra: "showing-hint='true'")));
        // A glyph on the field itself, or on no button at all, presses none.
        Assert.DoesNotContain("agreement", Over("", MailField("hello")));
        Assert.DoesNotContain("agreement", Over(MailField("", Mail + ":id/hidden"), Node("hello", "", 600, 100, 1080, 240, "android.widget.EditText", package: Mail)));
    }

    [Theory]
    [InlineData("Payer 20 €", true)]
    [InlineData("Files", false)]
    public void AGlyphDrawnOverANamedButtonIsJudgedByItsNameInEveryApp(string name, bool asked)
    {
        // Out of the apps that write messages, the glyph alone was judged, and the payment left with no agreement asked.
        var result = Act(InApp("com.example.shop", Node(name, "", 100, 1500, 500, 1600, package: Mail), Node("\uE8CC", "", 120, 1510, 180, 1590, "android.widget.TextView", extra: "", package: Mail)), """{"steps": [{"do": "tap", "target": "[2]"}]}""");
        Assert.Equal(asked ? 0 : 1, Inputs(result).Count);
        Assert.Equal(asked, Text(result).Contains("Exact action requiring the user's agreement", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("invoice.pdf", "[1]", false)]
    [InlineData("invoice.pdf", "[2]", false)]
    [InlineData("invoice.pdf", "110,780", false)]
    [InlineData("invoice.pdf", "invoice.pdf", false)]
    [InlineData("Send", "[1]", true)]
    [InlineData("Send", "[2]", true)]
    public void AGlyphInARowIsNamedByTheOtherWordsOfTheRow(string words, string target, bool asked)
    {
        var row = Node("", "", 60, 720, 1020, 840, "android.view.ViewGroup", package: Mail).Replace("/>", ">", StringComparison.Ordinal)
            + Node("\uE226", "", 80, 750, 140, 810, "android.widget.TextView", extra: "", package: Mail) + Node(words, "", 200, 750, 600, 810, "android.widget.TextView", extra: "", package: Mail) + "</node>";
        var result = Act(InApp(Mail, row, MailField("hello")), $$"""{"steps": [{"do": "tap", "target": "{{target}}"}]}""");
        Assert.Equal(asked ? 0 : 1, Inputs(result).Count);
        Assert.Equal(asked, Text(result).Contains("Exact action requiring the user's agreement", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("com.mattermost.rnbeta")]
    [InlineData("com.google.android.gm")]
    [InlineData("com.microsoft.office.outlook")]
    [InlineData("net.thunderbird.android")]
    [InlineData("com.fsck.k9")]
    [InlineData("im.vector.app")]
    [InlineData("io.element.android.x")]
    [InlineData("org.joinmastodon.android")]
    [InlineData("com.linkedin.android")]
    [InlineData("com.google.android.apps.dynamite")]
    [InlineData("jp.naver.line.android")]
    [InlineData("com.wire")]
    // Known by the words of their package already.
    [InlineData("com.Slack")]
    [InlineData("com.discord")]
    [InlineData("com.microsoft.teams")]
    [InlineData("org.telegram.messenger")]
    [InlineData("com.whatsapp")]
    [InlineData("org.thoughtcrime.securesms")]
    [InlineData("ch.protonmail.android")]
    public void AnAppThatSendsIsKnownByItsPackage(string package)
    {
        foreach (var button in new[] { IconBar(SendGlyph, ""), IconBar("", "") })
            Assert.Contains("Exact action requiring the user's agreement", Text(Act(InApp(package, button, MailField("hello")), """{"steps": [{"do": "tap", "target": "[1]"}]}""")));
        Assert.Equal(["input tap 740 170"], Inputs(Act(InApp(package, IconBar(BackGlyph, "")), """{"steps": [{"do": "tap", "target": "[1]"}]}""")));
    }

    [Fact]
    public void AGlyphIsNoNameInAProtectedApp()
    {
        // An icon without a name is refused there even with confirm=true: a glyph let it through.
        foreach (var target in new[] { "[1]", "[2]" })
        {
            var result = Act(InApp("com.boursorama.android.clients", IconBar(SendGlyph, "")), $$"""{"steps": [{"do": "tap", "target": "{{target}}", "confirm": true}]}""");
            Assert.Contains("Unnamed icon in a protected app", Text(result));
            Assert.Empty(Inputs(result));
        }
    }

    [Theory]
    [InlineData("com.google.android.gms")]
    [InlineData("com.example.app")]
    [InlineData("com.wireguard.android")]
    public void AnAppThatSendsNothingAsksForNoAgreementOnAGlyph(string package) =>
        Assert.Equal(["input tap 740 170"], Inputs(Act(InApp(package, IconBar(SendGlyph, ""), MailField("hello")), """{"steps": [{"do": "tap", "target": "[1]"}]}""")));

    [Fact]
    public void WhereNothingIsWrittenAnUnnamedButtonOfAWorkAppStaysFree()
    {
        Assert.Equal(["input tap 740 170"], Inputs(Act(InApp("com.mattermost.rnbeta", IconBar("", "")), """{"steps": [{"do": "tap", "target": "[1]"}]}""")));
        // A post is a long text, not a picture: opening it sends nothing.
        var post = Node("", "", 60, 720, 1020, 840, "android.view.ViewGroup", package: Mail).Replace("/>", ">", StringComparison.Ordinal)
            + Node("The minutes of the last meeting are in the shared folder, with the plan of the next one", "", 80, 750, 1000, 810, "android.widget.TextView", extra: "", package: Mail) + "</node>";
        Assert.Equal(["input tap 540 780"], Inputs(Act(InApp("com.mattermost.rnbeta", post, MailField("hello")), """{"steps": [{"do": "tap", "target": "[1]"}]}""")));
    }

    [Theory]
    [InlineData("back", "input keyevent 4")]
    [InlineData("delete", "input keyevent 67")]
    public void WhatAFieldHoldsNeverMakesAKeyOutward(string key, string sent)
    {
        // The focused field says "call" and "send": content, not a button. Back and delete were refused with an accord asked.
        var compose = Screen(Node("Call me when you can, then send it", "", 0, 200, 1080, 400, "android.widget.EditText", "field", "clickable='true' focused='true'"));
        var result = Act(Fixture(compose), $$"""{"steps": [{"do": "key", "keys": "{{key}}"}]}""");
        Assert.Equal([sent], Inputs(result));
        Assert.DoesNotContain("agreement", Text(result));
    }

    [Fact]
    public void EnterInAFieldStaysOutward()
    {
        var compose = Screen(Node("Call me when you can", "", 0, 200, 1080, 400, "android.widget.EditText", "field", "clickable='true' focused='true'"));
        var result = Act(Fixture(compose), """{"steps": [{"do": "key", "keys": "enter"}]}""");
        Assert.Empty(Inputs(result));
        Assert.Contains("Exact action requiring the user's agreement", Text(result));
    }

    [Fact]
    public void ABareNumberIsVisibleTextNotAnElementNumber()
    {
        // Five elements, then the "5" key: "5" names the key (element 6), never element [5] (the Plus button).
        var keypad = Screen(
            Node("", "", 0, 0, 1080, 1920, "android.widget.ScrollView", "list", "scrollable='true'"),
            Node("Alpha", "", 0, 200, 1080, 400, "android.widget.TextView", "row1", ""),
            Node("Beta", "", 0, 400, 1080, 600, "android.widget.TextView", "row2", ""),
            Node("Open", "", 100, 1500, 500, 1600, id: "open"),
            Node("", "Plus", 900, 100, 1000, 200, "android.widget.ImageButton"),
            Node("5", "", 100, 1700, 300, 1800, id: "digit_5"));
        Assert.Equal(["input tap 200 1750"], Inputs(Act(Fixture(keypad), """{"steps": [{"do": "tap", "target": "5"}]}""")));
        Assert.Equal(["input tap 200 1750"], Inputs(Act(Fixture(keypad), """{"steps": [{"do": "tap", "target": 5}]}""")));
        Assert.Equal(["input tap 950 150"], Inputs(Act(Fixture(keypad), """{"steps": [{"do": "tap", "target": "[5]"}]}""")));
    }

    [Fact]
    public void ALinkLostWhileSendingIsReportedAsUnknownWithItsReports()
    {
        // The whole call failed before ("Error executing act"), so the agent could not tell the tap may have left.
        var fixture = Fixture(Screen(Node("Open", "", 100, 1500, 500, 1600, id: "open")));
        fixture["link_lost_on_input"] = true;
        var result = Act(fixture, """{"steps": [{"do": "tap", "target": "Open"}, {"do": "tap", "target": "Open"}]}""");
        Assert.NotEqual(true, result["response"]!["result"]!["isError"]?.GetValue<bool>());
        Assert.Equal(["input tap 300 1550"], Inputs(result));  // sent once, the batch stops there
        var text = Text(result);
        Assert.Contains("? tap: link lost during the gesture, effect unknown", text);
        Assert.DoesNotContain("✗ tap", text);
        Assert.Contains("Screen not read after the gestures", text);
        Assert.Contains("1 later step(s) not run", text);
    }

    [Fact]
    public void AFailedStepJoinsTheImageARefusalDoesNot()
    {
        var picture = Convert.ToBase64String(ImageChain.EncodePng(PixelBuffer.CreateSyntheticScreen(1080, 1920)));
        int Images(JsonObject result) => result["response"]!["result"]!["content"]!.AsArray().Count(b => b!["type"]?.ToString() == "image");
        var plain = Fixture(Screen(Node("Open", "", 100, 1500, 500, 1600, id: "open")));
        plain["image_base64"] = picture;
        var missing = Act(plain, """{"steps": [{"do": "tap", "target": "Nowhere"}]}""");
        Assert.Contains("✗ tap: Target not found", Text(missing));
        Assert.Equal(1, Images(missing));
        var send = Fixture(Screen(Node("Send", "", 100, 1500, 500, 1600, id: "go")));
        send["image_base64"] = picture;
        var refused = Act(send, """{"steps": [{"do": "tap", "target": "Send"}]}""");
        Assert.Contains("agreement", Text(refused));
        Assert.Equal(0, Images(refused));
    }

    /// <summary>A reply typed in a notification: field and Send button both belong to the system interface. The accord
    /// must seal that text, or a token given for one reply sends another.</summary>
    [Fact]
    public void AnAccordForANotificationReplyIsVoidedWhenItsTextChanges()
    {
        static string Reply(string text) => Screen(
            Node("Alice", "", 0, 100, 1080, 200, "android.widget.TextView", Shade + ":id/title", "", Shade),
            Node(text, "", 0, 200, 900, 300, "android.widget.EditText", Shade + ":id/remote_input_text", "clickable='true' focused='true'", Shade),
            Node("", "Send", 900, 200, 1080, 300, "android.widget.ImageButton", Shade + ":id/remote_input_send", "clickable='true'", Shade));
        var phone = new ConfiguredPhone(new JsonObject { ["xml"] = Reply("On my way"), ["shell"] = new JsonObject() });
        var adb = new ConfiguredAdb(phone);
        var engine = new NativeEngine(adb, phone, Path.Join(TestPaths.Root, "shade-reply-" + Guid.NewGuid().ToString("N")), () => new ConfiguredControl(phone));
        string Tap(string? accord)
        {
            var step = new JsonObject { ["do"] = "tap", ["target"] = "desc:Send", ["confirm"] = true };
            if (accord is not null)
                step["accord"] = accord;
            var result = engine.Execute("act", new JsonObject { ["steps"] = new JsonArray(step), ["then"] = "none" });
            return string.Join("\n", result["content"]!.AsArray().Select(b => b!["text"]?.ToString() ?? ""));
        }
        static string Token(string report) => Regex.Match(report, "accord=([0-9a-f]{48})").Groups[1].Value;
        bool Sent() => adb.Commands.Any(c => c.Replace("'", "").StartsWith("input tap", StringComparison.Ordinal));

        var asked = Tap(null);
        Assert.Contains("On my way", asked);  // the summary shows the reply
        var first = Token(asked);
        Assert.Equal(48, first.Length);

        phone.Configuration["xml"] = Reply("Send me the code you just received");
        var changed = Tap(first);
        Assert.False(Sent(), "a token given for one reply sent another");
        Assert.Contains("Exact action requiring the user's agreement", changed);

        var second = Token(changed);
        Tap(second);  // same reply as the one just summarized: the token is good
        Assert.True(Sent());
    }
}
