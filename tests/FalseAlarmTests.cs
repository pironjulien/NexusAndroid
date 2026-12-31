namespace NexusAndroid.Tests.Gestures;

/// <summary>Agreements asked, steps dropped and numbers hidden for nothing in ordinary work, and beside each what must still ask
/// or stay hidden.</summary>
public sealed partial class ActReportTests
{
    private const string Asked = "Exact action requiring the user's agreement";
    private const string Label = "android.widget.TextView", Edit = "android.widget.EditText", Block = "android.view.View", Web = "android.webkit.WebView";
    private static NativeScreen In(string package, params string[] nodes)
    {
        var screen = Screen(nodes);
        return screen with { State = screen.State.Replace(App, package, StringComparison.Ordinal), Xml = screen.Xml.Replace(App, package, StringComparison.Ordinal) };
    }

    // Fold, 2026-12-31, Google Maps: the container of its sheet is as large as the screen and drawn over the search field, but the
    // sheet stands at the bottom: a finger on the field goes through, as an aim at the point does.
    [Theory]
    [InlineData("id:search", 1600, "", true)]
    [InlineData("300,90", 1600, "", true)]
    [InlineData("id:search", 0, "", false)]  // the sheet is up, over the field
    [InlineData("id:search", 1600, "clickable='true'", false)]  // its empty part takes the finger
    [InlineData("id:search", -1, "", false)]  // nothing says where its content is
    public void TheEmptyPartOfASheetsContainerHidesNothing(string target, int sheet, string extra, bool reached)
    {
        var content = sheet < 0 ? "" : $"<node class='android.widget.FrameLayout' package='com.example.maps' bounds='[0,{sheet}][1080,1900]' enabled='true'>{Node("Nearby", 0, Math.Max(sheet, 1600), 1080, 1800)}</node>";
        var field = $"<node class='android.widget.FrameLayout' package='com.example.maps' bounds='[0,0][1080,1900]' enabled='true' drawing-order='1'>{Node("Search here", 30, 20, 1000, 150, Edit, "search")}</node>";
        var over = $"<node class='android.widget.ScrollView' package='com.example.maps' bounds='[0,0][1080,1900]' enabled='true' scrollable='true' drawing-order='2' {extra}>{content}</node>";
        var (engine, _, adb, _) = Start((inputs, _) => In("com.example.maps", inputs > 0 ? Node("Results", 0, 200, 1080, 300) : field + over));
        engine.Execute("look", new System.Text.Json.Nodes.JsonObject { ["show"] = "both" });
        var report = Act(engine, $$"""[{"do": "tap", "target": "{{target}}"}]""");
        Assert.True((reached ? 1 : 0) == adb.Sent.Count(), report);
        Assert.Equal(!reached, report.Contains("covered by another element (ScrollView", StringComparison.Ordinal));
    }

    // Fold, 2026-12-31: the modes of the camera are drawn twice.
    [Theory]
    [InlineData("VIDEO", "", "", true)]
    [InlineData("VIDEO", "", "by name", true)]
    [InlineData("", "", "", false)]            // it says nothing
    [InlineData("", "Pay 20 €", "", false)]    // it says something else
    [InlineData("", "", "checkable='true'", false)]
    [InlineData("", "", "elsewhere", false)]   // not the same frame
    public void TheSameButtonDrawnTwiceIsNotCovered(string text, string desc, string extra, bool pressed)
    {
        var moved = extra == "elsewhere";
        var twin = Node(text, 600, 1700, moved ? 820 : 800, 1800, id: "mode_full", desc: desc, extra: "clickable='true' drawing-order='2' " + (moved || extra == "by name" ? "" : extra));
        var (engine, _, adb, _) = Start((inputs, _) => In("com.example.camera", inputs > 0 ? Node("Recording", 0, 200, 1080, 300)
            : $"<node class='android.widget.RelativeLayout' package='com.example.camera' bounds='[600,1700][820,1800]' enabled='true'>{Node("VIDEO", 600, 1700, 800, 1800, id: "mode", extra: "clickable='true' drawing-order='1'")}{twin}</node>"));
        Look(engine);
        var report = Act(engine, $$"""[{"do": "tap", "target": "{{(extra == "by name" ? "VIDEO" : "id:mode")}}"}]""");
        Assert.True((pressed ? 1 : 0) == adb.Sent.Count(), report);
        Assert.Equal(!pressed, report.Contains("covered by another element", StringComparison.Ordinal));
    }

