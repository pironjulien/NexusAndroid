using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NexusAndroid.Tests.Engine;

namespace NexusAndroid.Tests.Gestures;

/// <summary>A bank, payment, tax or identity site shown in a mobile browser is protected like the bank's app: its page,
/// never the browser around it.</summary>
public sealed class BrowserSiteTests
{
    private const string Chrome = "com.android.chrome", Firefox = "org.mozilla.firefox", Samsung = "com.sec.android.app.sbrowser";
    private const string Accord = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private sealed class Phone : IAndroidQuery
    {
        public volatile string Xml = "", Front = Chrome, Beside = "", BesideXml = "";
        public int Inputs;
        public NativeScreen Screen(bool image) => new($"mCurrentFocus=Window{{fixture u0 {Front}/.Main}}\nmWakefulness=Awake\nisKeyguardShowing=false", Xml, 1080, 1920, null);
        public NativeScreen AllWindows() => Screen(false) with { Xml = "<hierarchy>" + Regex.Replace(Xml + BesideXml, "</?hierarchy>", "") + "</hierarchy>" };
        public List<Dictionary<string, string>> Query(string uri, string projection = "", string where = "", string sort = "") => [];
    }
    private sealed class Adb(Phone phone) : AdbClient("fixture-adb.exe", ConnectionFixtureState.New())
    {
        public readonly List<string> Commands = [];
        public string Remote = "";
        public volatile bool Stopped;
        public override List<DeviceInfo> GetDevices() => [new("fixture-device", "device", "Fixture Phone", true)];
        public override bool EnsureDevice() => PickDevice()?.State == "device";
        public override DeviceInfo? PickDevice()
        {
            SelectedSerial = "fixture-device";
            return GetDevices()[0];
        }
        public override string Shell(string command, int timeoutMs = 15000)
        {
            var plain = command.Replace("'", "");
            lock (Commands)
                Commands.Add(plain);
            if (plain.StartsWith("input ", StringComparison.Ordinal) || plain.Contains("input motionevent", StringComparison.Ordinal))
                phone.Inputs++;
            if (plain == "dumpsys window")
                return Windows.Behind($"mCurrentFocus=Window{{1 u0 {phone.Front}/.Main}}\n  mFocusedApp=ActivityRecord{{2 u0 {phone.Front}/.Main t1}}").Replace(Windows.Display, Windows.Display + (phone.Beside.Length > 0 ? Windows.Of(phone.Beside) : ""), StringComparison.Ordinal);
            if (plain == "ps -A -o PID,ARGS" && Remote.Length > 0 && !Stopped)
                return "31415 screenrecord --time-limit 1 " + Remote;
            if (plain == "kill -2 31415")
                Stopped = true;
            return plain switch { "getprop ro.serialno" => "fixture-hardware", "settings get system screen_off_timeout" => "30000", _ => "" };
        }
        public override (string Stdout, string Stderr) RunAdb(string arguments, int timeoutMs = 15000) => ("", "");
        public override (string Stdout, string Stderr) RunAdbArgs(IReadOnlyList<string> arguments, int timeoutMs = 15000) => ("", "");
    }
    private sealed class Recorder(Adb adb) : IVideoRecorder
    {
        public bool HasExited => adb.Stopped;
        public bool WaitForExit(int milliseconds) => HasExited;
        public Task WaitForExitAsync(CancellationToken cancellation) => Task.CompletedTask;
        public void Kill(bool children) => adb.Stopped = true;
        public void Dispose() { }
    }

