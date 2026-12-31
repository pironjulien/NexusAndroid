using System.Reflection;
using System.Text.Json.Nodes;
using NexusAndroid.Tests.Engine;

namespace NexusAndroid.Tests;

/// <summary>The defects found by the full review of 1.6.1 (31/12/2026), one test each where no other file fits.</summary>
public sealed class AuditTests
{
    private const string App = "com.example.app";
    private static string Page(string text) => (string)typeof(NativeEngine).GetMethod("CleanPage", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [text])!;

    [Theory]
    [InlineData("Backup codes\n1234 5678\n8765 4321\n1122 3344\n5566 7788\n9900 1122\n1357 2468", "1234 5678|8765 4321|1122 3344|5566 7788|9900 1122|1357 2468")]
    [InlineData("Verification code\nSent to your phone\n482913", "482913")]
    [InlineData("Your Steam Guard code:\n\nR4K9T", "R4K9T")]
    [InlineData("482913\nis your verification code", "482913")]
    public void ACodeOnAWebPageIsMaskedAroundTheWordsThatNameIt(string text, string codes)
    {
        var said = Page(text);
        Assert.All(codes.Split('|'), code => Assert.DoesNotContain(code, said));
        Assert.Contains("[masked code]", said);
    }

    [Theory]
    [InlineData("Open source code\nReleased with 4821 commits")]
    [InlineData("Promo code of the week\nRoom 1204 is open")]
    [InlineData("Chapter one\nIn all 48213 people came")]
    public void OrdinaryNumbersOfAWebPageStayReadable(string text) => Assert.Equal(text, Page(text));

    [Fact]
    public void ALineInsideANotificationNeverEndsTheList()
    {
        const string body = "\n    NotificationRecord(pkg=com.a flags=0)\n      extras={\n        android.bigText=String (Hello\n  - item one\n  - item two)\n      }\n    NotificationRecord(pkg=com.b flags=0)\n      extras={\n        android.text=String (Second)\n      }\n";
        var kept = NativeEngine.NotificationList(body + "  mArchive=Archive (3)\n    NotificationRecord(pkg=com.old)\n");
        Assert.Contains("com.b", kept);
        Assert.Contains("item two", kept);
        Assert.DoesNotContain("com.old", kept);
    }

    [Theory]
    [InlineData("1", "on")]
    [InlineData("2", "on")]
    [InlineData("3", "off")]
    [InlineData("0", "off")]
    public void WifiTurnedOffByTheAirplaneModeReadsOff(string stored, string said)
    {
        var result = FixtureDriver.Call("settings", new JsonObject { ["name"] = "wifi" }, new JsonObject { ["shell"] = new JsonObject { ["settings get global wifi_on"] = stored } });
        Assert.Contains("wifi: " + said, Said(result));
    }

    private static string Said(JsonObject result) => string.Join("\n", result["response"]!["result"]!["content"]!.AsArray().Select(b => b!["text"]?.ToString() ?? ""));
    private static JsonObject Mail(string contact) => FixtureDriver.Call("messages", new JsonObject { ["contact"] = contact, ["images"] = 0 }, new JsonObject
    {
        ["queries"] = new JsonObject
        {
            ["content://mms-sms/canonical-addresses"] = new JsonArray(new JsonObject { ["_id"] = "1", ["address"] = "36179" }),
            ["content://mms-sms/conversations?simple=true"] = new JsonArray(new JsonObject { ["_id"] = "7", ["date"] = "1678785600000", ["recipient_ids"] = "1", ["message_count"] = "1" }),
            ["content://sms"] = new JsonArray(new JsonObject { ["_id"] = "1", ["thread_id"] = "7", ["address"] = "36179", ["body"] = "Parcel left", ["date"] = "1678785600000", ["type"] = "1", ["read"] = "1" }),
        },
    });

    [Fact]
    public void AnUnsavedNumberIsFoundAndAnOldMessageSaysItsYear()
    {
        var said = Said(Mail("36179"));
        Assert.Contains("Parcel left", said);
        Assert.Contains("14/03/2023", said);
        Assert.Contains("no conversation with the number", Said(Mail("0612345678")));
    }