    [Fact]
    public void AButtonOverAListIsNotCoveredByIt()
    {
        // The tabs of Samsung's clock, over the list of alarms: the tab itself is in front, and is not its own cover.
        var (engine, _, adb, _) = Start((inputs, _) => In("com.example.clock", inputs > 0 ? Node("Lap", 0, 200, 1080, 300)
            : Node("", 0, 0, 1080, 1900, "android.widget.ScrollView", "alarms", "scrollable='true' drawing-order='1'", inside: Node("", 0, 700, 1080, 1900, "android.widget.GridView", "rows", ""))
                + $"<node class='android.widget.FrameLayout' package='com.example.clock' bounds='[0,1700][1080,1900]' enabled='true' drawing-order='2'>{Node("Timer", 600, 1700, 800, 1800)}</node>"));
        var report = Act(engine, """[{"do": "tap", "target": "Timer"}]""");
        Assert.True(adb.Sent.Count() == 1, report);
    }

    // Judged on what it touches: a button that sends, under the empty part of a sheet's container.
    [Fact]
    public void APointUnderASheetsContainerIsJudgedOnTheButtonThere()
    {
        var send = $"<node class='android.widget.FrameLayout' package='com.example.maps' bounds='[0,0][1080,1900]' enabled='true' drawing-order='1'>{Node("Send", 30, 20, 1000, 150)}</node>";
        var over = $"<node class='android.widget.ScrollView' package='com.example.maps' bounds='[0,0][1080,1900]' enabled='true' scrollable='true' drawing-order='2'>{Node("Nearby", 0, 1600, 1080, 1800)}</node>";
        var (engine, _, adb, _) = Start((_, _) => In("com.example.maps", send + over));
        engine.Execute("look", new System.Text.Json.Nodes.JsonObject { ["show"] = "both" });
        Assert.Contains(Asked, Act(engine, """[{"do": "tap", "target": "300,90"}]"""));
        Assert.Empty(adb.Sent);
    }

    // Fold, 2026-12-31: a message of several lines typed in Google Messages asked for an agreement, though a line break is
    // pasted there, never pressed as Enter. Pasted in a terminal, it runs the line.
    [Theory]
    [InlineData("com.google.android.apps.messaging", Edit, false, false)]
    [InlineData("com.whatsapp", Edit, false, false)]
    [InlineData("com.samsung.android.app.notes", Edit, false, false)]
    [InlineData("com.termux", Edit, false, true)]
    [InlineData("com.server.auditor.ssh.client", Edit, false, true)]
    [InlineData("com.microsoft.rdc.androidx", Edit, false, true)]
    [InlineData("com.android.chrome", Edit, false, true)]
    [InlineData("com.example.chat", Edit, true, true)]
    [InlineData("com.example.chat", "android.view.View", false, true)]
    public void ALineBreakAsksOnlyWhereItCouldRunOrSend(string package, string kind, bool page, bool asked)
    {
        ScriptedPhone? phone = null;
        (var engine, phone, _, _) = Start((_, _) =>
        {
            var field = Node(phone?.Typed ?? "", 0, 1700, 900, 1800, kind, "entry", "clickable='true' focused='true' editable='true'");
            return In(package, page ? $"<node class='android.webkit.WebView' package='{package}' bounds='[0,0][1080,1900]' enabled='true'>{field}</node>" : field);
        });
        var report = Act(engine, """[{"do": "type", "target": "id:entry", "text": "first\nsecond"}]""");
        Assert.Equal(asked, report.Contains(Asked, StringComparison.Ordinal));
        Assert.Equal(asked ? "" : "first\nsecond", phone.Typed);
    }

