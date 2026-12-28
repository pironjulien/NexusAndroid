using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NexusAndroid.Tests.Engine;

namespace NexusAndroid.Tests.Gestures;

/// <summary>Pages that Android's tree leaves empty (Chrome 158 and later): read through the browser, laid over the page's
/// surface, judged like any other control; else read on the image.</summary>
public sealed class WebSurfaceTests
{
    private const string Chrome = "com.android.chrome";

    private static string Browser(string address, string surface = "[0,110][1080,1836]", string over = "") =>
        $"<hierarchy><node class='android.widget.FrameLayout' package='{Chrome}' bounds='[0,0][1080,1920]' enabled='true'>"
        + $"<node class='android.widget.FrameLayout' package='{Chrome}' content-desc='Vue Web' bounds='{surface}' enabled='true' focused='true' drawing-order='1'/>"
        + $"<node class='android.widget.FrameLayout' package='{Chrome}' resource-id='{Chrome}:id/toolbar' bounds='[0,110][1080,270]' enabled='true' drawing-order='2'><node class='android.widget.EditText' package='{Chrome}' resource-id='{Chrome}:id/url_bar' text='{address}' bounds='[200,110][900,270]' enabled='true' clickable='true'/></node>{over}</node></hierarchy>";
    private const string Typing = "\n  InsetsSource id=3 type=ime frame=[0,952][1080,1920] visible=true flags=";
    private static NativeScreen Shown(string xml, string state = "", byte[]? image = null) => new($"mCurrentFocus=Window{{fixture u0 {Chrome}/.Main}}\nmWakefulness=Awake\nisKeyguardShowing=false{state}", xml, 1080, 1920, image);

    // 1566 px of page (from 270 to 1836) at 3 px per CSS pixel.
    private static WebView Page(params WebNode[] nodes) => new("https://shop.example/", 3, 0, 0, 360, 522, [.. nodes]);
    private static WebNode Button(string text, double y, string id = "", int parent = -1, string flags = "c", string kind = "Button") => new(parent, kind, text, "", id, 10, y, 200, 40, flags);

    private sealed class Phone(Func<int, NativeScreen> show) : IAndroidQuery
    {
        public int Inputs, Images;
        /// <summary>The page moves: no image of it can be taken.</summary>
        public Func<bool> Moving = () => false;
        public NativeScreen Screen(bool image)
        {
            Images += image ? 1 : 0;
            if (image && Moving())
                throw new ScreenMovingException();
            var screen = show(Inputs);
            // Each capture is an image of its own, as on a phone.
            return screen with { Image = image && screen.Image is { } picture ? [.. picture] : null };
        }
        public List<Dictionary<string, string>> Query(string uri, string projection = "", string where = "", string sort = "") => [];
    }
    private sealed class Adb(Phone phone) : AdbClient("fixture-adb.exe", ConnectionFixtureState.New())
    {
        public readonly List<string> Sent = [];
        public override List<DeviceInfo> GetDevices() => [new("fixture-device", "device", "Fixture Phone", true)];
        public override bool EnsureDevice() => PickDevice()?.State == "device";
        public override DeviceInfo? PickDevice()
        {
            SelectedSerial = "fixture-device";
            return GetDevices()[0];
        }
        public override string Shell(string command, int timeoutMs = 15000)
        {
            var plain = command.Replace("'", "", StringComparison.Ordinal);
            if (plain.StartsWith("input ", StringComparison.Ordinal))
            {
                Sent.Add(plain);
                phone.Inputs++;
            }
            if (plain.StartsWith("cmd package ", StringComparison.Ordinal) && !plain.EndsWith("category.HOME", StringComparison.Ordinal))
                return Chrome + "/.Main\n";
            if (plain.StartsWith("am start", StringComparison.Ordinal))
                phone.Inputs++;
            return plain.StartsWith("pm list packages", StringComparison.Ordinal) ? "package:" + Chrome + "\n" : "";
        }
        public override (string Stdout, string Stderr) RunAdb(string arguments, int timeoutMs = 15000) => ("", "");
    }
    private static (NativeEngine Engine, Phone Phone, Adb Adb) Start(Func<int, NativeScreen> show, Func<int, WebView?> page)
    {
        var phone = new Phone(show);
        var adb = new Adb(phone);
        var engine = new NativeEngine(adb, phone, Path.Join(TestPaths.Root, "web-surface-" + Guid.NewGuid().ToString("N")), () => new ConfiguredControl(new ConfiguredPhone(new JsonObject())));
        engine.PageReader = (_, _) => page(phone.Inputs);
        return (engine, phone, adb);
    }
    private static string Text(JsonObject result) => string.Join("\n", result["content"]!.AsArray().Select(b => b!["text"]?.ToString() ?? ""));
    private static string Act(NativeEngine engine, string steps) => Text(engine.Execute("act", new JsonObject { ["steps"] = JsonNode.Parse(steps) }));
    private static string Look(NativeEngine engine) => Text(engine.Execute("look", new JsonObject()));