    private static string Row(string text, int top, string id = "title", string cls = "android.widget.TextView", string extra = "") =>
        $"<node text='{text}' content-desc='' resource-id='{App}:id/{id}' package='{App}' class='{cls}' bounds='[0,{top}][1000,{top + 100}]' enabled='true' {extra}/>";
    private static JsonObject Screen(string before, string? after = null) => new()
    {
        ["state"] = $"mWakefulness=Awake\nisKeyguardShowing=false\nmCurrentFocus=Window{{f u0 {App}/.Main}}",
        ["xml"] = $"<hierarchy>{before}</hierarchy>",
        ["xml_after_input"] = after is null ? null : $"<hierarchy>{after}</hierarchy>",
        ["shell"] = new JsonObject(),
    };

    [Theory]
    [InlineData("senders", false)]
    [InlineData("sender_name", false)]
    [InlineData("senderName", false)]
    [InlineData("send_message_button", true)]
    [InlineData("btnSend", true)]
    public void TheNameOfWhoWroteIsNoSendButton(string id, bool asks)
    {
        var result = FixtureDriver.Call("act", JsonNode.Parse("""{"steps": [{"do": "tap", "target": "Alice"}]}""")!.AsObject(), Screen(Row("Alice", 100, id), Row("Mail", 100, id)));
        Assert.Equal(asks, Said(result).Contains("requiring the user's agreement", StringComparison.Ordinal));
    }

    [Fact]
    public void ARoutineNamesARowByItsTextWhenItsIdIsShared()
    {
        var rows = Row("Bluetooth", 100) + Row("Wi-Fi", 300) + Row("Alone", 500, "single");
        var fixture = Screen(rows, Row("Networks", 100));
        var phone = new ConfiguredPhone(fixture);
        var folder = Path.Join(TestPaths.Root, "audit-" + Guid.NewGuid().ToString("N"));
        var engine = new NativeEngine(new ConfiguredAdb(phone), phone, folder, () => new ConfiguredControl(phone));
        engine.Execute("act", JsonNode.Parse("""{"remember": "wifi", "steps": [{"do": "tap", "target": "Wi-Fi"}]}""")!.AsObject());
        Assert.Equal("Wi-Fi", JsonNode.Parse(File.ReadAllText(Path.Join(folder, "routine-wifi.json")))!["steps"]![0]!["target"]!.ToString());
        phone.InputSeen = false;
        engine.Execute("act", JsonNode.Parse("""{"remember": "single", "steps": [{"do": "tap", "target": "Alone"}]}""")!.AsObject());
        Assert.Equal($"id:{App}:id/single", JsonNode.Parse(File.ReadAllText(Path.Join(folder, "routine-single.json")))!["steps"]![0]!["target"]!.ToString());
    }

    [Fact]
    public void ARoutineKeepsTheTextOfAButtonThatHoldsItsLabel()
    {
        var phone = new ConfiguredPhone(Screen($"<node text='Open' content-desc='' resource-id='' package='{App}' class='android.view.View' bounds='[0,100][1000,300]' enabled='true' clickable='true'><node text='Open' content-desc='' resource-id='' package='{App}' class='android.widget.TextView' bounds='[100,150][400,250]' enabled='true'/></node>", Row("Next", 100)));
        var folder = Path.Join(TestPaths.Root, "audit-" + Guid.NewGuid().ToString("N"));
        new NativeEngine(new ConfiguredAdb(phone), phone, folder, () => new ConfiguredControl(phone)).Execute("act", JsonNode.Parse("""{"remember": "open", "steps": [{"do": "tap", "target": "Open"}]}""")!.AsObject());
        Assert.Equal("Open", JsonNode.Parse(File.ReadAllText(Path.Join(folder, "routine-open.json")))!["steps"]![0]!["target"]!.ToString());
    }

    [Fact]
    public void ANumberNeverPassesToAnotherRowThatTheAnswerDoesNotShow()
    {
        var phone = new ConfiguredPhone(Screen(Row("Alice", 100) + Row("Bob", 300)));
        var engine = new NativeEngine(new ConfiguredAdb(phone), phone, Path.Join(TestPaths.Root, "audit-" + Guid.NewGuid().ToString("N")), () => new ConfiguredControl(phone));
        string Ask(string tool, string args) => string.Join("\n", engine.Execute(tool, JsonNode.Parse(args)!.AsObject())["content"]!.AsArray().Select(b => b!["text"]?.ToString() ?? ""));
        var alice = System.Text.RegularExpressions.Regex.Match(Ask("look", "{}"), @"(\[\d+\]) TextView ""Alice""").Groups[1].Value;
        phone.Configuration["xml"] = $"<hierarchy>{Row("Carol", 100)}{Row("Alice", 300)}{Row("Bob", 500)}</hierarchy>";
        Ask("look", """{"query": "Bob"}""");
        Assert.Contains("✗ tap", Ask("act", "{\"steps\": [{\"do\": \"tap\", \"target\": \"" + alice + "\"}]}"));
        Assert.False(phone.InputSeen);
    }