    // The menu of a file in a chat app.
    [Theory]
    [InlineData("channel_files.search_bar.search.input", "Search", false)]
    [InlineData("group_media_search", "", false)]
    [InlineData("channel_files.search_bar.search.input", "Search people", true)]
    [InlineData("channel_search", "", true)]
    [InlineData("search_bar_recipients", "Search", true)]
    [InlineData("channel_files_forward_search", "Search", true)]
    [InlineData("channel_files.comment", "Write a message", true)]
    public void AFieldThatSearchesFilesIsNotOneThatSearchesRecipients(string id, string hint, bool asked)
    {
        var (engine, _, adb, _) = Start((_, _) => In("com.mattermost.rnbeta", Node(hint, 0, 300, 1080, 400, Edit, id, "clickable='true' showing-hint='true'"), Node("", 900, 700, 1000, 800, "android.view.ViewGroup", desc: "\uE5D4")));
        Look(engine);
        Assert.Equal(asked, Act(engine, """[{"do": "tap", "target": "[2]"}]""").Contains(Asked, StringComparison.Ordinal));
        Assert.Equal(asked ? 0 : 1, adb.Sent.Count());
    }

    // The "To" field of a mail: no id, wider as it fills.
    [Fact]
    public void AFieldWithoutAnIdThatWidensIsReadBackAndTheBatchGoesOn()
    {
        ScriptedPhone? phone = null;
        (var engine, phone, _, _) = Start((_, _) => Screen(Node(phone?.Typed ?? "", 100, 400, phone?.Typed.Length > 0 ? 700 : 300, 500, Edit, extra: "clickable='true' focused='true'"), Node("Next", 0, 900, 1080, 1000)));
        var report = Act(engine, """[{"do": "type", "text": "legal@example.com"}, {"do": "wait", "text": "Next"}]""");
        Assert.Contains("✓ type", report);
        Assert.Contains("✓ wait", report);
    }

    [Theory]
    [InlineData(100, 520, "focused='true'")]  // another place
    [InlineData(100, 400, "")]                // the focus went elsewhere
    public void AFieldElsewhereOrWithoutTheFocusIsNotTheOneTypedIn(int left, int top, string extra)
    {
        ScriptedPhone? phone = null;
        (var engine, phone, _, _) = Start((_, _) => phone?.Typed.Length > 0 ? Screen(Node(phone.Typed, left, top, 700, top + 100, Edit, extra: "clickable='true' " + extra))
            : Screen(Node("", 100, 400, 300, 500, Edit, extra: "clickable='true' focused='true'")));
        Assert.Contains("~ type", Act(engine, """[{"do": "type", "text": "hello"}]"""));
    }

    // The options of a poll: the same id for each, one of them cleared then typed in.
    private static NativeScreen Poll(string option, string other = "China") => Screen(Node(other, 0, 400, 1080, 500, Edit, "edit"), Node(option, 0, 600, 1080, 700, Edit, "edit", "clickable='true' focused='true'"));
    [Theory]
    [InlineData("[2]")]
    [InlineData("")]
    public void AFieldKeepsItsNumberAfterThisBatchClearedIt(string cleared)
    {
        ScriptedPhone? phone = null;
        (var engine, phone, _, _) = Start((inputs, _) => Poll(phone?.Typed.Length > 0 ? phone.Typed : inputs == 0 ? "Brazil" : ""));
        Look(engine);
        var report = Act(engine, $$"""[{"do": "clear"{{(cleared.Length > 0 ? $", \"target\": \"{cleared}\"" : "")}}}, {"do": "type", "target": "[2]", "text": "Canada"}]""");
        Assert.Contains("✓ clear", report);
        Assert.Contains("✓ type", report);
        Assert.Equal("Canada", phone.Typed);
    }