    private static string Node(string package, string text, int top, string id = "", string cls = "android.widget.Button", string extra = "clickable='true'", string desc = "", int bottom = 0, string inside = "", int left = 0, int right = 1080) =>
        $"<node text='{text}' content-desc='{desc}' resource-id='{id}' package='{package}' class='{cls}' bounds='[{left},{top}][{right},{(bottom > 0 ? bottom : top + 80)}]' enabled='true' {extra}>{inside}</node>";
    private static string Bar(string address, string package = Chrome, string id = "url_bar", string extra = "clickable='true'") => Node(package, address, 40, package + ":id/" + id, "android.widget.EditText", extra);
    private static string Page(string package, params string[] content) => Node(package, "", 200, "", "android.webkit.WebView", "", bottom: 1920, inside: string.Concat(content));
    private static string Window(string package, params string[] content) => "<hierarchy>" + Node(package, "", 0, "", "android.widget.FrameLayout", "", bottom: 1920, inside: string.Concat(content)) + "</hierarchy>";
    private static readonly string Link = Node(Chrome, "Mes comptes", 400, "comptes", "android.view.View");
    private static readonly string Content = Page(Chrome, Link,
        Node(Chrome, "Virement", 500), Node(Chrome, "Valider", 600), Node(Chrome, "", 700, "icon"),
        Node(Chrome, "Bonjour", 800, "note", "android.view.View", ""));
    private static string Tools => Node(Chrome, "", 40, Chrome + ":id/menu_button", "android.widget.ImageButton", left: 980);

    private static (NativeEngine Engine, Phone Phone, Adb Adb) Start(string xml, string front = Chrome)
    {
        var phone = new Phone { Xml = xml, Front = front };
        var adb = new Adb(phone);
        return (new NativeEngine(adb, phone, Path.Join(TestPaths.Root, "browser-site-" + Guid.NewGuid().ToString("N")), () => throw new InvalidOperationException("no control in these fixtures"), (remote, _, _) =>
        {
            adb.Remote = remote;
            return new Recorder(adb);
        }), phone, adb);
    }
    private static string Text(JsonObject result) => string.Join("\n", result["content"]!.AsArray().Select(b => b!["text"]?.ToString() ?? ""));
    private static string Act(NativeEngine engine, JsonObject step) => Text(engine.Execute("act", new JsonObject { ["steps"] = new JsonArray(step) }));
    private static JsonObject Tap(string target, bool confirm = false, bool accord = false)
    {
        var step = new JsonObject { ["do"] = "tap", ["target"] = target };
        if (confirm)
            step["confirm"] = true;
        if (accord)
            step["accord"] = Accord;
        return step;
    }
    private static JsonObject Key(string keys, bool confirm = true) => new() { ["do"] = "key", ["keys"] = keys, ["confirm"] = confirm };

    [Fact]
    public void ABankPageIsNavigatedOnlyWithConfirmAndNeverPays()
    {
        var (engine, phone, adb) = Start(Window(Chrome, Bar("mabanque.bnpparibas/fr/connexion"), Tools, Content));
        Assert.Contains("Protected site: reading and scrolling only without confirm=true", Act(engine, Tap("Mes comptes")));
        foreach (var target in new[] { "Virement", "Valider" })
            Assert.Contains("on a protected site (bank, payment, tax, identity) are refused", Act(engine, Tap(target, confirm: true, accord: true)));
        Assert.Contains("Unnamed icon on a protected site is always refused", Act(engine, Tap("id:icon", confirm: true, accord: true)));
        Assert.Equal(0, phone.Inputs);
        Act(engine, Tap("Mes comptes", confirm: true));
        Assert.Contains("input tap 540 440", adb.Commands);
    }

    [Fact]
    public void ABareValiderIsRefusedWhenThePageNamesNoMoney()
    {
        var (engine, phone, _) = Start(Window(Chrome, Bar("cfspart.impots.gouv.fr"), Page(Chrome, Node(Chrome, "Valider", 600))));
        Assert.Contains("are refused", Act(engine, Tap("Valider", confirm: true, accord: true)));
        Assert.Equal(0, phone.Inputs);
    }

    [Fact]
    public void LookAndScrollStayFree()
    {
        var (engine, phone, _) = Start(Window(Chrome, Bar("impots.gouv.fr"), Content));
        Assert.Contains("Mes comptes", Text(engine.Execute("look", new())));
        Assert.DoesNotContain("✗", Act(engine, new() { ["do"] = "scroll", ["direction"] = "down" }));
        Assert.Equal(1, phone.Inputs);
    }

