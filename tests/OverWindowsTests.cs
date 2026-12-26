using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NexusAndroid.Tests.Gestures;

/// <summary>What stands over the page (suggestions, notification banners, other apps), and which of several elements a name
/// or a finger really means.</summary>
public sealed partial class ActReportTests
{
    private static NativeScreen Over(NativeScreen screen, params string[] windows) => screen with { Over = "<hierarchy>" + string.Concat(windows) + "</hierarchy>" };
    private static string Of(string package, string node) => node.Replace(App, package, StringComparison.Ordinal);
    private static readonly string Under = Node("New chat", 0, 100, 1080, 1800, id: "body");
    private static readonly string Suggestions = Node("", 0, 400, 1080, 1700, "android.widget.FrameLayout", extra: "", inside:
        Node("", 0, 400, 1080, 560, "android.view.ViewGroup", inside: Node("Mia Scott", 180, 420, 1000, 480, "android.widget.TextView", extra: "")));
    private static string Banner(string text, string button, string beside = "") => Of("com.android.systemui", Node("", 40, 150, 1040, 480, "android.widget.FrameLayout", "com.android.systemui:id/expandableNotificationRow", inside:
        Node(text, 250, 200, 900, 260, "android.widget.TextView", extra: "") + Node(button, 220, 330, 500, 460, id: "com.android.systemui:id/action0") + (beside.Length > 0 ? Node(beside, 520, 330, 800, 460, id: "com.android.systemui:id/action0") : "")));
    private static NativeScreen Pressed => Screen(Node("Done", 0, 200, 1080, 300, "android.widget.TextView", extra: ""));

    [Fact]
    public void TheSuggestionsOfAFieldAreListedAndPressed()
    {
        var (engine, _, adb, _) = Start((inputs, _) => inputs == 0 ? Over(Screen(Under), Suggestions) : Pressed);
        var list = Look(engine);
        Assert.Contains("\"Mia Scott\"", list);
        Assert.DoesNotContain("over the app", list);
        Assert.Contains("✓ tap", Act(engine, """[{"do": "tap", "target": "Mia Scott"}]"""));
        Assert.Equal("input tap 590 450", Assert.Single(adb.Sent));
    }

    [Fact]
    public void APointOnASuggestionIsJudgedOnItNotOnThePageBehind()
    {
        // Harmless page, suggestion that sends: the finger lands on the suggestion.
        var (engine, _, adb, _) = Start((inputs, _) => inputs == 0 ? Over(Screen(Under), Suggestions.Replace("Mia Scott", "Send", StringComparison.Ordinal)) : Pressed);
        Look(engine);
        Assert.Contains("requiring the user's agreement: tap on \"Send\"", Act(engine, """[{"do": "tap", "target": "590,450"}]"""));
        // Beside the words of the row: the row. Below the last row: the bare window.
        Assert.Contains("requiring the user's agreement", Act(engine, """[{"do": "tap", "target": "60,540"}]"""));
        Assert.Contains("No readable element under target", Act(engine, """[{"do": "tap", "target": "540,1600"}]"""));
        Assert.Empty(adb.Sent);
        // The other way round: a page that sends says nothing of a harmless suggestion.
        var (calm, _, sent, _) = Start((inputs, _) => inputs == 0 ? Over(Screen(Under.Replace("New chat", "Send", StringComparison.Ordinal)), Suggestions) : Pressed);
        Look(calm);
        Act(calm, """[{"do": "tap", "target": "590,450"}]""");
        Assert.Single(sent.Sent);
    }

    [Fact]
    public void ANotificationOverTheAppIsNamedAndCoversWhatIsUnderIt()
    {
        var (engine, _, adb, _) = Start((_, _) => Over(Screen(Node("Archive", 300, 350, 440, 440, id: "archive"), Open), Banner("Lunch at noon", "Mark as read")));
        var list = Look(engine);
        Assert.Matches("\"Lunch at noon\".*\\(over the app: com.android.systemui\\)", list);
        Assert.DoesNotMatch("\"Archive\".*over the app", list);
        Assert.Contains("covered by another element (com.android.systemui: Button \"Mark as read\")", Act(engine, """[{"do": "tap", "target": "Archive"}]"""));
        Assert.Empty(adb.Sent);
    }