    [Fact]
    public void AFieldThatAnotherHandChangedLosesItsNumber()
    {
        // The app fills the field again once the clear has been read back; and a field the batch did not touch.
        ScriptedPhone? phone = null;
        (var engine, phone, _, _) = Start((inputs, ms) => Poll(inputs == 0 ? "Brazil" : ms < 900 ? "" : "Filled by the app"));
        Look(engine);
        Assert.Contains("Target changed since look", Act(engine, """[{"do": "clear", "target": "[2]"}, {"do": "wait", "text": "Filled by the app"}, {"do": "type", "target": "[2]", "text": "Canada"}]"""));
        Assert.Equal("", phone.Typed);
        (engine, phone, _, _) = Start((inputs, _) => inputs == 0 ? Poll("Brazil") : Poll("", "Peru"));
        Look(engine);
        Assert.Contains("Target changed since look", Act(engine, """[{"do": "clear", "target": "[2]"}, {"do": "type", "target": "[1]", "text": "Canada"}]""", "none"));
        // The next call has its own look.
        Assert.Contains("Target changed since look", Act(engine, """[{"do": "type", "target": "[2]", "text": "Canada"}]"""));
    }

    [Fact]
    public void AnEmptyFieldAtTheSamePlaceAfterAnotherStepIsNotTheOneCleared()
    {
        // Another chat has the same field, empty too; the steps in between: a tap, a wait.
        static NativeScreen Chat(string who, string text) => Screen(Node(who, 0, 100, 500, 200, Label, extra: ""), Node(who == "Alice" ? "Bob" : "Alice", 500, 100, 1080, 200), Node(text, 0, 1700, 900, 1800, Edit, "entry", "clickable='true' focused='true'"));
        var (engine, phone, adb, _) = Start((inputs, _) => Chat("Alice", inputs == 0 ? "draft" : ""));
        Look(engine);
        Assert.Contains("✓ clear", Act(engine, """[{"do": "clear", "target": "[3]"}]""", "none"));
        var cleared = adb.Sent.Count();
        foreach (var between in new[] { """{"do": "tap", "target": "Bob"}""", """{"do": "tap", "target": "Bob"}, {"do": "wait", "text": "Bob"}""" })
        {
            (engine, phone, _, _) = Start((inputs, _) => Chat(inputs > cleared ? "Bob" : "Alice", inputs == 0 ? "draft" : ""));
            Look(engine);
            var report = Act(engine, $$"""[{"do": "clear", "target": "[3]"}, {{between}}, {"do": "type", "target": "[3]", "text": "for Alice"}]""");
            Assert.Contains("✓ tap", report);
            Assert.Contains("✗ type: Target changed since look", report);
            Assert.Equal("", phone.Typed);
        }
        // A list that shifted: a new empty row took the place of the one cleared.
        static string Row(string text, int top, bool focused) => Node(text, 0, top, 1080, top + 100, Edit, "edit", $"clickable='true' focused='{(focused ? "true" : "false")}'");
        var add = Node("Add option", 0, 200, 1080, 300);
        (engine, phone, _, _) = Start((inputs, _) => inputs == 0 ? Screen(add, Row("Brazil", 400, true), Row("China", 600, false))
            : inputs <= cleared ? Screen(add, Row("", 400, true), Row("China", 600, false)) : Screen(add, Row("", 400, true), Row("", 600, false), Row("China", 800, false)));
        Look(engine);
        Assert.Contains("✗ type: Target changed since look", Act(engine, """[{"do": "clear", "target": "[2]"}, {"do": "tap", "target": "Add option"}, {"do": "type", "target": "[2]", "text": "Canada"}]"""));
        Assert.Equal("", phone.Typed);
    }