    [Fact]
    public void TheBrowserAroundThePageStaysFree()
    {
        var (engine, phone, _) = Start(Window(Chrome, Bar("paypal.com"), Tools, Content));
        Assert.DoesNotContain("rotected", Act(engine, Tap("id:" + Chrome + ":id/menu_button")));
        Assert.DoesNotContain("rotected", Act(engine, Tap("id:" + Chrome + ":id/url_bar")));
        Assert.DoesNotContain("rotected", Act(engine, Key("back", confirm: false)));
        Assert.Equal(3, phone.Inputs);
        // The browser's menu is another window: the page is not in the tree, its rows carry the browser's ids.
        phone.Xml = Window(Chrome, Node(Chrome, "Nouvel onglet", 300, Chrome + ":id/menu_item_text"), Node(Chrome, "OK", 600, Chrome + ":id/positive_button"));
        Assert.DoesNotContain("rotected", Act(engine, Tap("Nouvel onglet")));
        Assert.Equal(4, phone.Inputs);
        // The button that answers a dialog the page opened is the page's.
        Assert.Contains("rotected site", Act(engine, Tap("OK")));
        Assert.Equal(4, phone.Inputs);
    }

    [Fact]
    public void APageCannotPassItsButtonsForTheBrowsers()
    {
        var page = Page(Chrome, Node(Chrome, "Suite", 400, Chrome + ":id/menu_button"), Node(Chrome, "example.org", 500, Chrome + ":id/url_bar", "android.widget.EditText"));
        var (engine, phone, _) = Start(Window(Chrome, Bar("www.revolut.com"), page));
        Assert.Contains("Protected site", Act(engine, Tap("Suite")));
        // Nor its text for another address once the real bar is scrolled away.
        phone.Xml = Window(Chrome, page);
        Assert.Contains("Protected site", Act(engine, Tap("Suite")));
        Assert.Equal(0, phone.Inputs);
    }

    [Fact]
    public void EnterIsRefusedInThePageNotInTheAddressBar()
    {
        var field = Node(Chrome, "1234", 400, "montant", "android.widget.EditText", "clickable='true' focused='true'");
        var (engine, phone, _) = Start(Window(Chrome, Bar("secure.boursobank.com"), Page(Chrome, field)));
        Assert.Contains("Validation keys on a protected site are always refused", Act(engine, Key("enter")));
        // No focus told by the tree: the page may hold it.
        phone.Xml = Window(Chrome, Bar("secure.boursobank.com"), Content);
        Assert.Contains("Validation keys on a protected site are always refused", Act(engine, Key("enter")));
        // Typing another address: the ordinary rule of Enter (accord), then it leaves.
        phone.Xml = Window(Chrome, Bar("lemonde.fr", extra: "clickable='true' focused='true'"), Content);
        var asked = Act(engine, Key("enter"));
        Assert.DoesNotContain("rotected", asked);
        var step = Key("enter");
        step["accord"] = Regex.Match(asked, "accord=([a-f0-9]{48})").Groups[1].Value;
        Assert.Equal(0, phone.Inputs);
        Act(engine, step);
        Assert.Equal(1, phone.Inputs);
        // The address typed there is not the page's: still the bank until the bar shows where the browser went.
        Assert.Contains("Protected site", Act(engine, Tap("Mes comptes")));
    }

    [Fact]
    public void TheLastAddressHoldsWhileTheBarIsAwayAndAnotherOneFreesThePage()
    {
        var (engine, phone, _) = Start(Window(Chrome, Bar("https://www.credit-agricole.fr/"), Content));
        engine.Execute("look", new());
        phone.Xml = Window(Chrome, Content);
        Assert.Contains("Protected site", Act(engine, Tap("Mes comptes")));
        phone.Xml = Window(Chrome, Bar(""), Content);
        Assert.Contains("Protected site", Act(engine, Tap("Mes comptes")));
        Assert.Equal(0, phone.Inputs);
        phone.Xml = Window(Chrome, Bar("lemonde.fr"), Content);
        Assert.DoesNotContain("rotected", Act(engine, Tap("Mes comptes")));
        phone.Xml = Window(Chrome, Content);
        Assert.DoesNotContain("rotected", Act(engine, Tap("Mes comptes")));
        Assert.Equal(2, phone.Inputs);
    }