    [Theory]
    [InlineData("Incoming video call", "Accept", "")]
    [InlineData("Appel vidéo entrant", "Accepter", "")]
    [InlineData("Marie is calling you", "Accept", "")]
    [InlineData("Marie vous appelle", "Accepter", "")]
    [InlineData("Marie", "Accept", "Decline")]
    [InlineData("Marie", "Accepter", "Refuser")]
    [InlineData("Incoming video call", "Video", "Decline")]
    [InlineData("Appel vidéo entrant", "Vidéo", "Refuser")]
    [InlineData("Marie", "Join", "Hang Up")]
    [InlineData("Marie started a call", "Join", "")]
    [InlineData("Marie a démarré un appel", "Rejoindre", "")]
    [InlineData("Incoming call", "Hang up & accept", "")]
    [InlineData("Incoming call", "Decline & answer", "")]
    [InlineData("Appel entrant", "Refuser et répondre", "")]
    [InlineData("Marie", "Raccrocher et répondre", "Refuser")]
    public void AButtonOfANotificationKeepsItsOwnGuards(string text, string button, string beside)
    {
        var (engine, _, adb, _) = Start((_, _) => Over(Screen(Under), Banner(text, button.Replace("&", "&amp;", StringComparison.Ordinal), beside)));
        Look(engine);
        var refused = Act(engine, """[{"do": "tap", "target": "360,400"}]""");
        Assert.Contains($"requiring the user's agreement: tap on \"{button}\" in com.android.systemui, over com.example.app", refused);
        Assert.Empty(adb.Sent);
        // A word of the notification says nothing of the app's own button, and the other way round.
        Assert.DoesNotContain("agreement", Act(engine, """[{"do": "tap", "target": "540,1500"}]"""));
    }

    [Fact]
    public void InACallOverTheAppOnlyTheButtonThatDeclinesIsFree()
    {
        foreach (var decline in new[] { "Decline", "Hang up", "Ignore", "Refuser l’appel", "Raccrocher", "Ignorer", "Ignore call" })
        {
            var (engine, _, adb, _) = Start((_, _) => Over(Screen(Under), Banner("Incoming call", "Video", decline)));
            Look(engine);
            Assert.Contains("requiring the user's agreement", Act(engine, """[{"do": "swipe", "target": "360,400", "to": "361,400"}]"""));
            Assert.Empty(adb.Sent);
            Assert.DoesNotContain("agreement", Act(engine, $$"""[{"do": "tap", "target": "{{decline}}"}]"""));
            Assert.Single(adb.Sent);
        }
    }

    [Fact]
    public void RefusingCookiesOverTheAppIsNotACall()
    {
        var choice = Node("", 0, 400, 1080, 900, "android.widget.FrameLayout", extra: "", inside: Words("Cookies", 410) + Node("Reject all", 40, 500, 340, 600) + Node("Accept all", 360, 500, 700, 600) + Node("Manage", 720, 500, 1040, 600));
        foreach (var button in new[] { "Reject all", "Accept all", "Manage" })
        {
            var (engine, _, adb, _) = Start((_, _) => Over(Screen(Under), choice));
            Assert.DoesNotContain("agreement", Act(engine, $$"""[{"do": "tap", "target": "{{button}}"}]"""));
            Assert.Single(adb.Sent);
        }
    }

    [Fact]
    public void AnIconOverTheAppIsJudgedOnTheWordsBesideIt()
    {
        var (engine, _, adb, _) = Start((_, _) => Over(Screen(Under), Node("\uE163", 100, 600, 980, 800, "android.widget.FrameLayout", inside: Node("Send", 300, 650, 600, 750, "android.widget.TextView", extra: ""))));
        Look(engine);
        Assert.Contains("requiring the user's agreement", Act(engine, """[{"do": "tap", "target": "900,700"}]"""));
        Assert.Empty(adb.Sent);
    }

    [Theory]
    [InlineData("com.android.systemui:id/smart_reply_view", "com.android.systemui:id/any", true)]
    [InlineData("android:id/smart_reply_container", "", true)]
    [InlineData("", "", true)]
    [InlineData("com.android.systemui:id/smart_reply_view", "", false)]
    public void ASuggestedReplyIsAMessageSent(string container, string id, bool over)
    {
        var row = Of("com.android.systemui", Node("", 40, 150, 1040, 480, "android.widget.FrameLayout", "com.android.systemui:id/expandableNotificationRow", extra: "", inside:
            Words("Are you coming tonight?", 200) + Node("", 200, 320, 1000, 470, "android.view.ViewGroup", container, "", inside: Node("Yes", 220, 330, 500, 460, id: id))));
        var (engine, _, adb, _) = Start((_, _) => over ? Over(Screen(Under), row) : Screen(row));
        Assert.Contains("requiring the user's agreement: tap on \"Yes\"", Act(engine, """[{"do": "tap", "target": "Yes"}]"""));
        Assert.Empty(adb.Sent);
    }