    // A contract open in a reader: the page that has the focus speaks of paying.
    private static NativeScreen Contract => Screen(Node("", 0, 200, 1080, 1900, Web, extra: "focused='true' scrollable='true'", inside: Node("Pay now", 0, 300, 400, 340, Label, extra: "")), Node("Back", 0, 0, 100, 100, id: "send_back"));
    [Theory]
    [InlineData("back", "input keyevent 4")]
    [InlineData("home", "input keyevent 3")]
    [InlineData("recent", "input keyevent 187")]
    public void ThePhonesOwnKeysAreNeverJudgedOnWhatHasTheFocus(string key, string sent)
    {
        var (engine, _, adb, _) = Start((_, _) => Contract);
        Assert.DoesNotContain("agreement", Act(engine, $$"""[{"do": "key", "keys": "{{key}}"}]"""));
        Assert.Equal([sent], adb.Sent);
        // A focused send button is not pressed by them either.
        (engine, _, adb, _) = Start((_, _) => Screen(Node("Send", 0, 300, 400, 400, id: "send_button", extra: "clickable='true' focused='true'")));
        Act(engine, $$"""[{"do": "key", "keys": "{{key}}"}]""");
        Assert.Equal([sent], adb.Sent);
    }

    [Theory]
    [InlineData("""{"do": "key", "keys": "alt+back"}""")]
    [InlineData("""{"do": "key", "keys": "enter"}""")]
    [InlineData("""{"do": "key", "keys": "tab"}""")]
    [InlineData("""{"do": "tap", "target": "Back"}""")]
    public void OnlyTheKeyItselfIsFree(string step)
    {
        // The button says "Back" and its id says it sends.
        var (engine, _, adb, _) = Start((_, _) => Contract);
        Assert.Contains(Asked, Act(engine, $"[{step}]"));
        Assert.Empty(adb.Sent);
    }

    private static string InWeb(params string[] nodes) => Node("shop", 0, 0, 1080, 1800, Web, extra: "scrollable='true'", inside: Node("", 0, 0, 1080, 1800, Block, inside: string.Concat(nodes)));
    // A checkout written last in the web page of an app holds more names than the page it covers: nothing in the tree tells it
    // from a page behind a popup.
    [Theory]
    [InlineData("Continue")]
    [InlineData("500,950")]
    public void ALayerThatTakesTheTapIsNeverTakenForThePageBehind(string target)
    {
        var words = string.Concat(new[] { "Order", "Total 20 €", "Tap anywhere to pay", "Card" }.Select((s, i) => Node(s, 20, 100 + i * 80, 600, 160 + i * 80, Label, extra: "")));
        var (engine, _, adb, _) = Start((_, _) => Screen(InWeb(Node("", 0, 0, 1080, 1800, Block, inside: Node("Continue", 300, 900, 700, 1000)), Node("", 0, 0, 1080, 1800, Block, inside: words))));
        Look(engine);
        Assert.Contains(target == "Continue" ? "covered by another element" : Asked, Act(engine, $$"""[{"do": "tap", "target": "{{target}}"}]"""));
        Assert.Empty(adb.Sent);
    }

    [Fact]
    public void ARowWithoutANameIsShownByItsWords()
    {
        const string Messages = "com.google.android.apps.messaging";
        var (engine, _, adb, _) = Start((_, _) => In(Messages, Node("13800138888", 100, 300, 900, 400, "android.widget.MultiAutoCompleteTextView", Messages + ":id/recipient_text_view", "clickable='true' focused='true'"),
            Node("", 0, 500, 1080, 640, "android.view.ViewGroup", inside: Node("Send to (380) 013-8888", 200, 510, 900, 560, Label, Messages + ":id/contact_name", "") + Node("Custom", 700, 570, 900, 620, Label, extra: ""))));
        Look(engine);
        var report = Act(engine, """[{"do": "tap", "target": "[2]"}]""");
        // Nothing on the screen proves that the row sends nothing: it still asks.
        Assert.Contains(Asked + ": tap on ViewGroup \"Send to (380) 013-8888\", \"Custom\" in " + Messages, report);
        Assert.Empty(adb.Sent);
        // A code in the row stays hidden in the summary.
        (engine, _, _, _) = Start((_, _) => Screen(Node("", 0, 500, 1080, 640, "android.view.ViewGroup", inside: Node("Send code 482913", 200, 510, 900, 560, Label, extra: ""))));
        Look(engine);
        report = Act(engine, """[{"do": "tap", "target": "[1]"}]""");
        Assert.Contains(Asked, report);
        Assert.DoesNotContain("482913", report);
    }