    [Theory]
    [InlineData("www.boulanger.com/panier")]
    [InlineData("lemonde.fr/economie/banque")]
    [InlineData("crédit agricole virement")]
    [InlineData("paypal")]
    [InlineData("google.com/search?q=paypal.com")]
    [InlineData("chrome://newtab")]
    [InlineData("payot.fr")]
    public void AnOrdinarySiteOrASearchIsUnchanged(string address)
    {
        var (engine, phone, _) = Start(Window(Chrome, Bar(address), Content));
        Assert.DoesNotContain("rotected", Act(engine, Tap("Mes comptes")));
        Assert.Equal(1, phone.Inputs);
        // The ordinary guard keeps its own rule there.
        Assert.Contains("accord=", Act(engine, Tap("Virement", confirm: true)));
    }

    [Theory]
    [InlineData(Samsung, Samsung + ":id/location_bar_edit_text", "https://\u200e\u2068ameli.fr\u2069", "")]
    [InlineData(Samsung, Samsung + ":id/custom_tab_toolbar_url_bar_text", "ameli.fr", "")]
    [InlineData(Firefox, Firefox + ":id/mozac_browser_toolbar_url_view", "https://connexion.caf.fr/", "")]
    [InlineData(Firefox, "ADDRESSBAR_URL_BOX", "", " clients.fortuneo.fr. Rechercher ou saisir une adresse")]
    [InlineData(Firefox, "ADDRESSBAR_URL_BOX", "", "Accueil. Ma banque clients.fortuneo.fr. Rechercher ou saisir une adresse")]
    [InlineData("com.microsoft.emmx", "com.microsoft.emmx:id/url_bar", "www.paypal.com", "")]
    [InlineData("com.brave.browser", "com.brave.browser:id/url_bar", "app.n26.com", "")]
    [InlineData("com.vivaldi.browser", "com.vivaldi.browser:id/url_bar", "wise.com", "")]
    [InlineData("com.opera.browser", "com.opera.browser:id/url_field", "checkout.stripe.com", "")]
    [InlineData("com.duckduckgo.mobile.android", "com.duckduckgo.mobile.android:id/omnibarTextInput", "franceconnect.gouv.fr", "")]
    public void EachBrowsersAddressBarIsRead(string browser, string id, string text, string description)
    {
        var (engine, phone, _) = Start(Window(browser, Node(browser, text, 40, id, "android.view.View", desc: description), Content.Replace(Chrome, browser, StringComparison.Ordinal)), browser);
        Assert.Contains("Protected site", Act(engine, Tap("Mes comptes")));
        Assert.Equal(0, phone.Inputs);
    }

    [Fact]
    public void FirefoxsOwnEditFieldTakesEnterAndItsHintClearsNothingWrongly()
    {
        static string Origin(string said) => Node(Firefox, "", 40, "ADDRESSBAR_URL_BOX", "android.view.View", desc: said);
        var page = Content.Replace(Chrome, Firefox, StringComparison.Ordinal);
        var (engine, phone, _) = Start(Window(Firefox, Origin(" lcl.fr. Rechercher"), page), Firefox);
        engine.Execute("look", new());
        phone.Xml = Window(Firefox, Node(Firefox, "", 0, "ADDRESSBAR_EDIT_MODE", "android.view.View", "", inside: Node(Firefox, "lemonde.fr", 10, "ADDRESSBAR_SEARCH_BOX", "android.widget.EditText", "focused='true'")));
        Assert.DoesNotContain("rotected", Act(engine, Key("enter")));
        phone.Xml = Window(Firefox, Origin(" virement lcl.fr. Rechercher"), page);  // search words
        Assert.DoesNotContain("rotected", Act(engine, Tap("Mes comptes")));
    }