    /// <summary>A page and a window over it that both draw their words.</summary>
    private static NativeScreen DrawnUnder(string window) => Over(Screen(Node("", 0, 0, 1080, 1920, "android.view.SurfaceView", extra: "clickable='true'")), window) with { Image = Picture() };
    public static TheoryData<string> DrawnWindows =>
    [
        Node("", 100, 600, 980, 1400, "android.widget.FrameLayout", extra: ""),
        Of("com.other.app", Node("", 100, 600, 980, 1400, "android.widget.FrameLayout", extra: "")),
        Node("", 100, 600, 980, 1400, "android.view.SurfaceView", App + ":id/surface"),
        Node("", 100, 600, 980, 1400, "android.widget.FrameLayout", extra: "", inside: Node("Close", 880, 620, 960, 700) + Node("", 100, 720, 980, 1400, "android.webkit.WebView", extra: "")),
        // The name of a button inside is not the name of what holds it.
        Node("", 100, 600, 980, 1400, "android.view.SurfaceView", App + ":id/surface", inside: Node("Close", 880, 620, 960, 700)),
        Node("", 100, 600, 980, 1400, "android.widget.FrameLayout", App + ":id/surface", inside: Node("", 880, 620, 960, 700, "android.widget.FrameLayout", inside: Node("Close", 890, 630, 950, 690, "android.widget.TextView", extra: ""))),
        // Nor is a character that shows nothing: invisible, place of an image, glyph of an icon font.
        Node("\u200B", 100, 600, 980, 1400, "android.widget.FrameLayout", App + ":id/surface"),
        Node("\uFFFC", 100, 600, 980, 1400, "android.widget.FrameLayout", App + ":id/surface"),
        Node("\uE163", 100, 600, 980, 1400, "android.widget.FrameLayout", App + ":id/surface"),
        // Smaller than what is a page elsewhere.
        Node("", 340, 900, 740, 1100, "android.widget.FrameLayout", extra: ""),
    ];
    [Theory, MemberData(nameof(DrawnWindows))]
    public void WordsOnlyDrawnInAWindowOverTheAppAreJudged(string window)
    {
        var (engine, _, adb, _) = Start((_, _) => DrawnUnder(window));
        engine.OcrReader = _ => [new("Pay now", 440, 970, 640, 1030)];
        Assert.Contains("OCR \"Pay now\"", Look(engine));
        // On a small window, a point is not brought back to the words: it is refused as unnamed.
        foreach (var target in new[] { "540,1000", "540,1060", "Pay now" })
            Assert.Matches("✗ tap: .*(?:drawn surface cannot be bound|No readable element under target)", Act(engine, $$"""[{"do": "tap", "target": "{{target}}"}]"""));
        Assert.Empty(adb.Sent);
    }

    [Theory, MemberData(nameof(DrawnWindows))]
    public void WhatHasNoNameInAWindowOverTheAppIsNeverPressed(string window)
    {
        // Words on the page behind: the image is not read, so nothing tells what the window draws.
        foreach (var page in new[] { Screen(Words("Wikipedia", 100)), Screen(Node("", 0, 0, 1080, 1920, "android.view.SurfaceView", extra: "clickable='true'")) })
        {
            var (engine, _, adb, _) = Start((_, _) => Over(page, window) with { Image = Picture() });
            engine.OcrReader = _ => [];
            var number = Regex.Match(Look(engine), @"\[(\d+)\] (?:SurfaceView|FrameLayout)[^\n]*#" + Regex.Escape(App) + ":id/surface").Groups[1].Value;
            Assert.Equal(window.Contains(":id/surface", StringComparison.Ordinal), number.Length > 0);
            foreach (var target in new[] { "540,1000", "540,1060" }.Concat(number.Length > 0 ? ["id:surface", $"[{number}]"] : Array.Empty<string>()))
                foreach (var gesture in new[] { "tap", "long_press", "double_tap", "swipe", "drag" })
                    Assert.Contains("No readable element under target", Act(engine, $$"""[{"do": "{{gesture}}", "target": "{{target}}", "to": "700,1000", "confirm": true}]"""));
            Assert.Empty(adb.Sent);
        }
    }

    [Fact]
    public void ATransparentWindowOverAGameLeavesItsWordsWithinReach()
    {
        var (engine, _, adb, _) = Start((_, _) => DrawnUnder(Node("", 0, 0, 1080, 1920, "android.widget.FrameLayout", extra: "")));
        engine.OcrReader = _ => [new("Level 1", 400, 900, 700, 1000)];
        Look(engine);
        Act(engine, """[{"do": "tap", "target": "Level 1"}]""");
        Assert.Equal("input tap 550 950", Assert.Single(adb.Sent));
    }

    [Fact]
    public void ANotificationDoesNotMakeAnUnreadableScreenReadable()
    {
        var blank = Over(Screen(Node("", 0, 0, 1080, 1920, "android.widget.FrameLayout", extra: "")), Banner("Lunch at noon", "Mark as read")) with { Image = Picture() };
        var (engine, _, _, _) = Start((_, _) => blank);
        engine.OcrReader = _ => throw new IOException("no language");
        var answer = engine.Execute("look", new JsonObject { ["show"] = "both" });
        Assert.Contains("Image not sent: UI tree unavailable", Text(answer));
        Assert.DoesNotContain(answer["content"]!.AsArray(), b => b!["type"]!.ToString() == "image");
        engine.OcrReader = _ => [new("482913", 400, 900, 700, 1000)];
        Assert.Contains("UI unreadable: code masking unavailable", Assert.ThrowsAny<Exception>(() => engine.Execute("capture", new JsonObject { ["confirm"] = true })).Message);
    }