    [Fact]
    public void ThePagesControlsAreListedWhereTheyAreAndPressedByName()
    {
        var (engine, _, adb) = Start(_ => Shown(Browser("shop.example")), inputs => Page(new(-1, "TextView", "Basket", "", "", 10, 10, 200, 30, ""), Button(inputs == 0 ? "Add" : "Added", 100, "add"), Button("", 200, "cgv", flags: "ckx", kind: "CheckBox")));
        var list = Look(engine);
        Assert.Contains("TextView \"Basket\"", list);
        Assert.Contains("Button \"Add\" [click] @330,630 #add", list);
        Assert.Contains("[click,on]", list);
        Assert.Contains("✓ tap", Act(engine, """[{"do": "tap", "target": "Add"}]"""));
        Assert.Equal(["input tap 330 630"], adb.Sent);
    }

    [Theory]
    [InlineData("""{"do": "tap", "target": "Payer 20 €"}""")]
    [InlineData("""{"do": "tap", "target": "330,630"}""")]
    [InlineData("""{"do": "tap", "target": "Total"}""")]
    public void APayButtonOfAPageNeedsTheAccordHoweverItIsAimedAt(string step)
    {
        var (engine, _, adb) = Start(_ => Shown(Browser("shop.example")), _ => Page(new WebNode(-1, "Button", "", "", "card", 10, 90, 300, 90, "c"), Button("Payer 20 €", 100, parent: 0, flags: "", kind: "TextView"), Button("Total", 150, parent: 0, flags: "", kind: "TextView")));
        Look(engine);
        Assert.Contains("accord=", Act(engine, "[" + step + "]"));
        Assert.Empty(adb.Sent);
    }

    [Fact]
    public void AFrameOfAnotherSiteIsPressedOnlyOnTheUsersOrder()
    {
        var (engine, _, adb) = Start(_ => Shown(Browser("shop.example")), inputs => Page(new WebNode(-1, "frame", "", "frame of another site", "", 10, 100, 300, 200, ""), Button("n" + inputs, 400)));
        Look(engine);
        Assert.Contains("Frame of another site", Act(engine, """[{"do": "tap", "target": "480,870"}]"""));
        Assert.Empty(adb.Sent);
        Act(engine, """[{"do": "tap", "target": "480,870", "confirm": true}]""");
        Assert.Single(adb.Sent);
    }

    [Theory]
    // Toolbar shown; scrolled away (the page is as tall as its surface); keyboard open, 60 CSS px given to its suggestions.
    [InlineData("[0,110][1080,1836]", 522, "", 270)]
    [InlineData("[0,110][1080,1836]", 575.3, "", 110)]
    [InlineData("[0,110][1080,952]", 167, Typing, 270)]
    [InlineData("[0,110][1080,1836]", 400, "", null)]  // does not add up: nothing is laid, so nothing is pressed beside
    public void ThePageStartsWhereTheBrowserDrawsIt(string surface, double height, string state, int? start)
    {
        var tree = System.Xml.Linq.XDocument.Parse(Browser("shop.example", surface)).Root!;
        var screen = Shown(tree.ToString(), state);
        var page = Assert.Single(NativeEngine.EmptyPages(tree, 1080, 1920));
        var laid = NativeEngine.Graft(page, new("https://shop.example/", 3, 0, 40, 360, height, [new(-1, "Button", "Go", "", "", 0, 50, 100, 20, "c")]), screen, Chrome);
        Assert.Equal(start is not null, laid is not null);
        if (start is { } top)
            Assert.Equal(top + 30, ScreenParser.ParseBounds(page.Descendants("node").Last().Attribute("bounds")!.Value).Top, 2.0);
    }