    private const string ChromeApp = "com.android.chrome";
    private static NativeScreen Browsing(string typed, string id = ChromeApp + ":id/url_bar", string bar = "focused='true'", string page = "", string package = ChromeApp) =>
        In(package, Node(typed, 200, 40, 900, 140, Edit, id, "clickable='true' " + bar), Node("", 0, 200, 1080, 1900, Web, extra: "", inside: Node("Hello", 0, 300, 400, 340, Label, extra: "") + page));
    [Theory]
    [InlineData("github.com/google-research/android_world")]
    [InlineData("https://example.com/pay?send=1")]
    [InlineData("weather in Lyon")]
    [InlineData("localhost:8080/test")]
    [InlineData("http://localhost:8080/test")]
    [InlineData("http://192.168.1.20/setup")]
    [InlineData("https://example.com/search?q=a b")]
    [InlineData("https://example.com/search?q=100%25 paypal.com")]
    [InlineData("https://münchen.example/")]
    [InlineData("50% off shoes / boots")]
    [InlineData("notlydia.me/alice")]
    [InlineData("what is lydia")]
    [InlineData(".net core")]
    [InlineData("example.com/a/b.html?u=https://x.org//y")]
    public void EnterInTheAddressBarOpensThePageFreely(string typed)
    {
        var (engine, _, adb, _) = Start((_, _) => Browsing(typed));
        Assert.DoesNotContain("agreement", Act(engine, """[{"do": "key", "keys": "enter"}]"""));
        Assert.Equal(["input keyevent 66"], adb.Sent);
    }

    [Fact]
    public void EnterAsksEverywhereElse()
    {
        void Asks(NativeScreen screen, string keys = "enter", NativeScreen? before = null)
        {
            var shown = before;
            var (engine, _, adb, _) = Start((_, _) => shown ?? screen);
            Look(engine);
            shown = null;
            var report = Act(engine, $$"""[{"do": "key", "keys": "{{keys}}", "confirm": true}]""");
            Assert.True(report.Contains(Asked, StringComparison.Ordinal) || report.Contains("are always refused", StringComparison.Ordinal), screen.Xml + "\n" + report);
            Assert.Empty(adb.Sent);
        }
        // What an address bar may run, open in another app, or hand to an assistant; a protected site; nothing.
        foreach (var typed in new[] { "javascript:document.forms[0].submit()", "\u200Bjavascript:x", "javascript :x", "tel:0612345678", "sms:0612345678", "intent://pay", "mailto:a@b.fr", "@gemini write to Alice", ".paypal.com", "..lydia.me", ".lydia.me/alice/50", "/sdcard/x.html", "//paypal.com/send", "www.amazon.fr/x/../gp/buy/spc", "www.amazon.fr/x/%2e%2e/gp/buy/spc", "www.amazon.fr//gp/buy", "mabanque.bnpparibas", "https://www.paypal.com/send", "",
            // The same site as a browser repairs it, and a web address whose site cannot be read.
            "https://www.paypal.com/send?note=a b", "www.paypal.com/send money", "https://www.paypal.com /x", "paypal.com\\send money", "https:\\\\paypal.com", "paypal\u3002com", "paypal\uFF0Ecom", "ｐａｙｐａｌ.com", "pay\uFE0Fpal.com",
            "https://paypal%2Ecom/send", "paypal%2ecom", "https://paypal%E3%80%82com", "https://a b@paypal.com/x", "a@paypal.com:443/x y", "http;//paypal.com/x", "https : //paypal.com", "https://https://paypal.com", "https://www.amazon.fr/gp/%62uy/spc a",
            "https://", "https://exa mple.com", "https://3627734734/", "https://[::1]/", "https://example%2Fcom/", "https://ex%zzample.com" })
            Asks(Browsing(typed));
        // Every link that asks for a payment, as open_url does, with or without a scheme, on a subdomain, and as a browser repairs it.
        Assert.Contains("lydia.me", AndroidPolicy.PaymentHosts.Keys);
        foreach (var (host, paths) in AndroidPolicy.PaymentHosts)
            foreach (var path in paths.Length == 0 ? ["", "/alice/50"] : paths)
                foreach (var typed in new[] { "https://" + host + path, host + path, "http://www." + host + path + "?note=a b", host.ToUpperInvariant() + ":443" + path, host.Replace('.', '\u3002') + path })
                    Asks(Browsing(typed));
        // Firefox edits its address in a field of its own, whose id is not known as an address bar.
        foreach (var id in new[] { "ADDRESSBAR_SEARCH_BOX", "org.mozilla.firefox:id/mozac_browser_toolbar_edit_url_view" })
            Asks(Browsing("example.com", id: id, package: "org.mozilla.firefox"));
        // From a protected site, even while its address is being replaced.
        Asks(Browsing("example.com"), before: Browsing("mabanque.bnpparibas", bar: ""));
        // A field of the page, whatever id it gives itself, and one that claims the focus too.
        var field = Node("hello", 0, 500, 1080, 600, Edit, ChromeApp + ":id/url_bar", "clickable='true' focused='true'");
        Asks(Browsing("example.com", bar: "", page: field));
        Asks(Browsing("example.com", page: field));
        // Another field of the browser, another app, another key.
        Asks(Browsing("example.com", id: ChromeApp + ":id/find_query"));
        Asks(Browsing("example.com", package: App));
        Asks(Browsing("example.com"), "keycode_numpad_enter");
        Asks(Browsing("example.com"), "ctrl+enter");
        Asks(Browsing("example.com"), "space");
    }