    [Theory]
    [InlineData("showing-hint")]
    [InlineData("state")]
    [InlineData("drawn")]
    public void ACodeOverAPageThatNamesItOutsideItsTextIsHidden(string how)
    {
        var page = Screen(how switch
        {
            "showing-hint" => Node("Enter code", 40, 900, 1000, 1000, "android.widget.EditText", extra: "showing-hint='true'"),
            "state" => Node("", 40, 900, 1000, 1000, "android.widget.EditText", extra: "state='Enter code'"),
            _ => Node("", 0, 0, 1080, 1920, "android.view.SurfaceView", extra: "clickable='true'"),
        });
        foreach (var window in new[] { Banner("482913 pour votre achat de 49,90 € chez Amazon", "Mark as read"), Suggestions.Replace("Mia Scott", "482913", StringComparison.Ordinal) })
        {
            var (engine, _, _, _) = Start((_, _) => Over(page, window) with { Image = Picture() });
            engine.OcrReader = _ => how == "drawn" ? [Line("Enter the code", 910)] : [];
            foreach (var show in new[] { "auto", "both" })
            {
                var list = Text(engine.Execute("look", new JsonObject { ["show"] = show }));
                Assert.DoesNotContain("482913", list);
                Assert.Contains("[masked code]", list);
            }
        }
    }

    [Fact]
    public void ANotificationThatArrivesChangesNeitherTheAgreementNorTheNameNorTheWait()
    {
        var banner = false;
        var (engine, _, adb, _) = Start((inputs, _) => inputs > 0 ? Pressed : banner ? Over(Screen(Node("Send", 100, 1500, 500, 1600, id: "go")), Banner("Delivered", "Send")) : Screen(Node("Send", 100, 1500, 500, 1600, id: "go")));
        var token = Regex.Match(Act(engine, """[{"do": "tap", "target": "Send", "confirm": true}]"""), "accord=([a-f0-9]{48})").Groups[1].Value;
        banner = true;
        Assert.Contains("✗ wait", Act(engine, """[{"do": "wait", "text": "Delivered", "timeout": 0.1}]"""));
        Assert.Contains("✓ tap", Act(engine, $$"""[{"do": "tap", "target": "Send", "confirm": true, "accord": "{{token}}"}]"""));
        Assert.Equal("input tap 300 1550", Assert.Single(adb.Sent));
    }

    [Fact]
    public void ANotificationOverADrawnScreenDoesNotStandForItsWords()
    {
        var (engine, phone, _, _) = Start((_, _) => Over(Screen(Node("", 0, 0, 1080, 1920, "android.view.SurfaceView", extra: "clickable='true'")), Banner("Lunch at noon", "Reply")) with { Image = Picture() });
        engine.OcrReader = _ => [new("Level 1", 400, 900, 700, 1000)];
        var list = Look(engine);
        Assert.True(phone.ImageReads > 0);
        Assert.Contains("OCR \"Level 1\"", list);
        Assert.Contains("\"Lunch at noon\"", list);
        // The image shows the banner too: its words stay the banner's, never the game's.
        var (call, _, adb, _) = Start((_, _) => Over(Screen(Node("", 0, 0, 1080, 1920, "android.view.SurfaceView", extra: "clickable='true'")), Banner("Incoming video call", "Accept")) with { Image = Picture() });
        call.OcrReader = _ => [new("Incoming video call", 250, 200, 900, 260), new("Accept", 300, 370, 420, 420), new("Level 1", 400, 900, 700, 1000)];
        Assert.DoesNotContain("OCR \"Accept\"", Look(call));
        Assert.Contains("requiring the user's agreement: tap on \"Accept\" in com.android.systemui", Act(call, """[{"do": "tap", "target": "Accept"}]"""));
        Assert.Empty(adb.Sent);
    }
    private static byte[] Picture()
    {
        var picture = new PixelBuffer(1080, 1920);
        picture.FillRect(0, 0, 1080, 1920, 255, 255, 255);
        return ImageChain.EncodePng(picture);
    }

    /// <summary>What is blacked out at the middle of each line of the image sent.</summary>
    private static bool[] Blacked(NativeScreen screen, params OcrLine[] lines)
    {
        var (engine, _, _, _) = Start((_, _) => screen with { Image = Picture() });
        engine.OcrReader = _ => [.. lines];
        var image = engine.Execute("look", new JsonObject { ["show"] = "both" })["content"]!.AsArray().OfType<JsonObject>().Single(b => b["type"]!.ToString() == "image");
        var sent = NexusAndroid.Tests.Images.WebPTests.DecodeSent(Convert.FromBase64String(image["data"]!.ToString()));
        return [.. lines.Select(l => sent.Bgra[((l.Top + l.Bottom) / 2 * sent.Height / 1920 * sent.Width + (l.Left + l.Right) / 2 * sent.Width / 1080) * 4] == 0)];
    }
    private static string Words(string text, int top) => Node(text, 40, top, 1000, top + 60, "android.widget.TextView", extra: "");
    private static OcrLine Line(string text, int top) => new(text, 40, top, 900, top + 60);