    [Fact]
    public void ABanksPageIsNeverReadThroughTheBrowser()
    {
        var asked = 0;
        var (engine, phone, _) = Start(_ => Shown(Browser("labanquepostale.fr")), _ => { asked++; return Page(Button("Virement", 100)); });
        Assert.DoesNotContain("Virement", Look(engine));
        Assert.Equal(0, asked);
        Assert.True(phone.Images > 0, "its words are read on the image instead");
        // The bar may say nothing while the page is a bank's: its own address decides too.
        var (hidden, _, _) = Start(_ => Shown(Browser("")), _ => Page(Button("Virement", 100)) with { Url = "https://www.labanquepostale.fr/" });
        Assert.DoesNotContain("Virement", Look(hidden));
    }

    [Fact]
    public void WordsReadOnTheImageNameAButtonWiderThanThem()
    {
        var picture = ImageChain.EncodePng(PixelBuffer.CreateSyntheticScreen(1080, 1920));
        var (engine, _, adb) = Start(_ => Shown(Browser("shop.example"), image: picture), _ => null);
        engine.OcrReader = _ => [new("shop.example", 300, 150, 700, 230), new("Payer 20 €", 400, 1000, 640, 1050), new("Suite", 400, 1400, 640, 1450)];
        var list = Look(engine);
        Assert.Contains("OCR \"Payer 20 €\"", list);
        Assert.DoesNotContain("OCR \"shop.example\"", list);  // the toolbar is the tree's
        engine.Execute("look", new JsonObject { ["show"] = "both" });
        var asked = Act(engine, $$"""[{"do": "tap", "target": "330,1040"}]""");
        Assert.Contains("Outward or irreversible action on a drawn surface", asked);
        Assert.Empty(adb.Sent);
        Act(engine, """[{"do": "tap", "target": "Suite"}]""");
        Assert.Single(adb.Sent);
    }

    /// <summary>A page that only its image shows (DevTools does not answer).</summary>
    private static (NativeEngine Engine, Phone Phone, Adb Adb) StartDrawn(Func<string> words, string over = "")
    {
        var picture = ImageChain.EncodePng(PixelBuffer.CreateSyntheticScreen(1080, 1920));
        var started = Start(_ => Shown(Browser("shop.example", over: over), image: picture), _ => null);
        started.Engine.OcrReader = _ => [new(words(), 400, 1000, 640, 1050)];
        return started;
    }

    [Theory]
    [InlineData("")]
    [InlineData(", \"confirm\": true")]
    public void APayButtonReadOnTheImageIsNotPressedOnceThePageMoves(string confirm)
    {
        var (engine, phone, adb) = StartDrawn(() => "Payer 20 €");
        engine.Execute("look", new JsonObject { ["show"] = "both" });
        phone.Moving = () => true;
        Assert.Contains("✗ tap", Act(engine, $$"""[{"do": "tap", "target": "550,1025"{{confirm}}}]"""));
        Assert.Empty(adb.Sent);
    }

    [Theory]
    [InlineData("""{"do": "tap", "target": "550,1025"}""")]
    [InlineData("""{"do": "long_press", "target": "550,1025"}""")]
    [InlineData("""{"do": "double_tap", "target": "550,1025"}""")]
    [InlineData("""{"do": "tap", "target": "desc:Vue Web"}""")]
    [InlineData("""{"do": "swipe", "target": "200,1025", "to": "900,1025"}""")]
    [InlineData("""{"do": "drag", "target": "300,180", "to": "900,1025"}""")]
    public void APageWhoseImageWasNeverTakenIsPressedOnlyOnTheUsersOrder(string step)
    {
        // An unnamed layer of the app lies over the page: the page under it is still unread.
        var (engine, phone, adb) = StartDrawn(() => "Payer 20 €", step.Contains("Vue Web", StringComparison.Ordinal) ? "" : $"<node class='android.view.View' package='{Chrome}' bounds='[0,110][1080,1836]' enabled='true' drawing-order='3'/>");
        phone.Moving = () => true;
        Look(engine);
        Assert.Contains("could not be read on its image", Act(engine, "[" + step + "]"));
        Assert.Empty(adb.Sent);
        Act(engine, "[" + step.Replace("}", ", \"confirm\": true}", StringComparison.Ordinal) + "]");
        Assert.NotEmpty(adb.Sent);
    }