    [Fact]
    public void AnAppOfABackgroundScreenIsNotFilmed()
    {
        var dump = "  Display: mDisplayId=70 (organized)\n    init=1080x2000 420dpi cur=1080x2000 app=1080x2000\n  mCurrentFocus=Window{9 u0 com.bank/com.bank.Main}\n  mFocusedApp=ActivityRecord{9 u0 com.bank/.Main t9}\n"
            + Windows.Display + "  mCurrentFocus=Window{1 u0 com.example.app/.Main}\n  mFocusedApp=ActivityRecord{1 u0 com.example.app/.Main t1}\n"
            + Windows.Of("com.bank", display: 70) + Windows.Of("com.example.app") + Windows.End;
        Assert.Equal(["com.example.app"], NativeEngine.FilmedApps(dump, ["70"])!);
        // A display nobody vouches for still counts.
        Assert.Contains("com.bank", NativeEngine.FilmedApps(dump)!);
    }

    [Fact]
    public void ABlackPictureIsTold()
    {
        var black = new PixelBuffer(200, 400, new byte[200 * 400 * 4]);
        Assert.True(ImageChain.Black(ImageChain.EncodePng(black)));
        Assert.False(ImageChain.Black(ImageChain.EncodePng(PixelBuffer.CreateSyntheticScreen(200, 400))));
    }

    [Fact]
    public void AfterALostLinkNothingGoesToAnotherDevice()
    {
        var adb = new AdbClient("fixture-adb.exe", ConnectionFixtureState.New()) { SelectedSerial = "PHONE-A" };
        adb.ConnectionLost("PHONE-A");
        Assert.Contains("nothing sent", Assert.Throws<IOException>(() => adb.Shell("am start x")).Message);
        Assert.Contains("nothing sent", Assert.Throws<IOException>(() => adb.ExecOut("screencap -p")).Message);
    }

    [Fact]
    public async Task AServiceThatStopsGivesBackWhatItsSessionsHadOpen()
    {
        var phone = new ConfiguredPhone(new() { ["shell"] = new JsonObject { ["cmd package"] = App + "/.Main", ["pm list packages"] = "package:" + App }, ["hidden"] = new JsonObject { ["xml"] = $"<hierarchy>{Row("Unseen", 100)}</hierarchy>" } });
        var folder = Path.Join(TestPaths.Root, "audit-" + Guid.NewGuid().ToString("N"));
        var engine = new NativeEngine(new ConfiguredAdb(phone), phone, folder, () => new ConfiguredControl(phone));
        var server = new McpServer(engine);
        // Its own token and restart request: never those of this PC, which a build machine does not have.
        File.WriteAllText(Path.Join(folder, "token.txt"), "audit-token");
        string[] variables = ["NEXUS_MCP_TOKEN_FILE", "NEXUS_ANDROID_RESTART_REQUEST"];
        var saved = variables.Select(Environment.GetEnvironmentVariable).ToArray();
        var before = NativeSafety.Session.Value;
        using var stop = new CancellationTokenSource();
        try
        {
            Environment.SetEnvironmentVariable(variables[0], Path.Join(folder, "token.txt"));
            Environment.SetEnvironmentVariable(variables[1], Path.Join(folder, "restart.request"));
            var running = server.RunHttpAsync(0, stop.Token);
            NativeSafety.Session.Value = server.OpenSession();
            engine.Execute("launch", new JsonObject { ["app"] = App });
            Assert.DoesNotContain("close", phone.HiddenCalls);
            await stop.CancelAsync();
            await running.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        }
        finally
        {
            NativeSafety.Session.Value = before;
            for (var i = 0; i < variables.Length; i++)
                Environment.SetEnvironmentVariable(variables[i], saved[i]);
        }
        Assert.Equal("close", phone.HiddenCalls[^1]);
    }
}