    [Fact]
    public void TheImageHidesWhatTheListHides()
    {
        // Explained by its own form in the list: readable on the image too. Anything else that a code may be: black.
        Assert.Equal([false, true, true], Blacked(Screen(Words("Paid with card ending in 4532", 200), Words("56789", 400), Words("Your verification code is 482913", 600)),
            Line("Paid with card ending in 4532", 200), Line("56789", 400), Line("Your verification code is 482913", 600)));
        // Cut from its sentence, or not in the list: a line of the image frees nothing beside a word that names a code.
        Assert.Equal([true, true, false], Blacked(Screen(Words("The code of the door is 14h30", 200), Words("Hello", 600)),
            Line("door is 14h30", 200), Line("The code says 14h30", 300), Line("Hello", 600)));
        Assert.Equal([false, true], Blacked(Screen(Words("Hello", 600)), Line("The code of the door is", 200), Line("14h30", 400)));
        // The page asks for a code, the notification over it holds the number.
        var page = Screen(Words("Enter the code sent by SMS", 700), Node("", 40, 900, 1000, 1000, "android.widget.EditText"));
        Assert.Equal([true, false], Blacked(Over(page, Banner("482913 pour votre achat de 49,90 € chez Amazon", "Mark as read")), new OcrLine("482913 pour votre achat de 49,90 € chez Amazon", 250, 200, 900, 260), Line("Enter the code sent by SMS", 700)));
        // A reference that holds a year may be the code itself where the page signs in, by its words or by its title alone.
        Assert.Equal([false, true], Blacked(Screen(Words("Hello", 600)), Line("Two-factor authentication", 200), Line("ABC-2024-48291", 400)));
        Assert.Equal([false, false], Blacked(Screen(Words("Sign in", 200), Words("Invoice INV-2025-0042", 400)), Line("Sign in", 200), Line("Invoice INV-2025-0042", 400)));
        // Beside a "tracking code", only the long form is a reference; over the app, none is.
        Assert.Equal([false, false, true, true], Blacked(Screen(Words("Hello", 600)), Line("Tracking code", 200), Line("TT-POC-2025-BLPINE-042", 300), Line("INV-2025-0042", 400), Line("4829", 500)));
        Assert.Equal([true, false], Blacked(Over(Screen(Words("Sign in", 700)), Banner("AB-2024-4829", "Mark as read")), new OcrLine("AB-2024-4829", 250, 200, 900, 260), Line("Sign in", 700)));
        // The state of a field stands on the image as well.
        Assert.Equal([true], Blacked(Screen(Words("Enter the code", 200), Node("", 40, 900, 1000, 1000, "android.widget.EditText", extra: "state='482913'")), Line("4829l3", 910)));
    }

    [Theory]
    [InlineData("Two-factor authentication", "ABC-2024-48291", false)]
    [InlineData("Sign in", "Invoice INV-2025-0042", true)]
    [InlineData("Tracking code", "TT-POC-2025-BLPINE-042", true)]
    [InlineData("Tracking code", "INV-2025-0042", false)]
    [InlineData("Order code", "4829", false)]
    public void AReferenceReadOnTheImageIsHiddenWhereThePageSignsIn(string title, string text, bool readable)
    {
        var (engine, _, _, _) = Start((_, _) => Screen(Node("", 0, 0, 1080, 1920, "android.view.SurfaceView", extra: "clickable='true'")) with { Image = Picture() });
        engine.OcrReader = _ => [Line(title, 200), Line(text, 400)];
        var list = Text(engine.Execute("look", []));
        Assert.Contains(title, list);
        Assert.Equal(readable, list.Contains(text, StringComparison.Ordinal));
    }

    /// <summary>A browser in a window over the app.</summary>
    private static string Browser(string address) => Of("com.android.chrome", Node("", 100, 300, 900, 1500, "android.widget.FrameLayout", extra: "", inside:
        (address.Length > 0 ? Node(address, 150, 320, 800, 400, "android.widget.EditText", "com.android.chrome:id/url_bar") : "")
        + Node("", 100, 420, 900, 1500, "android.webkit.WebView", extra: "", inside: Node("Mes comptes", 200, 500, 800, 600) + Node("Valider", 200, 700, 800, 800) + Node("", 200, 900, 800, 1000))));

