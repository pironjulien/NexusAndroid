using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NexusAndroid.Tests.Advanced;
using NexusAndroid.Tests.Engine;

namespace NexusAndroid.Tests.Answers;

/// <summary>What the tools answer once something was sent, or when it does not all fit: a result that survives an
/// unreadable screen, a change read back, apps found by the name under their icon, cuts that are announced.</summary>
public sealed class ToolAnswerTests
{
    private const string App = "com.example.sms";
    private const string Field = "<node text='draft text' package='com.example.sms' resource-id='compose' class='android.widget.EditText' bounds='[0,0][200,100]' editable='true' enabled='true'/>";
    private static string SendButton(string id = "com.example.sms:id/send", string left = "200", string text = "Envoyer") => $"<node text='{text}' package='{App}' resource-id='{id}' class='android.widget.Button' bounds='[{left},0][{int.Parse(left, CultureInfo.InvariantCulture) + 100},100]' clickable='true' enabled='true'/>";

    private sealed class Phone : IAndroidQuery
    {
        public string Front = App, Xml = $"<hierarchy>{Field}{SendButton()}</hierarchy>";
        public bool Locked, ImageRefused, Lost;
        public int AppReads;
        public List<(string Package, string Label, bool Launcher)> Installed = [];
        public Dictionary<string, List<Dictionary<string, string>>> Rows = [];
        public NativeScreen Screen(bool image)
        {
            if (Lost)
                throw new IOException("Phone helper closed the link without answering");
            if (image && ImageRefused)
                throw new IOException("Screen changed during screenshot; image not returned because redaction bounds could be stale");
            return new($"mCurrentFocus=Window{{x u0 {Front}/.Main}}\nmWakefulness=Awake\nisKeyguardShowing={(Locked ? "true" : "false")}", Xml, 1080, 1920, null);
        }
        public List<Dictionary<string, string>> Query(string uri, string projection = "", string where = "", string sort = "") => Rows.GetValueOrDefault(uri) ?? [];
        public List<Dictionary<string, string>> Apps()
        {
            AppReads++;
            return Installed.Select(a => new Dictionary<string, string> { ["package"] = a.Package, ["label"] = a.Label, ["launcher"] = a.Launcher ? "1" : "0" }).ToList();
        }
    }