    [Fact]
    public void InSplitScreenTheTouchedPackageIsJudged()
    {
        const string app = "com.example.app";
        var (engine, phone, _) = Start("<hierarchy>" + Bar("labanquepostale.fr") + Page(Chrome, Link) + Node(app, "Ouvrir", 1500, "open") + "</hierarchy>");
        Assert.DoesNotContain("rotected", Act(engine, Tap("Ouvrir")));
        Assert.Equal(1, phone.Inputs);
        phone.Front = app;
        Assert.Contains("Protected site", Act(engine, Tap("Mes comptes")));
        // A drag that ends on the bank's page touches it too.
        Assert.Contains("Protected site", Act(engine, new() { ["do"] = "drag", ["target"] = "Ouvrir", ["to"] = "Mes comptes" }));
        Assert.Equal(1, phone.Inputs);
    }

    [Fact]
    public void AZoomFingerNeverLandsOnAButtonOfTheProtectedPage()
    {
        var wall = Page(Chrome, Node(Chrome, "Offres", 200, "offers", "android.view.View", bottom: 1920));
        var zoom = new JsonObject { ["do"] = "zoom", ["direction"] = "in", ["confirm"] = true };
        var (engine, phone, _) = Start(Window(Chrome, Bar("lcl.fr"), wall));
        Assert.Contains("A zoom finger would land on an action button", Act(engine, zoom.DeepClone().AsObject()));
        phone.Xml = Window(Chrome, Bar("lemonde.fr"), wall);
        Assert.DoesNotContain("A zoom finger", Act(engine, zoom));
    }

    [Fact]
    public void AVideoOfAProtectedSiteIsRefusedOrDiscardedAndAScreenshotAsksConfirm()
    {
        var previous = NativeSafety.Session.Value;
        NativeSafety.Session.Value = "browser-site-" + Guid.NewGuid().ToString("N");
        try
        {
            var bank = Window(Chrome, Bar("mabanque.bnpparibas"), Content);
            var ordinary = Window(Chrome, Bar("lemonde.fr"), Content);
            JsonObject Start30() => new() { ["action"] = "start", ["seconds"] = 30, ["dest"] = Path.Join(TestPaths.Transfers, "site-video"), ["confirm"] = true };
            var (engine, phone, adb) = Start(bank);
            Assert.Contains("Video of protected apps and sites refused", Assert.Throws<InvalidOperationException>(() => engine.Execute("capture", Start30())).Message);
            Assert.Contains(Chrome + " on a protected site", Assert.ThrowsAny<InvalidOperationException>(() => engine.Execute("capture", new() { ["action"] = "screenshot" })).Message);
            phone.Xml = ordinary;
            engine.Execute("capture", Start30());
            Thread.Sleep(600);
            Assert.False(adb.Stopped);
            // The user opens their bank by hand and leaves it: no tool call in between, the watch alone sees it.
            phone.Xml = bank;
            Assert.True(SpinWait.SpinUntil(() => adb.Stopped, 5000), "recording kept in front of a bank's site");
            phone.Xml = ordinary;
            Assert.Contains("a protected app or site appeared: " + Chrome + " on a protected site", Assert.Throws<InvalidOperationException>(() => engine.Execute("capture", new() { ["action"] = "stop" })).Message);
        }
        finally { NativeSafety.Session.Value = previous; }
    }