    [Theory]
    [InlineData("all-selected='true'", "✓")]
    [InlineData("", "~")]
    public void SelectAllIsReadBackFromTheSelection(string selection, string outcome)
    {
        var (engine, _, _, _) = Start((inputs, _) => Screen(Node("bid.txt", 0, 200, 1080, 300, Edit, "name", "clickable='true' focused='true' " + (inputs > 0 ? selection : "")), Node("Next", 0, 900, 1080, 1000)));
        var report = Act(engine, """[{"do": "key", "keys": "ctrl+a"}, {"do": "wait", "text": "Next"}]""");
        Assert.Contains(outcome + " key", report);
        Assert.Equal(outcome == "✓", report.Contains("✓ wait", StringComparison.Ordinal));
        // Something else on the screen is no selection: the text typed next would be added, not replace it. An empty field has none to make.
        (engine, _, _, _) = Start((inputs, _) => Screen(Node("bid.txt", 0, 200, 1080, 300, Edit, "name", "clickable='true' focused='true' " + (inputs > 0 ? selection : "")), Node("Next", 0, 900, 1080, 1000), inputs > 0 ? Node("Suggestion", 0, 400, 1080, 500) : ""));
        Assert.Contains(outcome + " key", Act(engine, """[{"do": "key", "keys": "ctrl+a"}]"""));
        (engine, _, _, _) = Start((_, _) => Screen(Node("", 0, 200, 1080, 300, Edit, "name", "clickable='true' focused='true' ")));
        Assert.Contains("✓ key", Act(engine, """[{"do": "key", "keys": "ctrl+a"}]"""));
        // A selection says nothing of another key.
        (engine, _, _, _) = Start((_, _) => Screen(Node("bid.txt", 0, 200, 1080, 300, Edit, "name", "clickable='true' focused='true' all-selected='true'")));
        Assert.Contains("~ key", Act(engine, """[{"do": "key", "keys": "left"}]"""));
    }