    private sealed class Adb(Func<string, string?> answer) : AdbClient("fixture-adb.exe", ConnectionFixtureState.New())
    {
        public readonly List<string> Commands = [];
        public int Port;
        public byte[]? Attachment;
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
            Commands.Add(plain);
            return answer(plain) ?? "";
        }
        public override (string Stdout, string Stderr) RunAdb(string arguments, int timeoutMs = 15000)
        {
            Commands.Add(arguments);
            return (arguments.StartsWith("forward tcp:0", StringComparison.Ordinal) ? Port.ToString(CultureInfo.InvariantCulture) : "", "");
        }
        public override byte[] ExecOut(string command, int timeoutMs = 15000) => Attachment ?? throw new IOException("no attachment");
    }

    private static NativeEngine Engine(Adb adb, Phone phone) => new(adb, phone, Path.Join(TestPaths.Root, "answers-" + Guid.NewGuid().ToString("N")), () => throw new InvalidOperationException("no control in these fixtures"));
    private static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();
    private static string Text(JsonObject result) => string.Join('\n', result["content"]!.AsArray().OfType<JsonObject>().Select(c => c["text"]?.ToString() ?? ""));
    private static string? Launchable(string command) =>
        command.Contains("resolve-activity", StringComparison.Ordinal) || command.Contains("query-activities", StringComparison.Ordinal) ? App + "/.Main"
        : command == "pm list packages" ? "package:" + App
        : command.Contains("get-role-holders", StringComparison.Ordinal) ? App
        : command.StartsWith("am start", StringComparison.Ordinal) ? "Status: ok" : null;

    /// <summary>The tool's own method with a journal call in progress, as Execute runs it: what it marked unverified.</summary>
    private static (JsonObject Result, bool Unverified) Journaled(NativeEngine engine, Adb adb, string method, params object?[] arguments)
    {
        adb.PickDevice();
        var call = new NativeJournal.Call();
        var previous = NativeJournal.Current.Value;
        NativeJournal.Current.Value = call;
        try
        {
            return ((JsonObject)typeof(NativeEngine).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(engine, arguments)!, call.Unverified);
        }
        finally { NativeJournal.Current.Value = previous; }
    }

    // ------------------------------------------------------------------ launch and draft: the result survives

    [Fact]
    public void LaunchKeepsItsResultWhenOnlyTheImageIsRefused()
    {
        var body = Text(Engine(new Adb(Launchable), new Phone { ImageRefused = true }).Execute("launch", Obj($$"""{"app": "{{App}}", "then": "both"}""")));
        Assert.Contains("Opened: " + App, body);
        Assert.Contains("Envoyer", body);
        Assert.Contains("element list only: Screen changed during screenshot", body);
    }

    [Fact]
    public void LaunchKeepsItsResultWhenTheScreenCannotBeReadAfterwards()
    {
        var phone = new Phone();
        var adb = new Adb(command =>
        {
            phone.Lost |= command.StartsWith("am start", StringComparison.Ordinal);
            return Launchable(command);
        });
        var (result, unverified) = Journaled(Engine(adb, phone), adb, "Launch", Obj($$"""{"app": "{{App}}"}"""), null);
        Assert.Contains("Intent sent", Text(result));
        Assert.Contains("Screen not read afterwards", Text(result));
        Assert.True(unverified);
    }

    [Fact]
    public void DraftKeepsItsAgreementWhenOnlyTheImageIsRefused()
    {
        var body = Text(Engine(new Adb(Launchable), new Phone { ImageRefused = true }).Execute("draft", Obj("""{"to": "36179", "text": "draft text"}""")));
        Assert.Contains("exact text read back", body);
        Assert.Matches("accord=[a-f0-9]{48}", body);
        Assert.Contains("element list only", body);
    }

    [Theory]
    [InlineData(App, false)]
    [InlineData("com.example.other", true)]
    public void LaunchMarksAnArrivalNotReadBack(string front, bool expected)
    {
        var adb = new Adb(Launchable);
        Assert.Equal(expected, Journaled(Engine(adb, new Phone { Front = front }), adb, "Launch", Obj($$"""{"app": "{{App}}", "then": "none"}"""), null).Unverified);
    }

    /// <summary>Behind a lock screen that asks for the code, `am start -W` waits for a window that is never drawn: the
    /// intent leaves without -W and nothing waits after it.</summary>
    [Fact]
    public void LaunchOnAPhoneThatNeedsItsCodeAnswersAtOnce()
    {
        var phone = new Phone { Locked = true };
        var adb = new Adb(command => command == "dumpsys trust" ? "(current): deviceLocked=1" : Launchable(command));
        var (result, unverified) = Journaled(Engine(adb, phone), adb, "Launch", Obj($$"""{"app": "{{App}}"}"""), null);
        Assert.Contains("code required", Text(result));
        Assert.Contains("Intent sent", Text(result));
        Assert.True(unverified);
        Assert.DoesNotContain("-W", Assert.Single(adb.Commands, c => c.StartsWith("am start", StringComparison.Ordinal)));
        Assert.Null(result["structuredContent"]);
    }

    // ------------------------------------------------------------------ draft: the exact step that sends it

    private static JsonObject SendStep(string xml)
    {
        var body = Text(Engine(new Adb(Launchable), new Phone { Xml = xml }).Execute("draft", Obj("""{"to": "36179", "text": "draft text"}""")));
        var step = Obj(Regex.Match(body, @"act\(steps=\[(\{.*?\})\]\)").Groups[1].Value);
        Assert.Equal("tap", step["do"]!.ToString());
        Assert.True(step["confirm"]!.GetValue<bool>());
        Assert.Contains("accord=" + step["accord"], body);
        return step;
    }

    [Fact]
    public void DraftGivesTheStepToSendWithTheIdOfTheButton() =>
        Assert.Equal("id:com.example.sms:id/send", SendStep($"<hierarchy>{Field}{SendButton()}</hierarchy>")["target"]!.ToString());

    [Fact]
    public void DraftNamesTheButtonByItsWordsWhenItsIdIsShared() =>
        Assert.Equal("Envoyer", SendStep($"<hierarchy>{Field}{SendButton()}{SendButton(left: "400", text: "Émoji")}</hierarchy>")["target"]!.ToString());

    private const string Written = "<node text='draft text' package='com.example.sms' resource-id='compose_message_text' class='android.widget.EditText' bounds='[100,1800][700,2000]' clickable='true' editable='true' enabled='true'/>";
    private static string Bubble(string text, int top, bool clickable) => $"<node text='{text}' package='{App}' resource-id='message_text' class='android.widget.TextView' bounds='[50,{top}][800,{top + 100}]' clickable='{(clickable ? "true" : "false")}' enabled='true'/>";

    /// <summary>Fold, 2026-12-31, Google Messages: a message of the conversation that said "envoyer" was given as the button
    /// that sends the draft, instead of Compose:Draft:Send, whose name is on the picture it holds.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DraftNeverTakesAMessageOfTheConversationForTheSendButton(bool clickable)
    {
        const string send = $"<node text='' package='{App}' resource-id='Compose:Draft:Send' class='android.view.View' bounds='[900,1850][1060,1990]' clickable='true' enabled='true'><node text='' content-desc='Envoyer un message' package='{App}' class='android.view.View' bounds='[930,1880][1030,1960]' enabled='true'/></node>";
        Assert.Equal("id:Compose:Draft:Send", SendStep($"<hierarchy>{Bubble("Envoyer", 300, clickable)}{Bubble("Tu peux m’envoyer la photo ?", 500, clickable)}{Written}{send}</hierarchy>")["target"]!.ToString());
    }

    [Fact]
    public void DraftFindsASendButtonWithoutAnIdUnderTheMessages()
    {
        const string send = $"<node text='' content-desc='Envoyer le SMS' package='{App}' class='android.widget.ImageButton' bounds='[900,1850][1060,1990]' clickable='true' enabled='true'/>";
        Assert.Equal("desc:Envoyer le SMS", SendStep($"<hierarchy>{Bubble("Envoyer", 300, true)}{Written}{send}</hierarchy>")["target"]!.ToString());
    }

    [Fact]
    public void DraftGivesNoStepWhenOnlyAMessageSaysSend()
    {
        var body = Text(Engine(new Adb(Launchable), new Phone { Xml = $"<hierarchy>{Bubble("Envoyer", 300, true)}{Written}</hierarchy>" }).Execute("draft", Obj("""{"to": "36179", "text": "draft text"}""")));
        Assert.Contains("exact text read back", body);
        Assert.DoesNotContain("accord=", body);
    }

    // ------------------------------------------------------------------ apps by name

    private static Phone Apps() => new()
    {
        Installed =
        [
            ("com.lgeha.nuts", "LG ThinQ", true), ("com.google.android.apps.photos", "Photos", true), ("com.example.photoshop", "Photos Pro", true),
            ("com.sec.android.daemonapp", "Météo", true), ("com.example.clock.one", "Horloge", true), ("com.example.clock.two", "Horloge", true),
            ("com.example.fitbridge", "Fit Bridge", false), ("com.example.fit", "Fit Coach", true),
        ],
    };
    private static string? Packages(string command) => command == "pm list packages" ? "package:com.lgeha.nuts\npackage:com.example.service" : command.StartsWith("sh -c dumpsys package", StringComparison.Ordinal) ? "versionName=1" : null;
    private static string Info(Phone phone, string name) => Text(Engine(new Adb(Packages), phone).Execute("apps", new JsonObject { ["action"] = "info", ["app"] = name }));

    [Theory]
    [InlineData("thinq", "com.lgeha.nuts")]
    [InlineData("com.lgeha.nuts", "com.lgeha.nuts")]
    [InlineData("photos", "com.google.android.apps.photos")] // the exact label wins over "Photos Pro"
    [InlineData("METEO", "com.sec.android.daemonapp")]
    [InlineData("daemonapp", "com.sec.android.daemonapp")]
    [InlineData("example.service", "com.example.service")] // no label at all: the package list, read before "not found"
    public void AppsAreFoundByTheNameUnderTheirIconOrTheirPackage(string name, string package) => Assert.StartsWith(package + "\n", Info(Apps(), name));

    [Fact]
    public void AnAmbiguousAppNameListsNamesAndPackages()
    {
        var error = Assert.Throws<ArgumentException>(() => Info(Apps(), "horloge"));
        Assert.Contains("App name ambiguous: Horloge (com.example.clock.one), Horloge (com.example.clock.two)", error.Message);
    }

    [Fact]
    public void AMissingAppGivesTheClosestOnesAfterOneFreshRead()
    {
        var phone = Apps();
        var error = Assert.Throws<ArgumentException>(() => Info(phone, "photomaton"));
        Assert.Contains("App not found: photomaton. Closest: Photos (com.google.android.apps.photos), Photos Pro (com.example.photoshop)", error.Message);
        Assert.Contains("apps(action=\"list\")", error.Message);
        Assert.Equal(2, phone.AppReads);
    }

    [Fact]
    public void AnAppJustInstalledIsFoundAndTheListIsReadOnceOtherwise()
    {
        var phone = Apps();
        var engine = Engine(new Adb(Packages), phone);
        engine.Execute("apps", Obj("""{"action": "info", "app": "thinq"}"""));
        engine.Execute("apps", Obj("""{"action": "info", "app": "meteo"}"""));
        Assert.Equal(1, phone.AppReads);
        phone.Installed.Add(("com.new.app", "Nouveauté", true));
        Assert.StartsWith("com.new.app\n", Text(engine.Execute("apps", Obj("""{"action": "info", "app": "nouveaute"}"""))));
        Assert.Equal(2, phone.AppReads);
    }

    [Fact]
    public void LaunchingByNamePrefersTheAppWithAnIcon()
    {
        var adb = new Adb(command => command.Contains("resolve-activity", StringComparison.Ordinal) || command.Contains("query-activities", StringComparison.Ordinal) ? "com.example.fit/.Main" : null);
        var body = Text(Engine(adb, new Phone { Front = "com.example.fit", Installed = Apps().Installed }).Execute("launch", Obj("""{"app": "fit", "then": "none"}""")));
        Assert.Contains("Opened: com.example.fit (", body);
        Assert.Contains("ambiguous", Assert.Throws<ArgumentException>(() => Info(Apps(), "fit")).Message);
    }

    [Fact]
    public void TwoAppsOfTheSameNameAreOpenedAtTheUsualOneButNeverClearedByGuess()
    {
        const string Usual = "com.google.android.apps.messaging";
        Phone Both() => new() { Front = Usual, Installed = [(Usual, "Messages", true), ("com.samsung.android.messaging", "Messages", true)] };
        var opening = new Adb(command => command.Contains("resolve-activity", StringComparison.Ordinal) || command.Contains("query-activities", StringComparison.Ordinal) ? Usual + "/.Main" : null);
        Assert.Contains("Opened: " + Usual, Text(Engine(opening, Both()).Execute("launch", Obj("""{"app": "Messages", "then": "none"}"""))));
        Assert.Contains("ambiguous", Assert.Throws<ArgumentException>(() => Engine(new Adb(Packages), Both()).Execute("apps", Obj("""{"action": "clear", "app": "Messages", "confirm": true}"""))).Message);
    }

    [Fact]
    public void AppsListShowsIconsThenEverythingAQueryNames()
    {
        var engine = Engine(new Adb(Packages), Apps());
        var all = Text(engine.Execute("apps", Obj("""{"action": "list"}""")));
        Assert.Contains("LG ThinQ · com.lgeha.nuts", all);
        Assert.Contains("plus 2 without an icon", all);
        Assert.DoesNotContain("fitbridge", all);
        var some = Text(engine.Execute("apps", Obj("""{"action": "list", "query": "fit"}""")));
        Assert.Contains("Fit Bridge · com.example.fitbridge (no icon)", some);
        Assert.Contains("Fit Coach · com.example.fit", some);
        Assert.DoesNotContain("thinq", some, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("com.example.service", Text(Engine(new Adb(Packages), new Phone()).Execute("apps", Obj("""{"action": "list"}"""))));
    }

    [Fact]
    public void AProtectedAppFoundByNameKeepsItsRules()
    {
        var phone = new Phone { Installed = [("com.revolut.revolut", "Revolut", true)] };
        Assert.Contains("Protected app", Assert.Throws<InvalidOperationException>(() => Engine(new Adb(_ => null), phone).Execute("apps", Obj("""{"action": "stop", "app": "revolut"}"""))).Message);
    }

    // ------------------------------------------------------------------ web

    private const string Listening = "0000000000000000: 00000002 00000000 00010000 0001 01 4242 @chrome_devtools_remote\n";
    private static Adb WebAdb(int port, string unix = Listening) => new(command => command == "cat /proc/net/unix" ? unix : null) { Port = port };

    [Fact]
    public void OnlyListeningSocketsAreAskedAndEachOnce()
    {
        const string connection = "0000000000000000: 00000003 00000000 00000000 0001 03 4243 @webview_devtools_remote_77\n";
        Assert.Equal([("chrome_devtools_remote", ""), ("webview_devtools_remote_12", "12")], NativeEngine.DevToolsSockets("Num RefCount Protocol Flags Type St Inode Path\n" + Listening.Replace("chrome_devtools_remote", "webview_devtools_remote_12") + connection + connection + Listening + Listening));
    }

    [Fact]
    public void WebReadsTheAppInFrontAndOtherwiseListsThePages()
    {
        using var page = new DevToolsFixture("https://example.org/article", "https://example.org/article", "Ligne une\nLigne deux");
        var other = Text(Engine(WebAdb(page.Port), new Phone { Front = "com.example.reader" }).Execute("web", new()));
        Assert.Contains("com.example.reader) has no page", other);
        Assert.Contains("[1] com.android.chrome · Fixture article · https://example.org/article", other);
        Assert.Equal(0, page.Evaluations);
        var chrome = Engine(WebAdb(page.Port), new Phone { Front = "com.android.chrome" });
        Assert.StartsWith("""{"app":"com.android.chrome","title":"Fixture article","url":"https://example.org/article","text":"Ligne une""", Text(chrome.Execute("web", new())));
        Assert.Equal("com.android.chrome · Fixture article\nhttps://example.org/article\nLigne deux", Text(chrome.Execute("web", Obj("""{"query": "DEUX"}"""))));
        Assert.EndsWith("(no line matches the query)", Text(chrome.Execute("web", Obj("""{"query": "trois"}"""))));
    }

    [Fact]
    public void APageThatDoesNotAnswerSaysSoAndWhatToDo()
    {
        using var page = new DevToolsFixture("https://example.org/article", "https://example.org/article", "Ligne une") { Frozen = true };
        var chrome = Engine(WebAdb(page.Port), new Phone { Front = "com.android.chrome" });
        chrome.PageAnswer = TimeSpan.FromSeconds(1);
        Assert.Contains("did not answer in 1 s (Android may have frozen this tab): bring it to the front", Assert.Throws<TimeoutException>(() => chrome.Execute("web", new())).Message);
    }

    [Fact]
    public void ALongPageIsCutAndSaysSo()
    {
        using var page = new DevToolsFixture("https://example.org/article", "https://example.org/article", string.Concat(Enumerable.Repeat("une ligne \"citée\"\n", 9000)));
        var chrome = Engine(WebAdb(page.Port), new Phone { Front = "com.android.chrome" });
        var all = Text(chrome.Execute("web", new()));
        Assert.True(all.Length < 50000, "length " + all.Length);
        Assert.Matches(@"""cut"":""first \d+ of 162000 characters", all);
        var lines = Text(chrome.Execute("web", Obj("""{"query": "ligne"}""")));
        Assert.True(lines.Length < 50000, "length " + lines.Length);
        Assert.Matches(@"… \d+ of \d+ characters of matching lines shown", lines);
    }

    // ------------------------------------------------------------------ files, messages, notifications

    [Fact]
    public void ALongFolderSaysHowManyEntriesAreLeftOut()
    {
        string Listing(int count) => "total 8\n" + string.Concat(Enumerable.Range(0, count).Select(i => $"-rw-rw---- 1 u0_a1 media_rw 100 2026-10-08 18:57 file{i}.txt\n"));
        Assert.EndsWith("\n… 100 of 130 entries shown, the most recent ones", NativeEngine.FilesListing(Listing(130)));
        Assert.DoesNotContain("…", NativeEngine.FilesListing(Listing(100)));
    }

    private static Phone Conversation(int messages, int length) => new()
    {
        Rows = new()
        {
            ["content://mms-sms/canonical-addresses"] = [new() { ["_id"] = "1", ["address"] = "+33612345678" }],
            ["content://mms-sms/conversations?simple=true"] = Enumerable.Range(0, Math.Max(messages, 1)).Select(i => new Dictionary<string, string> { ["_id"] = (7 + i).ToString(CultureInfo.InvariantCulture), ["date"] = (900000 - i).ToString(CultureInfo.InvariantCulture), ["snippet"] = new string('s', 100), ["recipient_ids"] = "1", ["message_count"] = "2", ["read"] = "1" }).ToList(),
            ["content://sms"] = Enumerable.Range(0, messages).Select(i => new Dictionary<string, string> { ["_id"] = i.ToString(CultureInfo.InvariantCulture), ["thread_id"] = "7", ["date"] = (10000 + i).ToString(CultureInfo.InvariantCulture), ["type"] = "1", ["read"] = "1", ["body"] = new string('m', length) }).ToList(),
        },
    };

    [Theory]
    [InlineData("""{"limit": 500}""", 500, 10)]
    [InlineData("""{"conversation": 7, "limit": 500}""", 500, 400)]
    [InlineData("""{"conversation": 7, "limit": 1}""", 1, 90000)]
    public void MessagesStayUnderFiftyThousandCharacters(string args, int messages, int length)
    {
        var body = Text(Engine(new Adb(_ => null), Conversation(messages, length)).Execute("messages", Obj(args)));
        Assert.InRange(body.Length, 30000, 49999);
        Assert.Contains("older", body);
        Assert.Equal(length > 50000, body.Contains("[message cut]", StringComparison.Ordinal));
    }

    [Fact]
    public void NotificationsStayUnderFiftyThousandCharactersAndCountTheRest()
    {
        var dump = "  Notification List:" + string.Concat(Enumerable.Range(0, 210).Select(i => $"\n    NotificationRecord(pkg=com.example.a{i} id=1 flags=0 when={1000000000000 + i})\n      extras={{\n        android.title=String (title)\n        android.text=String ({new string('n', 500)})\n      }}\n"));
        var engine = Engine(new Adb(command => command.StartsWith("dumpsys notification", StringComparison.Ordinal) ? dump : null), new Phone());
        var body = Text(engine.Execute("notifications", Obj("""{"limit": 200}""")));
        Assert.InRange(body.Length, 30000, 49999);
        Assert.Contains("older notifications not shown (answer full)", body);
        Assert.Contains("… 200 older notifications not shown (limit, at most 200)", Text(engine.Execute("notifications", Obj("""{"limit": 10}"""))));
    }

    // ------------------------------------------------------------------ message images

    private static (JsonObject Result, PixelBuffer Sent) Photo(Func<byte[], List<OcrLine>> ocr)
    {
        var picture = new PixelBuffer(200, 100);
        picture.FillRect(0, 0, 200, 100, 255, 255, 255);
        var phone = Conversation(0, 0);
        phone.Rows["content://mms"] = [new() { ["_id"] = "2", ["thread_id"] = "7", ["date"] = "2", ["msg_box"] = "1" }];
        phone.Rows["content://mms/part"] = [new() { ["_id"] = "21", ["mid"] = "2", ["ct"] = "image/png" }];
        var engine = Engine(new Adb(_ => null) { Attachment = ImageChain.EncodePng(picture) }, phone);
        engine.OcrReader = ocr;
        var result = engine.Execute("messages", Obj("""{"conversation": 7}"""));
        var image = result["content"]!.AsArray().OfType<JsonObject>().Single(b => b["type"]!.ToString() == "image");
        return (result, NexusAndroid.Tests.Images.WebPTests.DecodeSent(Convert.FromBase64String(image["data"]!.ToString())));
    }

    [Fact]
    public void ACardDrawnOnAMessagePhotoIsBlackedOut()
    {
        var (result, sent) = Photo(_ => [new("4111 1111 1111 1111", 20, 20, 120, 40), new("Bonjour", 20, 60, 120, 80)]);
        Assert.Equal(0, sent.Bgra[(30 * sent.Width + 60) * 4]);
        Assert.Equal(255, sent.Bgra[(70 * sent.Width + 60) * 4]);
        Assert.Contains("masked in the text and in the images", Text(result));
    }

    [Fact]
    public void WithoutOcrTheHeaderSaysTheImagesAreNotMasked()
    {
        var (result, sent) = Photo(_ => throw new IOException("No Windows OCR language installed"));
        Assert.Equal(255, sent.Bgra[(30 * sent.Width + 60) * 4]);
        Assert.Contains("NOT in 1 image(s): Windows OCR unavailable", Text(result));
    }

    // ------------------------------------------------------------------ settings

    /// <summary>A radio that reads its new state only after a few reads, as Android does.</summary>
    [Theory]
    [InlineData("0", "on", 3, "wifi: on (verified)", true, false)]
    [InlineData("1", "on", 0, "wifi: on (verified, it was already so)", false, false)]
    [InlineData("0", "on", 1000, "wifi: requested on, still off 2 s later (not verified)", false, true)]
    public void SettingsWaitForTheRequestedValueAndSayWhatIsThere(string before, string value, int late, string text, bool changed, bool unverified)
    {
        var sent = false;
        var reads = 0;
        var adb = new Adb(command =>
        {
            sent |= command.StartsWith("svc wifi", StringComparison.Ordinal);
            return command == "settings get global wifi_on" ? sent && reads++ >= late ? "1" : before : null;
        });
        var (result, marked) = Journaled(Engine(adb, new Phone()), adb, "Settings", new JsonObject { ["name"] = "wifi", ["value"] = value });
        Assert.Equal(text, Text(result));
        Assert.Equal(changed, result["structuredContent"]!["changed"]!.GetValue<bool>());
        Assert.Equal(unverified, marked);
    }

    [Theory]
    [InlineData("brightness", "40", "brightness: 40 % (verified)")]
    [InlineData("volume", "50", "volume: 53 % (media) (verified)")]
    [InlineData("dnd", "priority", "dnd: priority (verified)")]
    public void SettingsWithStepsAreComparedOnWhatThePhoneCanHold(string name, string value, string text)
    {
        var state = new Dictionary<string, string> { ["screen_brightness_mode"] = "1", ["screen_brightness"] = "10", ["volume"] = "2", ["zen_mode"] = "0" };
        var adb = new Adb(command =>
        {
            var words = command.Split(' ');
            if (command.StartsWith("settings put", StringComparison.Ordinal))
                state[words[3]] = words[4];
            if (command.Contains("set_dnd", StringComparison.Ordinal))
                state["zen_mode"] = "1";
            if (command.Contains("--set", StringComparison.Ordinal))
                state["volume"] = words[^1];
            return command.Contains("--get", StringComparison.Ordinal) ? $"volume is {state["volume"]} in range [0..15]" : command.StartsWith("settings get", StringComparison.Ordinal) ? state.GetValueOrDefault(words[3], "") : null;
        });
        Assert.Equal(text, Text(Engine(adb, new Phone()).Execute("settings", new JsonObject { ["name"] = name, ["value"] = value })));
    }

    // ------------------------------------------------------------------ app functions

    [Fact]
    public void FunctionsSayTheyNeedAndroid16InsteadOfCallingAMissingService()
    {
        var adb = new Adb(command => command == "getprop ro.build.version.sdk" ? "35\n" : null);
        var engine = Engine(adb, new Phone());
        Assert.Contains("need Android 16 (API 36); this phone has API 35", Text(engine.Execute("functions", new())));
        Assert.Contains("nothing run", Assert.Throws<InvalidOperationException>(() => engine.Execute("functions", Obj("""{"action": "run", "app": "com.example.app", "function": "findNotes"}"""))).Message);
        Assert.DoesNotContain(adb.Commands, c => c.Contains("app_function", StringComparison.Ordinal));
    }
}