    [Theory]
    [InlineData("mabanque.bnpparibas/fr/connexion")]
    [InlineData("")]
    public void ABrowserOverTheAppKeepsTheRulesOfItsSite(string address)
    {
        var (engine, _, adb, _) = Start((_, _) => Over(Screen(Under), Browser(address)) with { Image = Picture() });
        engine.OcrReader = _ => [];
        Look(engine);
        Assert.Contains("on a protected site (bank, payment, tax, identity) are refused", Act(engine, """[{"do": "tap", "target": "Valider", "confirm": true}]"""));
        Assert.Contains("Protected site: reading and scrolling only without confirm=true", Act(engine, """[{"do": "tap", "target": "Mes comptes"}]"""));
        Assert.Contains("Unnamed icon on a protected site", Act(engine, """[{"do": "tap", "target": "500,950", "confirm": true}]"""));
        Assert.Empty(adb.Sent);
        // The app under it, and the browser's own bar, are no part of that site.
        Assert.DoesNotContain("rotected site", Act(engine, """[{"do": "tap", "target": "540,1700"}]"""));
        if (address.Length > 0)
            Assert.DoesNotContain("rotected site", Act(engine, """[{"do": "tap", "target": "500,350"}]"""));
        var refused = Assert.ThrowsAny<Exception>(() => engine.Execute("capture", new JsonObject()));
        Assert.Contains("com.android.chrome on a protected site", refused.Message);
    }

    [Fact]
    public void ABrowserOverTheAppOnAnOrdinarySiteStaysFree()
    {
        var (engine, _, adb, _) = Start((inputs, _) => inputs == 0 ? Over(Screen(Under), Browser("fr.wikipedia.org/wiki/Accueil")) : Pressed);
        Act(engine, """[{"do": "tap", "target": "Mes comptes"}]""");
        Assert.Equal("input tap 500 550", Assert.Single(adb.Sent));
    }

    [Theory]
    [InlineData("fr.wikipedia.org/wiki/Accueil", false)]
    [InlineData("mabanque.bnpparibas/fr/connexion", true)]
    public void ThePopupOfTheBrowserInFrontFollowsTheSiteOfItsPage(string address, bool refused)
    {
        static NativeScreen Chrome(NativeScreen screen) => screen with { State = Of("com.android.chrome", screen.State), Xml = Of("com.android.chrome", screen.Xml), Over = Of("com.android.chrome", screen.Over) };
        var page = Node("", 0, 0, 1080, 1920, "android.widget.FrameLayout", extra: "", inside: Node(address, 150, 100, 800, 200, "android.widget.EditText", App + ":id/url_bar") + Node("Article", 0, 250, 1080, 1900));
        var popup = Node("", 100, 400, 900, 1300, "android.widget.FrameLayout", extra: "", inside: Node("Julien Martin", 100, 420, 900, 520) + Node("", 100, 620, 900, 720));
        var (engine, _, adb, _) = Start((_, _) => Chrome(Over(Screen(page), popup)) with { Image = Picture() });
        engine.OcrReader = _ => [];
        Look(engine);
        foreach (var point in new[] { "400,470", "400,670" })
            Assert.Equal(refused, Act(engine, $$"""[{"do": "tap", "target": "{{point}}"}]""").Contains("rotected site", StringComparison.Ordinal));
        // The button without a name is refused on any site.
        Assert.Equal(refused ? 0 : 1, adb.Sent.Count());
        if (refused)
            Assert.Contains("on a protected site", Assert.ThrowsAny<Exception>(() => engine.Execute("capture", new JsonObject())).Message);
    }

    [Fact]
    public void AnUnnamedButtonOfAPopupTakesNoNameFromThePageBehind()
    {
        foreach (var behind in new[] { "", Node("See you at noon", 820, 450, 1000, 500, "android.widget.TextView", extra: "") })
        {
            static NativeScreen Chat(NativeScreen screen) => screen with { State = screen.State.Replace(App, "com.example.messenger", StringComparison.Ordinal), Xml = Of("com.example.messenger", screen.Xml), Over = Of("com.example.messenger", screen.Over) };
            var (engine, _, adb, _) = Start((_, _) => Chat(Over(Screen(Under + behind), Node("", 0, 400, 1080, 720, "android.widget.FrameLayout", extra: "", inside: Node("", 800, 420, 1080, 700, "android.widget.ImageView")))));
            Look(engine);
            Assert.Contains("No readable element under target", Act(engine, """[{"do": "tap", "target": "940,560"}]"""));
            Assert.Empty(adb.Sent);
        }
    }

