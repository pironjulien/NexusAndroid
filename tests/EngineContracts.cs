using System.Globalization;
using NexusAndroid;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NexusAndroid.Tests.Engine;

// Contracts run in declaration order, once per test run (ContractSuite); each one is a test case.
internal static class EngineContracts
{
    public static void Run(Action<string, Action> Test)
    {
        void Assert(bool condition, string message)
        {
            if (!condition)
                throw new Exception(message);
        }
        bool Throws(Action run, string contains)
        {
            try
            {
                run();
                return false;
            }
            catch (Exception e) when (NativeSafety.Recoverable(e)) {/* assertion helper: observes whatever the engine throws */return e.Message.Contains(contains, StringComparison.OrdinalIgnoreCase); }
        }
        // Every step has its effect read back: no "✗", "~" or "?" line in what the agent receives.
        bool ReadBack(JsonObject result) => !Regex.IsMatch(Text(result), @"(?m)^[✗~?] ");
        string Text(JsonObject r) => string.Join('\n', r["content"]!.AsArray().OfType<JsonObject>().Select(c => c["text"]?.ToString() ?? ""));
        JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();
        var fixture = new FakePhone();
        var adb = new FakeAdb(fixture);
        var dir = Path.Join(TestPaths.Transfers, "fixture-" + Guid.NewGuid().ToString("N"));
        var engine = new NativeEngine(adb, fixture, dir, () => new FakeControl(fixture));
        Test("All 18 reference schemas expose actual arguments and typed outputs", () =>
        {
            var tools = NativeSchemas.Tools().OfType<JsonObject>().ToList();
            Assert(tools.Count == 18, "tool count");
            var act = tools.Single(t => t["name"]!.ToString() == "act");
            Assert(act["inputSchema"]?["$defs"]?["Step"]?["properties"]?["do"] is not null, "do missing");
            foreach (var name in new[] { "phone", "settings", "info" })
            {
                Assert(tools.Single(t => t["name"]?.ToString() == name)["outputSchema"] is JsonObject, "typed output missing");
            }

            Assert(tools.Any(t => t["name"]?.ToString() == "map"), "map alias drift");
        });
        Test("no tool forces itself into every AI context: all 18 stay deferred until needed", () =>
        {
            var forced = NativeSchemas.Tools().OfType<JsonObject>()
                .Where(t => t["_meta"]?["anthropic/alwaysLoad"] is not null)
                .Select(t => t["name"]!.ToString()).ToList();
            Assert(forced.Count == 0, "alwaysLoad on " + string.Join(", ", forced));
        });
        Test("phone is concise structured status and never dumps battery", () =>
        {
            var r = engine.Execute("phone", new());
            Assert(r["structuredContent"]?["foreground"]?.ToString() == "com.example.app", "foreground");
            Assert(Text(r).Length < 500 && !adb.Commands.Any(c => c.Contains("battery")), "battery dump");
        });
        Test("checkup report reaches clients that read structuredContent alone", () =>
        {
            var r = engine.Execute("checkup", new());
            var report = r["structuredContent"]?["text"]?.ToString() ?? "";
            Assert(report.Length > 0 && report == Text(r) && report.Contains("Battery"), "checkup report missing from structuredContent");
        });
        Test("checkup reads storage, memory, battery health and store origin as a person would", () =>
        {
            Assert(NativeEngine.CheckupStorage("Filesystem       1K-blocks     Used Available Use% Mounted on\r\n/dev/block/dm-80 231743488 51525852 179910436  23% /data/user/0\r\n") == "23 % used · 171.6 GB free of 221.0 GB", "storage");
            Assert(NativeEngine.CheckupMemory("MemTotal:       11351460 kB\r\nMemFree:  1 kB\r\nMemAvailable:    5280140 kB\r\n") == "5.0 GB available of 10.8 GB", "memory");
            Assert(NativeEngine.BatteryHealth("2") == "good" && NativeEngine.BatteryHealth("") == "unknown", "battery health");
            var outside = NativeEngine.OutsideOfficialStores("package:/product/app/Calc/Calc.apk=com.sec.android.app.popupcalculator  installer=null\r\npackage:/data/app/~~a1==/org.chromium.webapk.x-b2==/base.apk=org.chromium.webapk.x  installer=com.android.chrome\r\npackage:/data/app/~~c3==/com.play.app-d4==/base.apk=com.play.app  installer=com.android.vending\r\npackage:/data/app/~~e5==/com.side.app-f6==/base.apk=com.side.app  installer=com.google.android.packageinstaller\r\npackage:/data/app/~~g7==/com.adb.app-h8==/base.apk=com.adb.app  installer=null\r\npackage:/data/app/Tips/Tips.apk=com.samsung.android.app.tips  installer=null\r\npackage:/data/app/~~i9==/net.oqee.androidmobile-j0==/base.apk=net.oqee.androidmobile  installer=com.samsung.android.app.omcagent\r\n");
            Assert(outside.SequenceEqual(["com.side.app", "com.adb.app"]), "store origin: " + string.Join(",", outside));
        });
        Test("checkup judges the link: CVE-2026-0073 with wireless debugging on, host adb before 37 with Android 17, nothing otherwise", () =>
        {
            const string Risk = "Wireless debugging risk: security patch 2026-04-01 is older than 2026-05-01, so CVE-2026-0073 (critical) lets a device on the same network bypass wireless debugging authentication and run commands as the shell user. Update the phone, or turn wireless debugging off outside a trusted network.";
            const string Old = "Android Debug Bridge version 1.0.41\r\nVersion 36.0.2-14143358\r\nInstalled as C:\\tools\\adb.exe\r\n";
            // Old patch, wireless debugging on: Android 14 to 16, the versions the bulletin lists.
            Assert(NativeEngine.CheckupWirelessDebugging("16", "2026-04-01", true, "") == Risk, "old patch with wireless debugging on");
            Assert(NativeEngine.CheckupWirelessDebugging("14", "2025-12-05", true, "2026-03-01")?.Contains("security patch 2025-12-05 and Google Play system update 2026-03-01 are older than 2026-05-01") == true, "both dates old");
            // Fixed: by the patch level, or by the Google Play system update that carries adbd.
            Assert(NativeEngine.CheckupWirelessDebugging("16", "2026-05-01", true, "") is null && NativeEngine.CheckupWirelessDebugging("15", "2026-11-05", true, "") is null, "recent patch");
            Assert(NativeEngine.CheckupWirelessDebugging("16", "2026-04-01", true, "2026-05-01") is null, "fixed by the Google Play system update");
            // USB only (wireless debugging off), versions outside the bulletin, unreadable patch: nothing.
            Assert(NativeEngine.CheckupWirelessDebugging("16", "2026-04-01", false, "") is null, "USB only");
            Assert(NativeEngine.CheckupWirelessDebugging("13", "2026-04-01", true, "") is null && NativeEngine.CheckupWirelessDebugging("17", "2026-04-01", true, "") is null && NativeEngine.CheckupWirelessDebugging("16", "", true, "") is null, "not judged");
            Assert(NativeEngine.PlaySystemUpdate("  Package [com.google.android.modulemetadata] (1a2b):\r\n    versionCode=361100000 minSdk=34\r\n    versionName=2026-10-01\r\n") == "2026-10-01" && NativeEngine.PlaySystemUpdate("Unable to find package") == "", "Google Play system update date");
            // Host adb 36 with Android 17, then adb 37, an older Android, an unreadable version.
            Assert(NativeEngine.CheckupHostAdb("17", Old, @"C:\tools\adb.exe") == @"Host adb 36.0.2 (C:\tools\adb.exe) is older than 37.0.0: ADB Wi-Fi 2.0, the faster and more reliable wireless debugging of Android 17, needs Android SDK Platform-Tools 37.0.0 or later on the PC. Update Platform-Tools.", "adb 36 with Android 17");
            Assert(NativeEngine.CheckupHostAdb("17", Old.Replace("36.0.2", "37.0.0"), "adb.exe") is null && NativeEngine.CheckupHostAdb("16", Old, "adb.exe") is null && NativeEngine.CheckupHostAdb("17", "", "adb.exe") is null, "adb 37, Android 16, unreadable");

            // Through the tool: one line each, read-only, and no extra read when nothing is wrong.
            var phone = new FakePhone();
            var link = new FakeAdb(phone) { Release = "16", SecurityPatch = "2026-04-01", WirelessDebugging = "1" };
            string Report(string name) => Text(new NativeEngine(link, phone, Path.Join(dir, name), () => new FakeControl(phone)).Execute("checkup", new()));
            var report = Report("checkup-risk");
            Assert(report.Split('\n').Count(l => l == Risk) == 1 && !report.Contains("Host adb"), "risk line: " + report);
            link.PlaySystemUpdate = "2026-06-01";
            Assert(!Report("checkup-play").Contains("CVE-2026-0073"), "Google Play system update ignored");
            (link.Release, link.SecurityPatch, link.HostAdb) = ("17", "2026-11-01", "36.0.2");
            link.Commands.Clear();
            report = Report("checkup-adb");
            Assert(report.Split('\n').Count(l => l.StartsWith("Host adb 36.0.2 (fake-adb.exe) is older than 37.0.0", StringComparison.Ordinal)) == 1 && !report.Contains("CVE-2026-0073"), "host adb line: " + report);
            Assert(!link.Commands.Any(c => c.Contains("modulemetadata") || c.Contains(" put ") || c.Contains("'put'")), "unneeded read or write");
            link.HostAdb = "37.0.1";
            report = Report("checkup-fine");
            Assert(!report.Contains("Host adb") && !report.Contains("CVE-2026-0073") && report.Contains("Wireless debugging: on"), "healthy link judged: " + report);
        });
        Test("checkup reconnects a remembered phone before reporting it disconnected", () =>
        {
            var phone = new FakePhone();
            var link = new FakeAdb(phone) { HideUntilPicked = true };
            var status = new NativeEngine(link, phone, Path.Join(dir, "checkup-first"), () => new FakeControl(phone)).Execute("checkup", new());
            Assert(status["structuredContent"]?["connected"]?.GetValue<bool>() == true && link.Picked, "checkup returned before connection selection");
        });
        Test("settings read has no writes", () =>
        {
            adb.Commands.Clear();
            var r = engine.Execute("settings", Obj("{\"name\":\"wifi\"}"));
            Assert(Text(r) == "wifi: on", "wifi value");
            Assert(!adb.Commands.Any(c => c.Contains("put") || c.Contains("svc")), "read mutated setting");
        });
        Test("wireless ADB cannot disable Wi-Fi", () =>
        {
            adb.Commands.Clear();
            Assert(Throws(() => engine.Execute("settings", Obj("{\"name\":\"wifi\",\"value\":\"off\"}")), "refused"), "not refused");
            Assert(!adb.Commands.Any(c => c.Contains("svc")), "mutating command sent");
        });
        Test("look emits numbered references and masks codes", () =>
        {
            fixture.Label = "Code de validation 482913";
            var r = engine.Execute("look", new());
            Assert(Text(r).Contains("[1]") && !Text(r).Contains("482913"), "unmasked or missing ref");
            fixture.Label = "Open";
        });
        Test("documented do and target dispatch to observed coordinates", () =>
        {
            adb.Commands.Clear();
            fixture.ChangeOnInput = true;
            engine.Execute("look", new());
            var result = engine.Execute("act", Obj("{\"steps\":[{\"do\":\"tap\",\"target\":\"[1]\"}]}"));
            Assert(adb.Inputs.Count == 1 && adb.Inputs[0].Contains("'150' '240'"), "wrong or missing tap");
            Assert(ReadBack(result), "effect not verified");
            fixture.Changed = false;
            fixture.ChangeOnInput = false;
        });
        Test("unknown old action schema is refused before any input", () =>
        {
            adb.Commands.Clear();
            Assert(Throws(() => engine.Execute("act", Obj("{\"steps\":[{\"action\":\"tap\",\"target\":\"Open\"}]}")), "do"), "not refused");
            Assert(adb.Inputs.Count == 0, "input sent");
        });
        Test("blind target is never converted to 0,0", () =>
        {
            adb.Commands.Clear();
            var r = engine.Execute("act", Obj("{\"steps\":[{\"do\":\"tap\"}]}"));
            Assert(Text(r).Contains("Missing target") && adb.Inputs.Count == 0, "blind tap");
        });
        Test("outward gesture needs exact one-use agreement and replay sends nothing", () =>
        {
            adb.Commands.Clear();
            fixture.Label = "Send";
            engine.Execute("look", new());
            var denied = engine.Execute("act", Obj("{\"steps\":[{\"do\":\"tap\",\"target\":\"Send\"}]}"));
            Assert(adb.Inputs.Count == 0 && Text(denied).Contains("Exact action requiring"), "unconfirmed send");
            var request = Obj("{\"steps\":[{\"do\":\"tap\",\"target\":\"Send\",\"confirm\":true}]}");
            var proposal = engine.Execute("act", request);
            var token = Regex.Match(Text(proposal), @"accord=([a-f0-9]{48})").Groups[1].Value;
            Assert(token.Length == 48 && adb.Inputs.Count == 0, "missing proposal");
            request["steps"]![0]!["accord"] = token;
            engine.Execute("act", request);
            Assert(adb.Inputs.Count == 1, "agreed send missing");
            engine.Execute("act", request);
            Assert(adb.Inputs.Count == 1, "token replay sent input");
            fixture.Label = "Open";
        });
        Test("changed screen invalidates token", () =>
        {
            adb.Commands.Clear();
            fixture.Label = "Send";
            var request = Obj("{\"steps\":[{\"do\":\"tap\",\"target\":\"Send\",\"confirm\":true}]}");
            var p = engine.Execute("act", request);
            var token = Regex.Match(Text(p), @"accord=([a-f0-9]{48})").Groups[1].Value;
            fixture.Context = "different recipient";
            request["steps"]![0]!["accord"] = token;
            engine.Execute("act", request);
            Assert(adb.Inputs.Count == 0, "changed action accepted");
            fixture.Label = "Open";
            fixture.Context = "recipient A";
        });
        Test("checked and selected form state invalidate an outward agreement", () =>
        {
            foreach (var selected in new[] { false, true })
            {
                adb.Commands.Clear();
                fixture.Label = "Send";
                fixture.Checked = false;
                fixture.Selected = false;
                var request = Obj("{\"steps\":[{\"do\":\"tap\",\"target\":\"Send\",\"confirm\":true}]}");
                var p = engine.Execute("act", request);
                request["steps"]![0]!["accord"] = Regex.Match(Text(p), @"accord=([a-f0-9]{48})").Groups[1].Value;
                if (selected)
                {
                    fixture.Selected = true;
                }
                else
                {
                    fixture.Checked = true;
                }
                engine.Execute("act", request);
                Assert(adb.Inputs.Count == 0, "changed form accepted");
            }

            fixture.Checked = false;
            fixture.Selected = false;
            fixture.Label = "Open";
        });
        Test("validation and deletion keys never type into a focused password", () =>
        {
            fixture.Password = true;
            foreach (var keys in new[] { "enter", "delete", "KEYCODE_ENTER", "ctrl+a", "a" })
            {
                adb.Commands.Clear();
                var request = new JsonObject { ["steps"] = new JsonArray(new JsonObject { ["do"] = "key", ["keys"] = keys, ["confirm"] = true, ["accord"] = new string('a', 48) }) };
                var r = engine.Execute("act", request);
                Assert(adb.Inputs.Count == 0 && Text(r).Contains("Password field"), "password key " + keys + " sent");
            }

            fixture.Password = false;
        });
        Test("protected application never receives validation even with agreement", () =>
        {
            fixture.Package = "com.example.bank";
            adb.Commands.Clear();
            var r = engine.Execute("act", Obj("{\"steps\":[{\"do\":\"key\",\"keys\":\"enter\",\"confirm\":true,\"accord\":\"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\"}]}"));
            Assert(adb.Inputs.Count == 0 && Text(r).Contains("always refused"), "protected Enter sent");
            fixture.Package = "com.example.app";
        });
        Test("reading a protected app hands the accessibility connection back right after the call", () =>
        {
            fixture.Releases = 0;
            engine.Execute("look", new());
            Assert(fixture.Releases == 0, "connection released after an ordinary app");
            fixture.Package = "com.example.bank";
            try
            {
                engine.Execute("look", new());
                Assert(fixture.Releases == 1, "connection kept after reading a protected app");
            }
            finally { fixture.Package = "com.example.app"; }
            fixture.ContextPackage = "com.example.bank";
            try
            {
                engine.Execute("look", new());
                Assert(fixture.Releases == 2, "connection kept after a protected overlay");
            }
            finally { fixture.ContextPackage = ""; }
            engine.Execute("look", new());
            Assert(fixture.Releases == 2, "release repeated once the protected app was gone");
        });
        Test("password field typing refused before input", () =>
        {
            adb.Commands.Clear();
            fixture.Password = true;
            var r = engine.Execute("act", Obj("{\"steps\":[{\"do\":\"type\",\"target\":\"id:field\",\"text\":\"secret\"}]}"));
            Assert(Text(r).Contains("Password field") && adb.Inputs.Count == 0, "password typed");
            fixture.Password = false;
        });
        Test("ADB failure stops batch and is never retried", () =>
        {
            adb.Commands.Clear();
            adb.FailInput = true;
            var r = engine.Execute("act", Obj("{\"steps\":[{\"do\":\"tap\",\"target\":\"Open\"},{\"do\":\"tap\",\"target\":\"Open\"}]}"));
            Assert(adb.Inputs.Count == 1 && Text(r).Contains("transport lost"), "failure retried or hidden");
            adb.FailInput = false;
        });
        Test("unconfirmed uninstall and core removal both send nothing", () =>
        {
            adb.Commands.Clear();
            Assert(Throws(() => engine.Execute("apps", Obj("{\"action\":\"uninstall\",\"app\":\"com.example.app\"}")), "Confirmation"), "uninstall allowed");
            Assert(Throws(() => engine.Execute("apps", Obj("{\"action\":\"clear\",\"app\":\"com.android.settings\",\"confirm\":true}")), "Core"), "core clear allowed");
            Assert(!adb.Commands.Any(c => c.Contains("'uninstall'") || c.Contains("'clear'")), "destruction sent");
        });
        Test("functions uses real catalog instead of placeholder", () =>
        {
            var r = engine.Execute("functions", new());
            Assert(Text(r).Contains("findNotes") && !Text(r).Contains("engine ready"), "placeholder");
        });
        Test("unknown AppFunction cannot run without explicit confirmation", () =>
        {
            adb.Commands.Clear();
            Assert(Throws(() => engine.Execute("functions", Obj("{\"action\":\"run\",\"app\":\"com.example.app\",\"function\":\"unknownVerb\"}")), "Confirmation"), "unknown function executed");
            Assert(!adb.Commands.Any(c => c.Contains("execute-app-function")), "function executed");
        });
        Test("known read AppFunction runs and preserves params", () =>
        {
            adb.Commands.Clear();
            var r = engine.Execute("functions", Obj("{\"action\":\"run\",\"app\":\"com.example.app\",\"function\":\"findNotes\",\"params\":{\"findNotesParams\":{}}}"));
            Assert(adb.Commands.Any(c => c.Contains("execute-app-function") && c.Contains("findNotesParams")), "function not executed");
            Assert(Text(r).Contains("answer"), "response lost");
        });
        Test("web query is read-only, never opens Chrome or Maps", () =>
        {
            adb.Commands.Clear();
            engine.Execute("web", Obj("{\"query\":\"something\"}"));
            Assert(!adb.Commands.Any(c => c.Contains("'am'") || c.Contains("'start'")), "web navigated");
        });
        Test("file traversal and sensitive PC paths are refused", () =>
        {
            Assert(Throws(() => NativeSafety.PhonePath("/sdcard/../../data/data"), "shared"), "phone traversal");
            Assert(Throws(() => NativeSafety.PcPath(Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive", "Documents", "NexusSecure", "agents", "token"), true), "Sensitive"), "secret path");
        });
        Test("MCP initialize negotiates protocol and failures are errors", () =>
        {
            var server = new McpServer(engine);
            var init = server.HandleRequest(Obj("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\"}}"));
            Assert(init?["result"]?["protocolVersion"]?.ToString() == "2025-06-18", "wrong protocol");
            var error = server.HandleRequest(Obj("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"does_not_exist\"}}"));
            Assert(error?["result"]?["isError"]?.GetValue<bool>() == true, "error disguised");
        });
        Test("targeted clear acts on the field and verifies empty value", () =>
        {
            adb.Commands.Clear();
            fixture.FieldText = "input";
            var r = engine.Execute("act", Obj("{\"steps\":[{\"do\":\"clear\",\"target\":\"id:field\"}]}"));
            Assert(fixture.FieldText.Length == 0 && ReadBack(r), "clear did not target field");
            fixture.FieldText = "input";
        });
        Test("act reports toasts shown during the gestures, codes masked, protected apps left out", () =>
        {
            fixture.ChangeOnInput = true;
            fixture.ToastRows.Add(new()
            {
                ["seq"] = "1",
                ["package"] = "com.example.app",
                ["text"] = "Earlier toast",
                ["age_ms"] = "9000"
            });
            fixture.ToastsOnInput.AddRange([("com.android.systemui", "Copié"), ("com.example.app", "Code de validation 482913"), ("com.example.bank", "Solde 1 234 €")]);
            engine.Execute("look", new());
            var r = engine.Execute("act", Obj("{\"steps\":[{\"do\":\"tap\",\"target\":\"[1]\"}]}"));
            Assert(Text(r).Contains("Toast com.android.systemui: Copié") && Text(r).Split("Toast ").Length == 3 && !Text(r).Contains("482913") && !Text(r).Contains("Solde") && !Text(r).Contains("Earlier"), "toasts missing, unmasked, protected or stale");
            fixture.ChangeOnInput = false;
            fixture.Changed = false;
            fixture.ToastRows.Clear();
            fixture.ToastsOnInput.Clear();
        });
        Test("Unicode typing through control channel reads back exact text", () =>
        {
            fixture.FieldText = "input";
            var r = engine.Execute("act", Obj("{\"steps\":[{\"do\":\"type\",\"target\":\"id:field\",\"text\":\"café 🐱\"}]}"));
            Assert(fixture.FieldText.Contains("café 🐱") && ReadBack(r), "Unicode input lost");
            fixture.FieldText = "input";
        });
        Test("clipboard is restored even when paste acknowledgement fails", () =>
        {
            fixture.FailPaste = true;
            fixture.Clipboard = "Original clipboard";
            fixture.Pastes = 0;
            var r = engine.Execute("act", Obj("{\"steps\":[{\"do\":\"type\",\"target\":\"id:field\",\"text\":\"sample\"}]}"));
            Assert(fixture.Clipboard == "Original clipboard" && fixture.Pastes == 1 && Text(r).Contains("effect unknown"), "clipboard cleanup or unknown outcome lost");
            fixture.FailPaste = false;
            fixture.FieldText = "input";
        });
        Test("clear recognizes actual empty contents beneath a visible hint", () =>
        {
            fixture.FieldText = "input";
            fixture.HintWhenEmpty = true;
            var r = engine.Execute("act", Obj("{\"steps\":[{\"do\":\"clear\",\"target\":\"id:field\"}]}"));
            Assert(ReadBack(r), "visible hint confused with contents");
            fixture.HintWhenEmpty = false;
            fixture.FieldText = "input";
        });
        Test("newline typing agreement is consumed once across focus revalidation", () =>
        {
            fixture.FieldText = "input";
            // A terminal: elsewhere a line break asks for nothing.
            fixture.Package = "com.example.terminal";
            var a = Obj("{\"steps\":[{\"do\":\"type\",\"target\":\"id:field\",\"text\":\"hello\\nworld\",\"confirm\":true}]}");
            var p = engine.Execute("act", a);
            var token = Regex.Match(Text(p), @"accord=([a-f0-9]{48})").Groups[1].Value;
            Assert(token.Length == 48, "proposal missing");
            a["steps"]![0]!["accord"] = token;
            var r = engine.Execute("act", a);
            Assert(fixture.FieldText.Contains("hello\nworld") && ReadBack(r), "agreement consumed twice");
            fixture.Package = "com.example.app";
            fixture.FieldText = "input";
        });
        Test("passwords never appear in outward agreement summaries", () =>
        {
            fixture.Password = true;
            fixture.FieldText = "SyntheticPassPhrase";
            fixture.Label = "Send";
            var p = engine.Execute("act", Obj("{\"steps\":[{\"do\":\"tap\",\"target\":\"Send\"}]}"));
            Assert(!p.ToJsonString().Contains("SyntheticPassPhrase"), "password leaked in agreement");
            fixture.Password = false;
            fixture.FieldText = "input";
            fixture.Label = "Open";
        });
        Test("session references and agreements cannot cross sessions", () =>
        {
            var prior = NativeSafety.Session.Value;
            NativeSafety.Session.Value = "fixture-a";
            engine.Execute("look", new());
            NativeSafety.Session.Value = "fixture-b";
            adb.Commands.Clear();
            engine.Execute("act", Obj("{\"steps\":[{\"do\":\"tap\",\"target\":\"[1]\"}]}"));
            Assert(adb.Inputs.Count == 0, "foreign reference accepted");
            NativeSafety.Session.Value = "fixture-a";
            fixture.ChangeOnInput = true;
            engine.Execute("act", Obj("{\"steps\":[{\"do\":\"tap\",\"target\":\"[1]\"}]}"));
            Assert(adb.Inputs.Count == 1, "own reference lost");
            fixture.ChangeOnInput = false;
            fixture.Changed = false;
            NativeSafety.Session.Value = prior;
        });
        Test("standard WebP image and region decode independently", () =>
        {
            fixture.Picture = ImageChain.EncodePng(PixelBuffer.CreateSyntheticScreen(1080, 1920));
            var image = engine.Execute("look", Obj("{\"show\":\"both\"}"));
            var block = image["content"]!.AsArray().OfType<JsonObject>().Single(c => c["type"]?.ToString() == "image");
            var bytes = Convert.FromBase64String(block["data"]!.ToString());
            Assert(block["mimeType"]?.ToString() is "image/webp" or "image/jpeg", "wrong MIME");
            Assert(block["mimeType"]?.ToString() == "image/jpeg" ? ImageChain.Decode(bytes).Width > 0 : System.Text.Encoding.ASCII.GetString(bytes, 0, 4) == "RIFF" && System.Text.Encoding.ASCII.GetString(bytes, 8, 4) == "WEBP", "image invalid");
            var region = engine.Execute("look", Obj("{\"region\":[0,0,100,100]}"));
            Assert(region["content"]!.AsArray().OfType<JsonObject>().Any(c => c["type"]?.ToString() == "image"), "region missing");
            fixture.Picture = null;
        });
        Test("secret assignment families and structured JSON are masked", () =>
        {
            foreach (var key in new[] { "session_id", "cookie", "id_token", "auth_token", "client_secret" })
            {
                Assert(!NativeSafety.Mask(key + "=RandomSessionValue0123456789ABCDEFGHIJ").Contains("RandomSessionValue"), "secret leaked for " + key);
            }

            var masked = NativeSafety.MaskJson(Obj("{\"nested\":{\"session_id\":\"SyntheticSecret\"},\"total_tokens\":123}"));
            Assert(!masked!.ToJsonString().Contains("SyntheticSecret") && masked["total_tokens"]?.GetValue<int>() == 123, "JSON mask broke contract");
            Assert(NativeSafety.Risky("Еnvoyer"), "Cyrillic homoglyph bypass");
        });
        Test("cancelled operation emits no input", () =>
        {
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            NativeSafety.Cancellation.Value = cancel.Token;
            adb.Commands.Clear();
            Assert(Throws(() => engine.Execute("act", Obj("{\"steps\":[{\"do\":\"tap\",\"target\":\"Open\"}]}")), "cancel"), "cancel ignored");
            Assert(adb.Inputs.Count == 0, "cancel sent input");
            NativeSafety.Cancellation.Value = default;
        });
        Test("masked values cannot be inferred by wait or text targeting", () =>
        {
            fixture.Label = "Code de validation 482913";
            adb.Commands.Clear();
            var waited = engine.Execute("act", Obj("{\"steps\":[{\"do\":\"wait\",\"text\":\"482913\",\"timeout\":0}]}"));
            Assert(!ReadBack(waited), "wait matched raw code");
            engine.Execute("act", Obj("{\"steps\":[{\"do\":\"tap\",\"target\":\"Code de validation 482913\"}]}"));
            Assert(adb.Inputs.Count == 0, "target matched raw code");
            fixture.Label = "Open";
        });
        Test("code masking handles multiline and alphanumeric codes while preserving dates and amounts", () =>
        {
            var masked = NativeSafety.Mask("Votre code :\nA7K9P2\n482913 ; rendez-vous 2026-10-29 ; montant 1 250 €");
            Assert(!masked.Contains("A7K9P2") && !masked.Contains("482913") && masked.Contains("2026-10-29") && masked.Contains("1 250 €"), "code privacy or noncode values lost");
            Assert(!NativeSafety.MaskCodes("A7K9P2", true).Contains("A7K9P2"), "external code context ignored");
        });
        Test("only known current-session agreement tokens survive code masking", () =>
        {
            var original = NativeSafety.Session.Value;
            var own = "mask-contract-" + Guid.NewGuid().ToString("N");
            NativeSafety.Session.Value = own;
            try
            {
                var token = "";
                try
                {
                    NativeSafety.Require(new(), "synthetic verify recipient", true);
                }
                catch (InvalidOperationException e) { token = Regex.Match(e.Message, @"accord=([a-f0-9]{48})").Groups[1].Value; }
                Assert(token.Length == 48, "proposal absent");
                Assert(NativeSafety.Mask("Verify recipient Single-use accord=" + token).Contains(token) && NativeSafety.MaskCodes("accord=" + token).Contains(token), "own token damaged");
                NativeSafety.Session.Value = "foreign-mask-session";
                Assert(!NativeSafety.Mask("Verify recipient accord=" + token).Contains(token) && !NativeSafety.MaskCodes("accord=" + token).Contains(token), "foreign token disclosed");
                NativeSafety.Session.Value = own;
                NativeSafety.Require(new JsonObject { ["confirm"] = true, ["accord"] = token }, "synthetic verify recipient", true);
                Assert(!NativeSafety.Mask("accord=" + token, codes: false).Contains(token), "consumed token disclosed");
            }
            finally
            {
                NativeSafety.ForgetSession(own);
                NativeSafety.Session.Value = original;
            }
        });
        Test("foldable captures map logical display zero to its physical display", () =>
        {
            Assert(AdbClient.ParseLogicalDisplay("mDisplayId=0\n mPrimaryDisplayDevice=Fold(local:111)\nmDisplayId=1\n mPrimaryDisplayDevice=Inner(local:222)") == "111", "wrong Fold display");
            Assert(AdbClient.ParseLogicalDisplay("mDisplayId=1\n mPrimaryDisplayDevice=Other(local:222)") is null, "unknown primary guessed");
        });
        Test("MCP ping and unsupported versions negotiate a real supported protocol", () =>
        {
            var server = new McpServer(engine);
            var p = server.HandleRequest(Obj("{\"jsonrpc\":\"2.0\",\"id\":100,\"method\":\"ping\"}"));
            Assert(p?["result"] is JsonObject, "ping refused");
            var init = server.HandleRequest(Obj("{\"jsonrpc\":\"2.0\",\"id\":101,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"made-up\"}}"));
            Assert(init?["result"]?["protocolVersion"]?.ToString() == "2025-11-25", "invented protocol echoed");
        });
        Test("closing a session destroys its previous references", () =>
        {
            var prior = NativeSafety.Session.Value;
            NativeSafety.Session.Value = "closing-fixture";
            engine.Execute("look", new());
            engine.CloseSession("closing-fixture");
            adb.Commands.Clear();
            var r = engine.Execute("act", Obj("{\"steps\":[{\"do\":\"tap\",\"target\":\"[1]\"}]}"));
            Assert(adb.Inputs.Count == 0 && Text(r).Contains("reference"), "closed reference reused");
            NativeSafety.Session.Value = prior;
        });
        Test("cancelled video stops its owned remote producer and erases private temporary file", () =>
        {
            var previous = NativeSafety.Cancellation.Value;
            using var cancellation = new CancellationTokenSource();
            var filmPhone = new FakePhone();
            var filmAdb = new FakeAdb(filmPhone);
            var root = Path.Join(dir, "video-fixture");
            var runner = new FakeVideoRecorder(cancellation);
            var filmEngine = new NativeEngine(filmAdb, filmPhone, root, () => new FakeControl(filmPhone), (remote, seconds, screen) =>
            {
                Assert(remote.StartsWith("/data/local/tmp/nexus-record-", StringComparison.Ordinal), "public recording path");
                filmAdb.VideoRemote = remote;
                return runner;
            });
            NativeSafety.Cancellation.Value = cancellation.Token;
            var wasCancelled = false;
            try
            {
                filmEngine.Execute("capture", new JsonObject { ["action"] = "record", ["seconds"] = 1, ["dest"] = root, ["confirm"] = true });
            }
            catch (OperationCanceledException) { wasCancelled = true; }

            Assert(wasCancelled, "record cancellation ignored");
            Assert(filmAdb.Commands.Contains("kill -2 31415") && !filmAdb.Commands.Any(c => c.StartsWith("pkill", StringComparison.Ordinal) || c.Contains("kill -2 31416")) && filmAdb.Commands.Any(c => c.StartsWith("rm -f", StringComparison.Ordinal)), "remote producer or temporary file left");
            Assert(!filmAdb.Commands.Any(c => c.StartsWith("pull ", StringComparison.Ordinal)), "cancelled video delivered");
            NativeSafety.Cancellation.Value = previous;
        });
        Test("protected target and swipe endpoint cannot hide behind a safe foreground", () =>
        {
            fixture.TargetPackage = "com.revolut.revolut";
            fixture.Label = "Payer";
            adb.Commands.Clear();
            var denied = engine.Execute("act", Obj("{\"steps\":[{\"do\":\"tap\",\"target\":\"Payer\",\"confirm\":true,\"accord\":\"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\"}]}"));
            Assert(adb.Inputs.Count == 0 && Text(denied).Contains("refused"), "bank payment behind other foreground accepted");
            fixture.Label = "Continuer";
            var navigation = engine.Execute("act", Obj("{\"steps\":[{\"do\":\"tap\",\"target\":\"Continuer\"}]}"));
            Assert(adb.Inputs.Count == 0 && Text(navigation).Contains("confirm"), "bank navigation lost confirmation");
            fixture.Label = "Payer";
            var swipe = engine.Execute("act", Obj("{\"steps\":[{\"do\":\"swipe\",\"target\":\"id:field\",\"to\":\"Payer\",\"confirm\":true}]}"));
            Assert(adb.Inputs.Count == 0 && Text(swipe).Contains("refused"), "bank swipe endpoint accepted");
            fixture.TargetPackage = "";
            fixture.Label = "Open";
        });
        Test("screenshot protects a visible half-screen bank despite another app focus", () =>
        {
            fixture.OverlayXml = "<node package='com.revolut.revolut' class='android.widget.TextView' text='Bank' bounds='[0,0][1080,1000]'/>";
            Assert(Throws(() => engine.Execute("capture", Obj("{\"action\":\"screenshot\"}")), "Confirmation required"), "bank overlay capture accepted");
            fixture.OverlayXml = "<node package='com.revolut.revolut' text='handle' bounds='[1079,300][1080,380]'/>";
            Assert(Throws(() => engine.Execute("capture", Obj("{\"action\":\"screenshot\"}")), "Screenshot unavailable"), "tiny wallet handle treated as an open bank");
            fixture.OverlayXml = "";
        });
        Test("any session observing a protected screen permanently discards the owned video", () =>
        {
            var previousSession = NativeSafety.Session.Value;
            NativeSafety.Session.Value = "record-owner";
            var videoPhone = new FakePhone();
            var videoAdb = new FakeAdb(videoPhone);
            var videoRoot = Path.Join(dir, "bank-video");
            var videoEngine = new NativeEngine(videoAdb, videoPhone, videoRoot, () => new FakeControl(videoPhone), (remote, seconds, screen) =>
            {
                videoAdb.VideoRemote = remote;
                return new ControlledRecorder(videoAdb);
            });
            try
            {
                videoEngine.Execute("capture", new JsonObject { ["action"] = "start", ["seconds"] = 30, ["dest"] = videoRoot, ["confirm"] = true });
                NativeSafety.Session.Value = "another-reader";
                videoPhone.Package = "com.revolut.revolut";
                videoEngine.Execute("look", new());
                videoPhone.Package = "com.example.app";
                videoEngine.Execute("look", new());
                NativeSafety.Session.Value = "record-owner";
                Assert(Throws(() => videoEngine.Execute("capture", new JsonObject { ["action"] = "stop" }), "discarded"), "protected observation forgotten before stop");
                Assert(videoAdb.VideoStopped && !videoAdb.Commands.Any(command => command.StartsWith("pull ", StringComparison.Ordinal)) && videoAdb.Commands.Any(command => command.StartsWith("rm -f", StringComparison.Ordinal)), "protected recorder delivered or not cleaned");
            }
            finally { NativeSafety.Session.Value = previousSession; }
        });
        Test("a menu or the notification shade in focus does not discard the video of an ordinary app", () =>
        {
            // The focus line of a popup or of the shade names no "package/": the app behind it is read from mFocusedApp,
            // as everywhere else. Only a protected app, or no app readable at all, discards the recording.
            foreach (var (dump, kept) in new[] { ("mCurrentFocus=Window{1a2b u0 PopupWindow:1a2b}\n  mFocusedApp=ActivityRecord{c3d4 u0 com.example.app/.Main t12}", true), ("mCurrentFocus=Window{1a2b u0 NotificationShade}\n  mFocusedApp=ActivityRecord{c3d4 u0 com.revolut.revolut/.Main t12}", false), ("mCurrentFocus=null", false) })
            {
                var previousSession = NativeSafety.Session.Value;
                NativeSafety.Session.Value = "record-menu";
                var videoPhone = new FakePhone();
                var videoAdb = new FakeAdb(videoPhone);
                var videoRoot = Path.Join(dir, "menu-video-" + Guid.NewGuid().ToString("N"));
                var videoEngine = new NativeEngine(videoAdb, videoPhone, videoRoot, () => new FakeControl(videoPhone), (remote, seconds, screen) =>
                {
                    videoAdb.VideoRemote = remote;
                    return new ControlledRecorder(videoAdb);
                });
                try
                {
                    videoEngine.Execute("capture", new JsonObject { ["action"] = "start", ["seconds"] = 30, ["dest"] = videoRoot, ["confirm"] = true });
                    videoAdb.WindowDump = dump;  // shown once the video runs: its start would refuse the last two
                    Thread.Sleep(1200);  // the watch reads the focus at once, then every 400 ms
                    var discarded = Throws(() => videoEngine.Execute("capture", new JsonObject { ["action"] = "stop" }), "discarded");
                    Assert(discarded != kept, "recording " + (kept ? "discarded behind a menu" : "kept in front of a protected or unreadable app") + ": " + dump);
                    Assert(videoAdb.Commands.Any(command => command.StartsWith("pull ", StringComparison.Ordinal)) == kept, "video delivery does not match: " + dump);
                }
                finally { NativeSafety.Session.Value = previousSession; }
            }
        });
        Test("file transfers preserve quoted Android directory as one exact argv element", () =>
        {
            var root = Path.Join(dir, "quoted-files");
            Directory.CreateDirectory(root);
            var source = Path.Join(root, "été 猫.txt");
            File.WriteAllText(source, "synthetic");
            adb.ArgumentCalls.Clear();
            engine.Execute("files", new JsonObject { ["action"] = "push", ["path"] = source, ["dest"] = "/sdcard/Download/quoted\"folder", ["confirm"] = true });
            Assert(adb.ArgumentCalls.Single().Take(2).SequenceEqual(new[] { "push", source }) && adb.ArgumentCalls.Single()[2].StartsWith("/sdcard/Download/quoted\"folder/nexus-", StringComparison.Ordinal), "push argv split");
            adb.ArgumentCalls.Clear();
            engine.Execute("files", new JsonObject { ["action"] = "pull", ["path"] = "/sdcard/Download/quoted\"folder/été 猫.txt", ["dest"] = Path.Join(root, "returned"), ["confirm"] = true });
            Assert(adb.ArgumentCalls.Single().Take(3).SequenceEqual(new[] { "pull", "-a", "/sdcard/Download/quoted\"folder/été 猫.txt" }) && Path.GetDirectoryName(adb.ArgumentCalls.Single()[3]) == Path.Join(root, "returned"), "pull argv split");
            Assert(File.Exists(Path.Join(root, "returned", "été 猫.txt")), "the copy has not its name");
            adb.ArgumentCalls.Clear();
            engine.Execute("files", new JsonObject { ["action"] = "pull", ["path"] = "/sdcard/Recordings/Note 12:30 ?.m4a", ["dest"] = Path.Join(root, "returned"), ["confirm"] = true });
            Assert(File.Exists(Path.Join(root, "returned", "Note 12_30 _.m4a")), "a name Windows refuses was not adapted");
        });
        Test("protected apps refuse local irreversible and anonymous buttons despite confirmation", () =>
        {
            fixture.TargetPackage = "com.revolut.revolut";
            foreach (var label in new[] { "Supprimer définitivement", "" })
            {
                fixture.Label = label;
                adb.Commands.Clear();
                var result = engine.Execute("act", Obj("{\"steps\":[{\"do\":\"tap\",\"target\":\"id:button\",\"confirm\":true,\"accord\":\"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\"}]}"));
                Assert(adb.Inputs.Count == 0 && Text(result).Contains("refused"), "protected irreversible or anonymous input accepted");
            }

            fixture.Label = "Open";
            fixture.TargetPackage = "";
        });
        Test("real process ArgumentList preserves file quotes spaces Unicode and selected device", () =>
        {
            var executable = Environment.ProcessPath ?? throw new Exception("fixture executable unknown");
            var link = new AdbClient(executable) { SelectedSerial = "fixture-device" };
            var arguments = new[] { "--argv-fixture", "pull", "-a", "/sdcard/quo\"ted/été 猫.txt", Path.Join(dir, "destination with spaces", "été 猫.txt") };
            var result = JsonNode.Parse(link.RunAdbArgs(arguments).Stdout)!.AsArray().Select(node => node!.ToString()).ToArray();
            Assert(result.SequenceEqual(new[] { "-s", "fixture-device" }.Concat(arguments)), "process argv was split or reinterpreted");
        });
        Test("outward agreement binds recipient context outside the foreground package", () =>
        {
            fixture.Label = "Send";
            fixture.TargetPackage = "com.example.messenger";
            fixture.ContextPackage = "com.example.messenger";
            fixture.Context = "recipient A";
            adb.Commands.Clear();
            var request = Obj("{\"steps\":[{\"do\":\"tap\",\"target\":\"id:button\",\"confirm\":true}]}");
            var proposal = engine.Execute("act", request);
            var token = Regex.Match(Text(proposal), @"accord=([a-f0-9]{48})").Groups[1].Value;
            Assert(token.Length == 48, "proposal absent");
            fixture.Context = "recipient B";
            request["steps"]![0]!["accord"] = token;
            engine.Execute("act", request);
            Assert(adb.Inputs.Count == 0, "old agreement applied to changed split-screen recipient");
            fixture.Label = "Open";
            fixture.TargetPackage = "";
            fixture.ContextPackage = "";
            fixture.Context = "recipient A";
        });
        Test("warm phone status uses one fresh identity-bound ADB batch and no UI/helper read", () =>
        {
            var phone = new FakePhone();
            var link = new FakeAdb(phone);
            link.PickDevice();
            var query = new CountingQuery(phone);
            var statusEngine = new NativeEngine(link, query, Path.Join(dir, "batch-status"), () => new FakeControl(phone));
            link.Commands.Clear();
            statusEngine.Execute("phone", new());
            Assert(query.Screens == 0 && link.Commands.Count == 1 && link.Commands[0].Contains("@@NEXUS-STATUS@@") && link.Commands[0].Contains("ro.serialno") && link.Commands[0].Contains("boot_id"), "phone fetched UI or repeated identity/status processes");
        });
        Test("operation identity is released before shutdown can restore another phone", () =>
        {
            var phone = new FakePhone();
            var link = new FakeAdb(phone);
            var root = Path.Join(dir, "scope-identity");
            var runtime = new NativeEngine(link, phone, root, () => new FakeControl(phone));
            runtime.Execute("phone", new());
            File.WriteAllText(Path.Join(root, "awake.json"), new JsonObject { ["active"] = true, ["phone"] = "fixture-hardware", ["serial"] = "127.0.0.1:12345", ["original"] = 30000, ["last"] = 0, ["pid"] = Environment.ProcessId }.ToJsonString());
            link.Hardware = "other-physical-phone";
            link.Commands.Clear();
            runtime.Shutdown();
            Assert(link.Commands.Any(command => command.Contains("ro.serialno")) && !link.Commands.Any(command => command.Contains("'settings' 'put'")), "operation proof leaked into unrelated shutdown restoration");
        });
        Test("phone recovers a lost Wi-Fi transport once to the same phone over USB", () =>
        {
            var phone = new FakePhone();
            var link = new FakeAdb(phone) { DeviceSerial = "fixture-usb", SelectedSerial = "192.0.2.44:5555", LoseFirstStatus = true };
            var runtime = new NativeEngine(link, phone, Path.Join(dir, "phone-reconnect"), () => new FakeControl(phone));
            var result = runtime.Execute("phone", new());
            Assert(link.StatusReads == 2 && link.Picked && result["structuredContent"]?["serial"]?.ToString() == "fixture-usb" && result["structuredContent"]?["transport"]?.ToString() == "usb" && link.Inputs.Count == 0, "status reconnection absent, repeated, foreign or injected input");
        });
        Test("phone does not retry or adopt a mismatching hardware status sample", () =>
        {
            var phone = new FakePhone();
            var link = new FakeAdb(phone) { SelectedSerial = "192.0.2.44:5555", Hardware = "foreign-hardware" };
            var runtime = new NativeEngine(link, phone, Path.Join(dir, "phone-foreign"), () => new FakeControl(phone));
            Assert(Throws(() => runtime.Execute("phone", new()), "identity changed") && link.StatusReads == 1 && !link.Picked && link.Inputs.Count == 0, "foreign status triggered reconnect/adoption");
        });
    }
}


sealed class FakePhone : IAndroidQuery
{
    public string Label = "Open", Context = "recipient A", FieldText = "input", Package = "com.example.app";
    public string TargetPackage = "", ContextPackage = "", OverlayXml = "", Clipboard = "Original clipboard";
    public bool Changed, ChangeOnInput, Password, Checked, Selected, FailPaste, HintWhenEmpty;
    public int Pastes, Releases;
    public byte[]? Picture;
    public void Release() => Releases++;
    public readonly List<Dictionary<string, string>> ToastRows = [];
    public readonly List<(string Package, string Text)> ToastsOnInput = [];

    private static string Flag(bool value) => value.ToString().ToLowerInvariant();

    public NativeScreen Screen(bool image)
    {
        var emptyField = HintWhenEmpty && FieldText.Length == 0;
        var fieldText = System.Security.SecurityElement.Escape(emptyField ? "Search here" : FieldText).Replace("\n", "&#10;");
        var xml = "<hierarchy>"
            + $"<node text='{(Changed ? "After" : Label)}' resource-id='button' class='android.widget.Button'"
            + $" package='{(TargetPackage.Length > 0 ? TargetPackage : Package)}' bounds='[100,200][200,280]' enabled='true' clickable='true'/>"
            + $"<node text='{Context}' resource-id='context' class='android.widget.TextView'"
            + $" package='{(ContextPackage.Length > 0 ? ContextPackage : Package)}' bounds='[0,0][100,50]' enabled='true'"
            + $" checked='{Flag(Checked)}' selected='{Flag(Selected)}'/>"
            + $"<node text='{fieldText}' showing-hint='{Flag(emptyField)}' resource-id='field' class='android.widget.EditText'"
            + $" package='{Package}' bounds='[100,300][400,380]' enabled='true' editable='true' password='{Flag(Password)}' focused='true'/>"
            + $"{OverlayXml}</hierarchy>";
        return new($"mCurrentFocus=Window{{token u0 {Package}/.Main}}\nmWakefulness=Awake\nisKeyguardShowing=false", xml, 1080, 1920, image ? Picture : null);
    }

    public List<Dictionary<string, string>> Query(string uri, string projection = "", string where = "", string sort = "") => [];

    public List<Dictionary<string, string>> Toasts(long after) => ToastRows.Where(t => long.Parse(t["seq"], CultureInfo.InvariantCulture) > after).ToList();

    public void Input()
    {
        foreach (var (package, text) in ToastsOnInput)
            ToastRows.Add(new() { ["seq"] = (ToastRows.Count + 1).ToString(CultureInfo.InvariantCulture), ["package"] = package, ["text"] = text, ["age_ms"] = "10" });
    }
}
sealed class FakeAdb(FakePhone phone) : AdbClient("fake-adb.exe", ConnectionFixtureState.New())
{
    public readonly List<string> Commands = [];
    public readonly List<string[]> ArgumentCalls = [];
    public bool FailInput;
    public string VideoRemote = "", Hardware = "fixture-hardware", DeviceSerial = "127.0.0.1:12345";
    public string WindowDump = "mCurrentFocus=Window{x u0 com.example.app/.Main}";
    public string Release = "17", SecurityPatch = "", WirelessDebugging = "", PlaySystemUpdate = "", HostAdb = "37.0.1";
    public int StatusReads;
    public bool LoseFirstStatus;
    public bool VideoStopped, HideUntilPicked, Picked;

    public List<string> Inputs => Commands.Where(c => c.StartsWith("'input'", StringComparison.Ordinal)).ToList();

    public override List<DeviceInfo> GetDevices() => HideUntilPicked && !Picked ? [] : [new(DeviceSerial, "device", "Fake", !AdbClient.IsWirelessSerial(DeviceSerial))];

    public override bool EnsureDevice() => PickDevice()?.State == "device";
    public override DeviceInfo? PickDevice()
    {
        Picked = true;
        SelectedSerial = DeviceSerial;
        return GetDevices()[0];
    }
    public override string Shell(string command, int timeoutMs = 15000)
    {
        Commands.Add(command);
        if (command.Contains("@@NEXUS-STATUS@@"))
        {
            StatusReads++;
            if (LoseFirstStatus)
            {
                LoseFirstStatus = false;
                ConnectionLost(SelectedSerial);
                throw new IOException("fixture transport lost");
            }
        }
        if (command.Contains("@@NEXUS-STATUS@@"))
            return string.Join("@@NEXUS-STATUS@@", new[] { Hardware, "Fake", "17", "00000000-0000-0000-0000-000000000001", phone.Screen(false).State, "(current): deviceLocked=0", phone.Screen(false).State });
        if (command == "dumpsys window")
            return Windows.Behind(WindowDump);
        if (command == "ps -A -o PID,ARGS" && VideoRemote.Length > 0)
            return (VideoStopped ? "" : "31415 screenrecord --time-limit 1 " + VideoRemote + "\n") + "31416 sh -c screenrecord --time-limit 1 " + VideoRemote + "\n31417 screenrecord --time-limit 180 /some-other-file.mp4";
        if (command == "kill -2 31415")
        {
            VideoStopped = true;
        }
        if (command.StartsWith("'input'", StringComparison.Ordinal))
        {
            if (FailInput)
                throw new IOException("ADB transport lost after input; unknown effect");
            phone.Input();
            if (phone.ChangeOnInput)
            {
                phone.Changed = true;
            }

            if (command.Contains("'keyevent' '67'"))
                phone.FieldText = "";
        }
        if (command.Contains("'pm' 'list' 'packages'"))
            return "package:com.example.app\npackage:com.android.settings\n";
        if (command.Contains("ro.serialno"))
            return Hardware;
        if (command.Contains("wifi_on"))
            return "1";
        if (command.Contains("ro.product.model"))
            return "Fake";
        if (command.Contains("ro.build.version.security_patch"))
            return SecurityPatch;
        if (command.Contains("adb_wifi_enabled"))
            return WirelessDebugging;
        if (command.Contains("com.google.android.modulemetadata"))
            return "    versionName=" + PlaySystemUpdate + "\n";
        if (command.Contains("ro.build.version.release"))
            return Release;
        if (command.Contains("dumpsys") && command.Contains("trust"))
            return "(current): deviceLocked=0";
        if (command.Contains("list-app-functions"))
            return "{\"com.example.app\":[{\"AppFunctionStaticMetadata\":{\"functionId\":[\"com.example.Service#findNotes\"],\"schemaName\":[\"findNotes\"],\"enabledByDefault\":[true]}},{\"AppFunctionStaticMetadata\":{\"functionId\":[\"com.example.Service#unknownVerb\"],\"schemaName\":[\"unknownVerb\"],\"enabledByDefault\":[true]}}]}";
        if (command.Contains("execute-app-function"))
            return "answer";
        return "";
    }
    public override (string Stdout, string Stderr) RunHost(string arguments, int timeoutMs = 15000)
    {
        if (arguments != "version" && !arguments.StartsWith("disconnect ", StringComparison.Ordinal))
            throw new Exception("Unexpected host discovery in engine fixture");
        Commands.Add("host:" + arguments);
        return (arguments == "version" ? $"Android Debug Bridge version 1.0.41\r\nVersion {HostAdb}-14910828\r\nInstalled as C:\\fixture\\adb.exe\r\n" : "", "");
    }
    public override (string Stdout, string Stderr) RunAdb(string arguments, int timeoutMs = 15000)
    {
        Commands.Add(arguments);
        return ("", "");
    }
    public override (string Stdout, string Stderr) RunAdbArgs(IReadOnlyList<string> arguments, int timeoutMs = 15000)
    {
        ArgumentCalls.Add(arguments.ToArray());
        Commands.Add(string.Join(" ", arguments));
        if (arguments[0] == "pull" && arguments[1] == "-a")
            File.WriteAllText(arguments[3], "synthetic");
        return ("", "");
    }
}
sealed class FakeControl(FakePhone phone) : IPhoneControl
{
    public string Get() => phone.Clipboard;
    public void Set(string text, bool paste)
    {
        phone.Clipboard = text;
        if (paste)
        {
            phone.Pastes++;
            phone.FieldText += text;
            if (phone.FailPaste)
                throw new IOException("ACK lost");
        }
    }
    public void Zoom(int x, int y, int width, int height, bool inward, int amount) { phone.Changed = true; }
    public void Dispose() { }
}
sealed class FakeVideoRecorder(CancellationTokenSource cancel) : IVideoRecorder
{
    public bool HasExited => false;
    public bool WaitForExit(int milliseconds) => true;
    public Task WaitForExitAsync(CancellationToken cancellation)
    {
        cancel.Cancel();
        return Task.FromCanceled(cancellation);
    }
    public void Kill(bool children) { }
    public void Dispose() { }
}

sealed class ConfiguredPhone(JsonObject configuration) : IAndroidQuery
{
    public readonly JsonObject Configuration = configuration;
    public readonly List<JsonObject> QueryCalls = [];
    public string Clipboard = "";
    /// <summary>Set once an input command ran: the screen then shows "xml_after_input" when the fixture gives one.</summary>
    public bool InputSeen;
    /// <summary>Screen reads since the first input: "empty_reads_after_input" of them show an empty tree and no image, like
    /// an app still redrawing right after the phone wakes and its lock screen is lifted.</summary>
    public int ReadsAfterInput;
    public NativeScreen Screen(bool image)
    {
        var redrawing = InputSeen && ReadsAfterInput++ < (Configuration["empty_reads_after_input"]?.GetValue<int>() ?? 0);
        if (InputSeen && Configuration["link_lost_on_input"]?.GetValue<bool>() == true)
            throw new IOException("fixture: phone helper unreachable");
        return new(
            (InputSeen ? Configuration["state_after_input"]?.ToString() : null) ?? Configuration["state"]?.ToString() ?? "mCurrentFocus=Window{fixture u0 com.example.app/.Main}\nmWakefulness=Awake\nisKeyguardShowing=false",
            redrawing ? "<hierarchy/>" : (InputSeen ? Configuration["xml_after_input"]?.ToString() : null) ?? Configuration["xml"]?.ToString() ?? "<hierarchy/>",
            Configuration["width"]?.GetValue<int>() ?? 1080,
            Configuration["height"]?.GetValue<int>() ?? 1920,
            !redrawing && Configuration["image_base64"] is not null && image ? Convert.FromBase64String(Configuration["image_base64"]!.ToString()) : null);
    }
    /// <summary>"hidden": {xml, xml_after_input, state…}: a phone that can hold a hidden screen, with what stands there. "asleep":
    /// how many gestures it drops before it is awake; "refused": why it opens none.</summary>
    private JsonObject? Unseen => Configuration["hidden"]?.AsObject();
    public readonly List<string> HiddenCalls = [], HiddenNames = [];
    private bool hiddenInput, hiddenOpen;
    private int hiddenAsleep;
    private int hiddenDropped;
    /// <summary>Under "one_holder", as on a phone: the screen that has the app keeps it from the others until it is closed.</summary>
    public string? Holder;
    private bool OneHolder => Unseen!["one_holder"]?.GetValue<bool>() == true;
    /// <summary>Called as a gesture reaches the hidden screen.</summary>
    public Action? HiddenTouched;
    public bool HasHidden => Unseen is not null;
    public string HiddenStart(string name, string package, IReadOnlyList<string> arguments)
    {
        if (Unseen!["refused"]?.ToString() is { } why)
            throw new HiddenUnsupportedException(why);
        if (Unseen["busy"]?.GetValue<bool>() == true)
            throw new HiddenElsewhereException(HiddenNames.FirstOrDefault() ?? "0123456789abcdef", 9);
        if (Unseen["busy_for"]?.GetValue<int>() is > 0 and var tries)
        {
            Unseen["busy_for"] = tries - 1;
            throw new HiddenElsewhereException(HiddenNames.FirstOrDefault() ?? "0123456789abcdef", 9);
        }
        if (OneHolder && Holder is { } other && other != name)
            throw new HiddenElsewhereException(other, 9);
        Holder = name;
        HiddenNames.Add(name);
        HiddenCalls.Add("start " + package + " " + string.Join(' ', arguments));
        hiddenOpen = true;
        return "Starting: Intent";
    }
    public NativeScreen HiddenScreen(string name, bool image)
    {
        if (!hiddenOpen || OneHolder && Holder != name || Unseen!["gone"]?.GetValue<bool>() == true)
            throw new HiddenClosedException();
        return new("mWakefulness=Awake\nisKeyguardShowing=false\nmCurrentFocus=Window{hidden u0 " + (Unseen["package"]?.ToString() ?? "com.example.app") + "/.Main}",
            (hiddenInput ? Unseen["xml_after_input"]?.ToString() : null) ?? Unseen["xml"]?.ToString() ?? "<hierarchy/>", 1080, 2000, null);
    }
    public bool HiddenInput(string name, IReadOnlyList<string> gesture)
    {
        if (hiddenAsleep++ < (Unseen!["asleep"]?.GetValue<int>() ?? 0))
            return false;
        HiddenCalls.Add(string.Join(' ', gesture));
        HiddenTouched?.Invoke();
        if (gesture[0] == "scroll" && hiddenDropped++ < (Unseen["dropped"]?.GetValue<int>() ?? 0))
            throw new HiddenDroppedException();
        if (Unseen["unconfirmed"]?.GetValue<bool>() == true)
            throw new IOException("Phone background screen: the app did not confirm the press, which may have acted");
        hiddenInput = true;
        return true;
    }
    public bool HiddenType(string name, string package, string before, string text)
    {
        HiddenCalls.Add("type " + text);
        HiddenTouched?.Invoke();
        hiddenInput = true;
        return true;
    }
    public void HiddenClose(string name)
    {
        HiddenCalls.Add("close");
        if (OneHolder && Holder != name)
            return;
        Holder = null;
        hiddenOpen = false;
    }
    public List<Dictionary<string, string>> Query(string uri, string projection = "", string where = "", string sort = "")
    {
        QueryCalls.Add(new JsonObject { ["uri"] = uri, ["projection"] = projection, ["where"] = where, ["sort"] = sort });
        var queries = Configuration["queries"]?.AsObject();
        if (queries is null)
            return [];
        var item = queries.FirstOrDefault(p => p.Key == uri || p.Key.EndsWith('*') && uri.StartsWith(p.Key[..^1], StringComparison.Ordinal)).Value;
        return item?.AsArray().OfType<JsonObject>().Select(row => row.ToDictionary(p => p.Key, p => p.Value?.ToString() ?? "")).ToList() ?? [];
    }
}
sealed class ConfiguredAdb(ConfiguredPhone phone) : AdbClient("fixture-adb.exe", ConnectionFixtureState.New())
{
    public readonly List<string> Commands = [];
    public readonly List<string[]> ArgumentCalls = [];
    /// <summary>What adb pull and push do, given their arguments; nothing by default.</summary>
    public Action<string[]>? Copying;
    /// <summary>A command holding these words finds the link lost.</summary>
    public string? LostOn;
    /// <summary>When the phone was last touched, by anyone: what "dumpsys power" says.</summary>
    public Func<DateTimeOffset>? Touched;
    public string Serial = "fixture-device";
    public override List<DeviceInfo> GetDevices() => [new(Serial, "device", "Fixture Phone", true)];
    public override bool EnsureDevice() => PickDevice()?.State == "device";
    public override DeviceInfo? PickDevice()
    {
        SelectedSerial = Serial;
        return GetDevices()[0];
    }
    public override string Shell(string command, int timeoutMs = 15000)
    {
        Commands.Add(command);
        if (LostOn is { } words && command.Contains(words, StringComparison.Ordinal))
            throw new IOException("Link to the phone lost: nothing sent");
        if (Touched is { } touched && command.Contains("lastUserActivityTime", StringComparison.Ordinal))
            return $"lastUserActivityTime=1 ({(long)(DateTimeOffset.UtcNow - touched()).TotalMilliseconds} ms ago)";
        if (command.Contains("@@NEXUS-STATUS@@"))
        {
            var values = phone.Configuration["shell"]?.AsObject();
            string Value(string key, string fallback) => values?[key]?.ToString() ?? fallback;
            var state = phone.Screen(false).State;
            return string.Join("@@NEXUS-STATUS@@", new[] { "fixture-hardware", Value("getprop ro.product.model", "Fixture Phone"), Value("getprop ro.build.version.release", "17"), Value("cat /proc/sys/kernel/random/boot_id", "00000000-0000-0000-0000-000000000001"), state, Value("dumpsys trust", "(current): deviceLocked=0"), state });
        }
        var normalized = command.Replace("'", "");
        if (normalized.StartsWith("input ", StringComparison.Ordinal) || normalized.Contains("input motionevent", StringComparison.Ordinal))
        {
            phone.InputSeen = true;
            // "link_lost_on_input": the cable or the Wi-Fi drops while the gesture is being sent.
            if (phone.Configuration["link_lost_on_input"]?.GetValue<bool>() == true)
                throw new TimeoutException("ADB command timed out after 15000ms; input outcome may be unknown");
        }
        if (phone.InputSeen && normalized.Contains("dumpsys trust", StringComparison.Ordinal) && phone.Configuration["trust_after_input"] is { } trustAfter)
            return trustAfter.ToString();
        var mapping = phone.Configuration["shell"]?.AsObject();
        if (mapping is not null)
        {
            foreach (var pair in mapping)
                if (normalized.Contains(pair.Key, StringComparison.Ordinal))
                    return pair.Value?.ToString() ?? "";
        }
        return "";
    }
    public override (string Stdout, string Stderr) RunAdb(string arguments, int timeoutMs = 15000)
    {
        Commands.Add(arguments);
        return ("", "");
    }
    public override (string Stdout, string Stderr) RunAdbArgs(IReadOnlyList<string> arguments, int timeoutMs = 15000)
    {
        ArgumentCalls.Add(arguments.ToArray());
        Commands.Add(string.Join(" ", arguments));
        Copying?.Invoke([.. arguments]);
        return ("", "");
    }
    public override byte[] ExecOut(string command, int timeoutMs = 15000)
    {
        Commands.Add(command);
        var mapping = phone.Configuration["exec_out"]?.AsObject();
        if (mapping is not null)
        {
            foreach (var pair in mapping)
                if (command.Replace("'", "").Contains(pair.Key, StringComparison.Ordinal))
                    return Convert.FromBase64String(pair.Value!.ToString());
        }

        throw new IOException("Fixture binary response not provided for " + command);
    }
}
sealed class ConfiguredControl(ConfiguredPhone phone) : IPhoneControl
{
    public string Get() => phone.Clipboard;
    public void Set(string text, bool paste) => phone.Clipboard = text;
    public void Zoom(int x, int y, int width, int height, bool inward, int amount) { }
    public void Dispose() { }
}

sealed class ControlledRecorder(FakeAdb adb) : IVideoRecorder
{
    public bool HasExited => adb.VideoStopped;
    public bool WaitForExit(int milliseconds) => HasExited;
    public Task WaitForExitAsync(CancellationToken cancellation) => Task.CompletedTask;
    public void Kill(bool children) => adb.VideoStopped = true;
    public void Dispose() { }
}

static class ConnectionFixtureState
{
    public static string New()
    {
        var folder = Path.Join(TestPaths.Root, "contract-fixtures", "connection-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Join(folder, "wifi.json");
        File.WriteAllText(path, "{\"serialno\":\"fixture-hardware\",\"boot_id\":\"00000000-0000-0000-0000-000000000001\"}");
        return path;
    }
}
sealed class CountingQuery(IAndroidQuery inner) : IAndroidQuery
{
    public int Screens;
    public NativeScreen Screen(bool image)
    {
        Screens++;
        return inner.Screen(image);
    }
    public List<Dictionary<string, string>> Query(string uri, string projection = "", string where = "", string sort = "") => inner.Query(uri, projection, where, sort);
}