    [Theory]
    [InlineData("""{"do": "tap", "target": "300,180"}""")]  // the browser's own bar
    [InlineData("""{"do": "tap", "target": "id:url_bar"}""")]
    [InlineData("""{"do": "scroll", "direction": "down"}""")]
    [InlineData("""{"do": "key", "keys": "back"}""")]
    public void AroundAnUnreadPageEverythingStaysFree(string step)
    {
        var (engine, phone, _) = StartDrawn(() => "Payer 20 €");
        phone.Moving = () => true;
        Look(engine);
        Assert.DoesNotContain("✗", Act(engine, "[" + step + "]"));
    }

    [Fact]
    public void TheSecondTapIsNotSentOnAPageNoLongerRead()
    {
        var (engine, phone, adb) = StartDrawn(() => "Suite");
        phone.Moving = () => true;
        Look(engine);
        phone.Moving = () => phone.Inputs > 0;
        Assert.Contains("no second tap sent", Act(engine, """[{"do": "double_tap", "target": "550,1025"}]"""));
        Assert.Single(adb.Sent);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]  // the page was already moving at the last look
    public void WaitGoesOnWhileAPageReadOnItsImageMoves(bool looked)
    {
        var words = "Chargement";
        var (engine, phone, _) = StartDrawn(() => words);
        if (!looked)
            phone.Moving = () => true;
        Look(engine);
        phone.Moving = () => true;
        // The page is still there, unread: that proves nothing gone.
        var report = Act(engine, """[{"do": "wait", "text": "Chargement", "gone": true, "timeout": 0.3}]""");
        Assert.Contains("✗ wait", report);
        Assert.Contains("the web page could not be read", report);
        var until = phone.Images + 4;
        phone.Moving = () => phone.Images < until;
        words = "Prêt";
        Assert.Contains("✓ wait", Act(engine, """[{"do": "wait", "text": "Prêt", "timeout": 4}]"""));
    }

    [Fact]
    public void ATextOfTheAppItselfIsSeenGoneBesideAnUnreadPage()
    {
        var reads = 0;
        var (engine, phone, _) = Start(_ => Shown(Browser("shop.example", over: ++reads < 8 ? $"<node class='android.widget.TextView' package='{Chrome}' text='Hors ligne' bounds='[0,1700][1080,1800]' enabled='true' drawing-order='3'/>" : "")), _ => null);
        phone.Moving = () => true;
        Assert.Contains("✓ wait", Act(engine, """[{"do": "wait", "text": "Hors ligne", "gone": true, "timeout": 4}]"""));
    }

    [Fact]
    public void NothingIsTypedUnderASheetTheBrowserOpens()
    {
        var sheet = $"<node class='android.view.View' package='{Chrome}' bounds='[0,110][1080,1836]' clickable='true' enabled='true' drawing-order='3'/>";
        var (engine, _, adb) = Start(inputs => Shown(Browser("shop.example", over: inputs == 0 ? "" : sheet)), inputs => Page(Button("", 100, "name", flags: inputs == 0 ? "ce" : "cef", kind: "EditText")));
        Assert.Contains("covered by another element", Act(engine, """[{"do": "type", "target": "id:name", "text": "Léa"}]"""));
        Assert.Single(adb.Sent);  // the tap that opened the sheet, no paste
    }

    [Fact]
    public void ThePageScriptAnswerIsReadAndAHiddenTabIsNotTheScreen()
    {
        var view = NativeEngine.Parse("""{"v":true,"u":"https://a.example/","r":2.5,"x":0,"y":12.5,"w":300,"h":500,"n":[[-1,"Button","Go","","go",1,2,3,4,"cf"]]}""")!;
        Assert.Equal(("https://a.example/", 2.5, 12.5, 500.0), (view.Url, view.Ratio, view.ViewY, view.ViewHeight));
        Assert.Equal(new WebNode(-1, "Button", "Go", "", "go", 1, 2, 3, 4, "cf"), Assert.Single(view.Nodes));
        Assert.Null(NativeEngine.Parse("""{"v":false,"u":"https://a.example/","n":[]}"""));
    }