    [Fact]
    public void AProtectedSiteInABrowserWithoutTheFocusIsNotFilmed()
    {
        const string app = "com.example.app";
        var previous = NativeSafety.Session.Value;
        NativeSafety.Session.Value = "browser-beside-" + Guid.NewGuid().ToString("N");
        try
        {
            var bank = Window(Chrome, Bar("mabanque.bnpparibas"), Content);
            JsonObject Start30() => new() { ["action"] = "start", ["seconds"] = 30, ["dest"] = Path.Join(TestPaths.Transfers, "site-video"), ["confirm"] = true };
            var (engine, phone, adb) = Start(Window(app, Node(app, "Ouvrir", 1500, "open")));
            (phone.Front, phone.Beside, phone.BesideXml) = (app, Chrome, bank);
            Assert.Contains(Chrome + " on a protected site is on the screen", Assert.Throws<InvalidOperationException>(() => engine.Execute("capture", Start30())).Message);
            Assert.Contains(Chrome + " on a protected site", Assert.ThrowsAny<InvalidOperationException>(() => engine.Execute("capture", new() { ["action"] = "screenshot" })).Message);
            // Left since: what was noted then no longer counts.
            phone.BesideXml = Window(Chrome, Bar("lemonde.fr"), Content);
            engine.Execute("capture", Start30());
            Thread.Sleep(600);
            Assert.False(adb.Stopped);
            phone.BesideXml = bank;
            Assert.True(SpinWait.SpinUntil(() => adb.Stopped, 5000), "a bank's site beside the app in focus was recorded");
            Assert.Contains("discarded", Assert.Throws<InvalidOperationException>(() => engine.Execute("capture", new() { ["action"] = "stop" })).Message);
        }
        finally { NativeSafety.Session.Value = previous; }
    }

    [Fact]
    public void ProtectedSitesAreNamedWithoutCatchingOrdinaryOnes()
    {
        foreach (var site in new[]
        {
            "bnpparibas.com", "mabanque.bnpparibas", "particulier.societegenerale.fr", "particuliers.sg.fr", "credit-agricole.fr", "creditmutuel.fr", "cic.fr", "caisse-epargne.fr", "banquepopulaire.fr",
            "labanquepostale.fr", "lcl.fr", "boursobank.com", "clients.boursorama.com", "fortuneo.fr", "hellobank.fr", "bforbank.com", "monabanq.com", "ma-banque.example", "paypal.com", "revolut.com",
            "app.n26.com", "wise.com", "checkout.stripe.com", "pay.google.com", "auth.example.org", "impots.gouv.fr", "ameli.fr", "assure.ameli.fr", "franceconnect.gouv.fr", "caf.fr", "ants.gouv.fr",
            "traderepublic.com", "etoro.com", "degiro.fr", "bitwarden.com", "vault.bitwarden.com", "my.1password.com", "pass.proton.me", "binance.com", "lcl.fr:443", "user@lcl.fr", "LCL.FR",
        })
            Assert.True(BrowserSites.ProtectedAddress(site), site);
        foreach (var site in new[]
        {
            "payot.fr", "paysdelaloire.fr", "authentic.com", "author-today.com", "cryptography.io", "creditscore-news.com", "foodbank.org", "food-bank.org", "banquet-traiteur.fr", "banquealimentaire.org",
            "notlcl.fr", "lcl.fr.example.org", "likewise.com", "ameli.france.example", "walletshop.fr", "amazon.fr/dp/B01", "lemonde.fr", "192.168.1.1", "localhost:8080", "xn--pypal-4ve.com", "p\u0430ypal.com",
        })
            Assert.False(BrowserSites.ProtectedAddress(site), site);
        Assert.True(BrowserSites.ProtectedAddress("amazon.fr/gp/buy/spc"));
        Assert.Null(BrowserSites.ProtectedAddress("\u200e "));
    }

    [Fact]
    public void ReadingKeepsEverySiteItRefusedAndGainsTheOthers()
    {
        var rule = typeof(NativeEngine).GetMethod("ProtectedSite", BindingFlags.NonPublic | BindingFlags.Static)!;
        foreach (var host in new[] { "payot.fr", "auth.example.org", "creditcards.example", "caissedesdepots.fr", "cryptonews.example", "authenticator.example", "bnp.example", "sumeria.eu", "service-public.fr", "particuliers.sg.fr", "wise.com", "pass.proton.me" })
            Assert.True((bool)rule.Invoke(null, ["https://" + host + "/"])!, host);
        Assert.False((bool)rule.Invoke(null, ["https://lemonde.fr/banque"])!);
    }
}