    [Fact]
    public void AWindowOverThePageIsJudgedOnItsOwnWordsOnly()
    {
        static string Asks(string title) => Node("", 0, 400, 1080, 720, "android.widget.FrameLayout", extra: "", inside: Words(title, 410) + Node("Valider", 100, 500, 500, 600));
        var (calm, _, sent, _) = Start((inputs, _) => inputs == 0 ? Over(Screen(Words("Checkout", 100), Words("Total 49,90 €", 200)), Asks("Filtres")) : Pressed);
        Assert.Contains("✓ tap", Act(calm, """[{"do": "tap", "target": "Valider"}]"""));
        Assert.Single(sent.Sent);
        var (engine, _, adb, _) = Start((_, _) => Over(Screen(Words("Filtres", 100)), Asks("Checkout, total 49,90 €")));
        Assert.Contains("requiring the user's agreement", Act(engine, """[{"do": "tap", "target": "Valider"}]"""));
        Assert.Empty(adb.Sent);
    }

    [Fact]
    public void AnAgreementGivenOnAPopupHoldsForThePageBehindIt()
    {
        var to = "Alice";
        var (engine, _, adb, _) = Start((_, _) => Over(Screen(Words(to, 100)), Node("", 0, 400, 1080, 720, "android.widget.FrameLayout", extra: "", inside: Node("Send", 100, 500, 500, 600))));
        var asked = Act(engine, """[{"do": "tap", "target": "Send", "confirm": true}]""");
        Assert.Contains("\"Alice\"", asked);
        var token = Regex.Match(asked, "accord=([a-f0-9]{48})").Groups[1].Value;
        to = "Bob";
        Assert.Contains("requiring the user's agreement", Act(engine, $$"""[{"do": "tap", "target": "Send", "confirm": true, "accord": "{{token}}"}]"""));
        Assert.Empty(adb.Sent);
    }

    [Fact]
    public void TheEffectOfAPressOnANotificationIsReadInItsOwnWindow()
    {
        var chat = Node("New chat", 100, 1500, 500, 1600);
        var (engine, _, adb, _) = Start((inputs, _) => inputs == 0 ? Over(Screen(chat), Banner("Lunch at noon", "Mark as read")) : inputs == 1 ? Screen(chat) : Pressed);
        Assert.Matches("(?s)✓ tap.*✓ tap", Act(engine, """[{"do": "tap", "target": "Mark as read"}, {"do": "tap", "target": "New chat"}]"""));
        Assert.Equal(2, adb.Sent.Count());
        // The page that moves by itself under it, or another notification, proves nothing.
        var (still, _, _, _) = Start((inputs, _) => Over(Screen(Words("Step " + inputs, 900)), [Banner("Lunch at noon", "Mark as read"), .. inputs > 0 ? [Banner("Delivered", "Reply")] : Array.Empty<string>()]));
        Assert.Contains("~ tap sent, effect unverified", Act(still, """[{"do": "tap", "target": "Mark as read"}]"""));
    }

    [Fact]
    public void TypingWithoutATargetGoesToTheActiveWindow()
    {
        static string Entry(string text) => Node(text, 0, 200, 1080, 300, "android.widget.EditText", App + ":id/entry", "focused='true' clickable='true'");
        static string Bubble() => Of("com.other.bubble", Node("", 0, 900, 1080, 1200, "android.widget.EditText", "com.other.bubble:id/entry", "focused='true' clickable='true'"));
        var (engine, _, _, _) = Start((inputs, _) => Over(Screen(Entry(inputs == 0 ? "" : "hello")), Bubble()));
        Assert.Contains("✓ type", Act(engine, """[{"do": "type", "text": "hello"}]"""));
        var (none, _, adb, _) = Start((_, _) => Over(Screen(Under), Bubble()));
        Assert.Contains("No editable field has the focus", Act(none, """[{"do": "type", "text": "hello"}]"""));
        var (two, _, _, _) = Start((_, _) => Screen(Entry(""), Entry("")));
        Assert.Contains("Several fields say they have the focus", Act(two, """[{"do": "type", "text": "hello"}]"""));
        Assert.Empty(adb.Sent);
    }

    [Fact]
    public void ATargetMadeOfASymbolNamesThatSymbolOnly()
    {
        var (engine, _, adb, _) = Start((inputs, _) => inputs == 0 ? Screen(Node("+", 0, 100, 100, 200), Node("×", 200, 100, 300, 200), Node("📷", 400, 100, 500, 200), Node("", 0, 300, 1080, 1700, "android.view.View")) : Pressed);
        Assert.Contains("no element shows exactly this symbol", Act(engine, """[{"do": "tap", "target": "÷"}]"""));
        Assert.Contains("Empty target", Act(engine, """[{"do": "tap", "target": " "}]"""));
        Assert.Empty(adb.Sent);
        Assert.Contains("✓ tap", Act(engine, """[{"do": "tap", "target": "×"}]"""));
        Assert.Equal("input tap 250 150", Assert.Single(adb.Sent));
    }