    [Fact]
    public void APointIsJudgedOnWhatIsReallyUnderTheFinger()
    {
        // The paragraph's box runs under a fixed "Pay" bar that comes first in the page: only the page knows who is in front.
        WebView Overlap(int inputs) => Page(Button("Payer 20 €", 470, "pay"), new(-1, "TextView", "Description " + inputs, "", "", 0, 100, 360, 420, ""));
        var (engine, _, adb) = Start(_ => Shown(Browser("shop.example")), Overlap);
        engine.PageHit = (_, y) => y >= 470 ? 0 : 1;
        Look(engine);
        Assert.Contains("accord=", Act(engine, """[{"do": "tap", "target": "330,1740"}]"""));
        Assert.Empty(adb.Sent);
        Assert.Contains("✓ tap", Act(engine, """[{"do": "tap", "target": "540,900"}]"""));
        // Something untold stands there, or the page is gone: nothing is pressed.
        engine.PageHit = (_, _) => -1;
        Assert.Contains("not in the list", Act(engine, """[{"do": "tap", "target": "540,900"}]"""));
        engine.PageHit = (_, _) => null;
        Assert.Contains("The page changed", Act(engine, """[{"do": "tap", "target": "540,900"}]"""));
        engine.PageHit = (_, _) => 1;
        Assert.Contains("covered by another element", Act(engine, """[{"do": "tap", "target": "Payer 20 €", "confirm": true}]"""));
        Assert.Single(adb.Sent);
    }

    [Fact]
    public void AButtonWithoutANameAsksFirst()
    {
        var (engine, _, adb) = Start(_ => Shown(Browser("shop.example")), inputs => Page(Button("", 100, "icon"), Button("n" + inputs, 300)));
        Assert.Contains("Button without a name", Act(engine, """[{"do": "tap", "target": "id:icon"}]"""));
        Assert.Empty(adb.Sent);
        Act(engine, """[{"do": "tap", "target": "id:icon", "confirm": true}]""");
        Assert.Single(adb.Sent);
    }

    [Theory]
    [InlineData("\uE163", false, true)]
    [InlineData("\U000F048A, \U000F048A", false, true)]
    [InlineData("\uE163", true, true)]
    [InlineData("\uE163 Suite", false, false)]
    [InlineData("×", false, false)]
    public void AGlyphIsNoNameForAButtonOfAPage(string text, bool inside, bool refused)
    {
        // The glyph passed for a name, on the button or on the picture in it.
        var (engine, _, adb) = Start(_ => Shown(Browser("shop.example")), inputs => inside ? Page(Button("", 100, "icon"), new(0, "TextView", text, "", "glyph", 20, 105, 30, 30, "")) : Page(Button(text, 100, "icon")));
        foreach (var id in inside ? new[] { "icon", "glyph" } : ["icon"])
        {
            var report = Act(engine, $$"""[{"do": "tap", "target": "id:{{id}}"}]""");
            Assert.Equal(refused, report.Contains("Button without a name", StringComparison.Ordinal));
            Assert.Equal(refused ? 0 : 1, adb.Sent.Count);
        }
        if (!refused)
            return;
        Act(engine, """[{"do": "tap", "target": "id:icon", "confirm": true}]""");
        Assert.Single(adb.Sent);
    }

    [Fact]
    public void ABanksInstalledAppIsKnownByThePagesOwnAddress()
    {
        var bank = true;
        var (engine, _, adb) = Start(_ => Shown(Browser("")), inputs => Page(Button("Suite " + inputs, 100)) with { Url = bank ? "https://www.labanquepostale.fr/" : "https://shop.example/" });
        Look(engine);
        Assert.Contains("of a protected site", Act(engine, """[{"do": "tap", "target": "540,900"}]"""));
        Assert.Empty(adb.Sent);
        // Left for another site, still without an address bar: ordinary again.
        bank = false;
        Assert.Contains("Suite 0", Look(engine));
        Act(engine, """[{"do": "tap", "target": "Suite 0"}]""");
        Assert.Single(adb.Sent);
    }