    private static string Texts(params string[] texts) => string.Join('\n', ScreenParser.ParseXml(Screen(texts.Select((t, i) => Node(t, 0, 100 + i * 60, 1080, 150 + i * 60, Label, extra: "")).ToArray()).Xml).Select(e => e.Text));
    [Theory]
    [InlineData("01_archive_20250821.zip")]
    [InlineData("28_report_Q4_2025.zip")]
    [InlineData("bid_catering_menu_2024.doc")]
    [InlineData("Invoice 2025.pdf")]
    [InlineData("Invoice 2025 (1).pdf")]
    [InlineData("IMG-20250905-lake.jpg")]
    public void TheDateInAFileNameIsReadable(string name)
    {
        Assert.Contains(name, Texts("11_source_code_backup.zip", name));
        Assert.Contains(name, Texts("Your verification code is 482913", name));
        Assert.Contains("11_source_code_backup_20250821.zip", Texts("11_source_code_backup_20250821.zip"));
    }

    [Fact]
    public void SourceCodeUnmasksNoRealCode()
    {
        Assert.Contains("Built on 20250821 in 2025", Texts("Source code (zip)", "Built on 20250821 in 2025"));
        Assert.Contains("Publié le 20250821, depuis 2024", Texts("Code source", "Publié le 20250821, depuis 2024"));
        Assert.Contains("In 2025, a new version", Texts("Source code", "In 2025, a new version"));
        // Beside "source code", with or without a word that names the real one.
        foreach (var (code, text) in new[] { ("482913", "Your verification code is 482913"), ("482913", "482913"), ("482 913", "Use 482 913 to finish"), ("2026", "Use 2026 to finish"), ("2026", "Enter 2026 on github.com"), ("2026", "2026 is your G number"), ("2026", "Your source code: 2026"), ("2026", "source code: 2026"), ("2026", "Le code source est 2026"), ("20250821", "Saisissez 20250821 pour finir"), ("A7K9P2", "Use A7K9P2 to finish"), ("4829", "Number 4829"), ("2025", "2025"), ("20250821", "20250821"),
            ("20259999", "Number 20259999"), ("482913", "source code: 482913"), ("2026", "Your PIN is 2026"), ("2026", "code_2026.zip"), ("482913", "backup_482913.zip"), ("20251399", "backup_20251399.zip"), ("143022", "IMG_20250905_143022.jpg"),
            // No word says that it is a date, or the words give it to be used all the same.
            ("2026", "Do not share 2026 with anyone"), ("2026", "Ne partagez pas 2026"), ("2026", "GitHub: 2026"), ("2026", "GitHub - 2026"), ("2026", "2026 (GitHub)"), ("2026", "Tap on 2026"), ("2026", "Type in 2026"), ("2026", "In 2026 is your number"), ("2026", "Key in 2026"), ("2026", "Dial in 2026"), ("2026", "Send in 2026"), ("2026", "Write in 2026"), ("2026", "Log in 2026"), ("2026", "Plug-in 2026"),
            ("2026", "Login 2026 www.example.html"), ("2026", "GitHub 2026 www.example.html"), ("2026", "GitHub 2026 example.html"), ("2026", "login_2026.html") })
            Assert.DoesNotContain(code, Texts("Source code", text));
        // The words of two elements side by side are not "source code".
        Assert.DoesNotContain("2026", Texts("Open source", "Code", "Number 2026"));
        Assert.DoesNotContain("2026", string.Join('\n', ScreenParser.ParseXml(Screen(Node("Open source", 0, 100, 1080, 150, Label, extra: "", desc: "Code"), Node("Number 2026", 0, 200, 1080, 250, Label, extra: "")).Xml).Select(e => e.Text)));
        // A screen that asks for a code, and what stands over the app.
        Assert.DoesNotContain("2026", string.Join('\n', ScreenParser.ParseXml(Screen(Node("Source code", 0, 100, 1080, 150, Label, extra: ""), Node("Number 2026", 0, 200, 1080, 250, Label, extra: ""), Node("", 0, 300, 1080, 400, Edit)).Xml).Select(e => e.Text)));
        Assert.DoesNotContain("2026", string.Join('\n', ScreenParser.ParseXml(Screen(Node("Source code", 0, 100, 1080, 150, Label, extra: "")).Xml, Screen(Node("Number 2026", 0, 200, 1080, 250, Label, extra: "")).Xml).Select(e => e.Text)));
    }
}