    /// <summary>The bar of Android's file picker: "COPY" and, drawn over it, the layer that widens it.</summary>
    private static string Picker(string layer, string frame = "[292,1711][1054,1837]", string more = "") =>
        $"<node class='android.widget.FrameLayout' package='{App}' bounds='{frame}' enabled='true' drawing-order='2'>{layer}<node class='android.widget.Button' package='{App}' text='COPY' resource-id='android:id/button1' bounds='[303,1711][534,1837]' clickable='true' enabled='true' drawing-order='1'/>{more}</node>";
    private static string Layer(string id = "pick_button_overlay", string text = "", string bounds = "[292,1711][1054,1837]", string extra = "clickable='true'", string cls = "android.widget.FrameLayout", string inside = "") =>
        $"<node class='{cls}' package='{App}' text='{text}' resource-id='{App}:id/{id}' bounds='{bounds}' enabled='true' drawing-order='2' {extra}>{inside}</node>";

    [Fact]
    public void ALayerOfTheButtonItselfDoesNotCoverIt()
    {
        foreach (var layer in new[] { Layer(), Layer(text: "COPY", extra: "", cls: "android.widget.TextView") })
        {
            var (engine, _, adb, _) = Start((inputs, _) => inputs == 0 ? Screen(Page, Picker(layer)) : Pressed);
            Assert.Contains("✓ tap", Act(engine, """[{"do": "tap", "target": "id:button1"}]"""));
            Assert.Equal("input tap 418 1774", Assert.Single(adb.Sent));
        }
    }

    public static TheoryData<string> Covers =>
    [
        Picker(Layer(text: "Pay")),
        Picker(Layer(text: "Send", extra: "", cls: "android.widget.TextView")),
        Picker(Layer("label", "Pay now", extra: "", cls: "android.widget.TextView")),
        Picker(Layer("label", "Copy here", extra: "", cls: "android.widget.TextView")),
        Picker(Layer(cls: "android.view.View").Replace(App + ":id/pick_button_overlay", "", StringComparison.Ordinal)),
        Picker(Layer("layer")),
        .. new[] { "loading", "purchase", "order", "call", "publish", "transfer", "delete", "ad" }.Select(word => Picker(Layer(word + "_button_overlay"))),
        Picker(Layer(extra: "clickable='true' state='Pay now'")),
        Picker(Layer(text: "Pay now", extra: "clickable='true' showing-hint='true'")),
        Picker(Layer("touch_outside")),
        Picker(Layer(inside: Node("Pay", 303, 1711, 534, 1837))),
        Picker(Layer(extra: "clickable='true' scrollable='true'")),
        Picker(Layer(extra: "", cls: "android.widget.SeekBar", text: "Slide")),
        Picker(Layer(bounds: "[292,1711][700,1837]")),
        Picker(Layer(bounds: "[292,900][1054,1837]"), "[292,900][1054,1837]"),
        Picker(Layer(), more: Node("Other", 700, 1711, 1000, 1837)),
        Picker("<node class='android.view.View' package='" + App + "' bounds='[292,1711][540,1837]'/>", more: "") + Layer(),
    ];
    [Theory, MemberData(nameof(Covers))]
    public void ARealCoverStaysACover(string nodes)
    {
        var (engine, _, adb, _) = Start((_, _) => Screen(Page, nodes));
        Assert.Contains("Target is covered by another element", Act(engine, """[{"do": "tap", "target": "COPY"}]"""));
        Assert.Empty(adb.Sent);
    }

    [Fact]
    public void TwoElementsAlikeAtOnePlaceAreOneTarget()
    {
        static string More(int left, string extra = "clickable='true'") => Node("", left, 100, left + 100, 200, "android.widget.ImageView", extra: extra, desc: "More options");
        string Act2(string second, out int sent)
        {
            var (engine, _, adb, _) = Start((inputs, _) => inputs == 0 ? Screen(Node("", 0, 90, 1080, 210, "android.view.ViewGroup", extra: "", inside: More(900)), Node("", 0, 90, 1080, 210, "android.widget.FrameLayout", extra: "", inside: second)) : Pressed);
            var report = Act(engine, """[{"do": "tap", "target": "More options"}]""");
            sent = adb.Sent.Count();
            return report;
        }
        Assert.Contains("✓ tap", Act2(More(900), out var pressed));
        Assert.Equal(1, pressed);
        // Elsewhere, or not in the same state: two different things.
        Assert.Contains("Ambiguous target", Act2(More(600), out pressed));
        Assert.Contains("Ambiguous target", Act2(More(900, "clickable='true' selected='true'"), out var none));
        Assert.Equal(0, pressed + none);
    }

    [Fact]
    public void AScreenWithoutAWindowSaysToLookAgain()
    {
        var reads = 0;
        var gone = Screen() with { Error = "ERROR: null root node returned by UiTestAutomationBridge." };
        var (engine, _, _, _) = Start((_, _) => gone);
        var said = Look(engine);
        Assert.Contains("No window can be read at this moment", said);
        Assert.DoesNotContain("null root", said);
        var (late, _, _, _) = Start((_, _) => ++reads < 4 ? gone : Screen(Open));
        Assert.Contains("\"Open\"", Look(late));
    }
}