    [Theory]
    [InlineData(200)]  // half the surface: another window's page
    [InlineData(720)]
    public void AnotherWindowsPageIsNotLaid(double width)
    {
        var tree = System.Xml.Linq.XDocument.Parse(Browser("shop.example")).Root!;
        var page = Assert.Single(NativeEngine.EmptyPages(tree, 1080, 1920));
        Assert.Null(NativeEngine.Graft(page, Page(Button("Go", 50)) with { ViewWidth = width }, Shown(tree.ToString()), Chrome));
    }

    [Fact]
    public void AToolbarAtTheBottomLeavesThePageAtTheTop()
    {
        var tree = System.Xml.Linq.XDocument.Parse(Browser("shop.example").Replace("[0,110][1080,270]", "[0,1676][1080,1836]", StringComparison.Ordinal).Replace("[200,110][900,270]", "[200,1676][900,1836]", StringComparison.Ordinal)).Root!;
        var page = Assert.Single(NativeEngine.EmptyPages(tree, 1080, 1920));
        Assert.Equal(110, NativeEngine.Graft(page, Page(Button("Go", 50)), Shown(tree.ToString()), Chrome));
    }

    [Fact]
    public void AButtonInsideTheNamedTextIsWhatIsJudged()
    {
        var (engine, _, adb) = Start(_ => Shown(Browser("shop.example")), _ => Page(new(-1, "TextView", "Livraison demain", "", "", 10, 100, 300, 60, ""), Button("Payer", 110, "pay", parent: 0)));
        engine.PageHit = (_, _) => 1;
        Assert.Contains("accord=", Act(engine, """[{"do": "tap", "target": "Livraison demain"}]"""));
        Assert.Empty(adb.Sent);
    }

    [Theory]
    [InlineData("type")]
    [InlineData("clear")]
    public void AFieldUnderAButtonIsNotTappedForTyping(string action)
    {
        var (engine, _, adb) = Start(_ => Shown(Browser("shop.example")), _ => Page(Button("Payer 20 €", 470, "pay"), Button("", 470, "field", flags: "ce", kind: "EditText")));
        engine.PageHit = (_, _) => 0;
        Look(engine);
        Assert.Contains("nothing typed", Act(engine, $$"""[{"do": "{{action}}", "target": "330,1740", "text": "x"}]"""));
        Assert.Empty(adb.Sent);
    }

    [Fact]
    public void ABlankPartOfThePageIsSwipedFreelyAndTappedOnConfirm()
    {
        var (engine, _, adb) = Start(_ => Shown(Browser("shop.example")), inputs => Page(Button("n" + inputs, 10)));
        engine.PageHit = (_, _) => -2;
        Look(engine);
        Assert.Contains("Nothing that can be pressed", Act(engine, """[{"do": "tap", "target": "540,1200"}]"""));
        Assert.Empty(adb.Sent);
        Assert.Contains("✓ swipe", Act(engine, """[{"do": "swipe", "target": "900,1200", "to": "200,1200"}]"""));
        Assert.Contains("✓ tap", Act(engine, """[{"do": "tap", "target": "540,1200", "confirm": true}]"""));
    }

    [Fact]
    public void AStickyButtonIsPressedByNameWithTextRunningUnderIt()
    {
        var (engine, _, adb) = Start(_ => Shown(Browser("shop.example")), inputs => Page(Button("Menu", 10, "menu"), new(-1, "TextView", "Article " + inputs, "", "", 0, 0, 360, 400, "")));
        engine.PageHit = (_, y) => y < 60 ? 0 : 1;
        Assert.Contains("✓ tap", Act(engine, """[{"do": "tap", "target": "Menu"}]"""));
        Assert.Single(adb.Sent);
    }

    [Theory]
    [InlineData("android.webkit.WebView")]
    [InlineData("android.widget.FrameLayout")]
    public void APointOverTheBareSurfaceAsksThePage(string surface)
    {
        var (engine, _, adb) = Start(_ => Shown(Browser("shop.example").Replace($"class='android.widget.FrameLayout' package='{Chrome}' content-desc", $"class='{surface}' package='{Chrome}' content-desc", StringComparison.Ordinal)), _ => Page(Button("Payer", 10, "pay")));
        engine.PageHit = (_, _) => -1;
        Look(engine);
        Assert.Contains("not in the list", Act(engine, """[{"do": "tap", "target": "540,1200"}]"""));
        Assert.Empty(adb.Sent);
    }

    /// <summary>The second step's target comes, wakes up or clears a few reads after the first gesture.</summary>
    [Theory]
    [InlineData("", "Next")]
    [InlineData("<node class='android.widget.Button' package='com.example.app' text='Next' bounds='[100,900][500,1000]' enabled='false' clickable='true'/>", "Next")]
    [InlineData("", "id:next")]
    public void AStepWaitsAMomentForItsLateTarget(string early, string target)
    {
        var late = 0;
        static string App(string inside) => "<hierarchy><node class='android.widget.FrameLayout' package='com.example.app' bounds='[0,0][1080,1920]' enabled='true'>" + inside + "</node></hierarchy>";
        static string Row(string text, string id, int top) => $"<node class='android.widget.Button' package='com.example.app' text='{text}' resource-id='com.example.app:id/{id}' bounds='[100,{top}][500,{top + 100}]' enabled='true' clickable='true'/>";
        var (engine, _, adb) = Start(inputs => Shown(inputs == 0 ? App(Row("Open", "open", 200)) : inputs == 1 ? App(Row("Opened", "open", 200) + (late++ < 6 ? early : Row("Next", "next", 900))) : App(Row("Done", "done", 300))), _ => null);
        var report = Act(engine, $$"""[{"do": "tap", "target": "Open"}, {"do": "tap", "target": "{{target}}"}]""");
        Assert.DoesNotContain("✗", report);
        Assert.Equal(["input tap 300 250", "input tap 300 950"], adb.Sent);
    }

    [Fact]
    public void AMissingTargetIsStillSaidMissing()
    {
        var (engine, _, adb) = Start(inputs => Shown(Browser("shop.example")), inputs => Page(Button("n" + inputs, 10)));
        Assert.Contains("✗ tap: Target not found", Act(engine, """[{"do": "tap", "target": "n0"}, {"do": "tap", "target": "Nowhere"}]"""));
        Assert.Single(adb.Sent);
    }

    private static string Phone13(string inside) => "<hierarchy><node class='android.widget.FrameLayout' package='com.example.app' bounds='[0,0][1080,1920]' enabled='true'>" + inside + "</node></hierarchy>";

    [Fact]
    public void ASaveThatGoesGreyIsAnEffect()
    {
        var (engine, _, adb) = Start(inputs => Shown(Phone13($"<node class='android.widget.Button' package='com.example.app' content-desc='Save' bounds='[100,200][500,300]' enabled='{(inputs == 0 ? "true" : "false")}' clickable='true'/>")), _ => null);
        Assert.Contains("✓ tap", Act(engine, """[{"do": "tap", "target": "Save"}]"""));
        Assert.Single(adb.Sent);
    }

    [Fact]
    public void WhatCoversATargetIsNamed()
    {
        var (engine, _, adb) = Start(_ => Shown(Phone13("<node class='android.widget.Button' package='com.example.app' text='Create' bounds='[100,200][500,300]' enabled='true' clickable='true' drawing-order='1'/><node class='android.view.View' package='com.example.app' resource-id='com.example.app:id/tooltip_scrim' bounds='[0,0][1080,1920]' enabled='true' clickable='true' drawing-order='2'/>")), _ => null);
        Assert.Contains("covered by another element (View #tooltip_scrim)", Act(engine, """[{"do": "tap", "target": "Create"}]"""));
        Assert.Empty(adb.Sent);
    }

    /// <summary>An app slides in, or has drawn nothing yet, right after its opening.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOpenedAppIsToldOnceItStandsStill(bool empty)
    {
        var reads = 0;
        static string Row(int left) => $"<hierarchy><node class='android.widget.FrameLayout' package='{Chrome}' bounds='[0,0][1080,1920]' enabled='true'><node class='android.widget.Button' package='{Chrome}' text='First' bounds='[{left},200][{left + 100},300]' enabled='true' clickable='true'/></node></hierarchy>";
        var (engine, _, _) = Start(inputs => Shown(inputs == 0 ? Row(0) : ++reads < 8 ? empty ? "<hierarchy/>" : Row(800 - reads * 90) : Row(50)), _ => null);
        var report = Text(engine.Execute("launch", new JsonObject { ["app"] = Chrome }));
        Assert.Contains("Button \"First\" [click] @100,250", report);
    }
}
