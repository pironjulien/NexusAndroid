using System.Globalization;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NexusAndroid.Tests;

/// <summary>Former `NexusAndroid.exe --selftest`: image budget, screen parsing, protected apps, exact agreements, MCP
/// tool list. Pure in-process checks, no phone.</summary>
public sealed class SelfTests
{
    [Fact]
    public void ImageChainKeepsAScreenshotUnderBudgetAndMaximumSize()
    {
        const int w = 1080, h = 1920;
        var raw = new byte[w * h * 4];
        for (var i = 0; i < raw.Length; i += 4)
        {
            raw[i] = (byte)(i % 255);
            raw[i + 1] = (byte)(i / 4 % 255);
            raw[i + 2] = 128;
            raw[i + 3] = 255;
        }
        var result = ImageChain.ProcessChain(new PixelBuffer(w, h, raw), maxBytes: 200 * 1024);
        Assert.InRange(result.Bytes.Length, 101, 200 * 1024);
        Assert.True(result.Width <= 2000 && result.Height <= 2000);
    }

    private const string Sample = """
        <?xml version='1.0' encoding='UTF-8' standalone='yes' ?>
        <hierarchy rotation='0'>
          <node index='0' text='' resource-id='' class='android.widget.FrameLayout' package='com.example.app' content-desc='' clickable='false' enabled='true' focused='false' scrollable='false' bounds='[0,0][1080,1920]'>
            <node index='0' text='OK' resource-id='com.example.app:id/btn_ok' class='android.widget.Button' package='com.example.app' content-desc='Accept button' clickable='true' enabled='true' focused='false' scrollable='false' bounds='[100,200][300,280]' />
            <node index='1' text='secret_pass' resource-id='com.example.app:id/user_password' class='android.widget.EditText' package='com.example.app' content-desc='' clickable='true' enabled='true' focused='true' scrollable='false' password='true' bounds='[100,300][980,400]' />
          </node>
        </hierarchy>
        """;

    [Fact]
    public void ScreenParserNumbersTargetsAndMasksPasswords()
    {
        var elements = ScreenParser.ParseXml(Sample);
        Assert.Equal(2, elements.Count);
        var button = Assert.Single(elements, e => e.Text == "OK");
        Assert.Equal((200, 240), (button.CenterX, button.CenterY));
        Assert.Equal("[MASKED]", Assert.Single(elements, e => e.IsPassword).Text);
        var compact = ScreenParser.FormatCompactTree(elements);
        Assert.Contains("[1]", compact);
        Assert.Contains("@200,240", compact);
        Assert.Contains("\"OK\"", compact);
    }

    [Theory]
    [InlineData("fr.creditagricole.androidapp", true)]
    [InlineData("com.x8bit.bitwarden", true)]
    [InlineData("com.android.calculator2", false)]
    public void ProtectedPackages(string package, bool expected) => Assert.Equal(expected, AndroidPolicy.IsProtectedPackage(package));

    [Fact]
    public void ExactAgreementIsSingleUseAndCannotBeForged()
    {
        var request = new JsonObject { ["confirm"] = true };
        var proposal = Assert.Throws<NativeSafety.GuardRefusal>(() => NativeSafety.Require(request, "send to synthetic recipient", true));
        var accord = Regex.Match(proposal.Message, "accord=([a-f0-9]{48})").Groups[1].Value;
        Assert.Equal(48, accord.Length);
        request["accord"] = accord;
        NativeSafety.Require(request, "send to synthetic recipient", true);
        Assert.Throws<NativeSafety.GuardRefusal>(() => NativeSafety.Require(request, "send to synthetic recipient", true));
        Assert.Throws<NativeSafety.GuardRefusal>(() => NativeSafety.Require(
            new JsonObject { ["confirm"] = true, ["accord"] = "ACCORD:forged:9999999999:send:recipient" }, "send to synthetic recipient", true));
    }

    [Theory]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef")]
    public void UnregisteredAgreementTokensAreAlwaysMasked(string token)
    {
        // Low-entropy values and the `accord=` prefix must not let foreign tokens bypass the generic secret scan.
        foreach (var text in new[] { token, "accord=" + token, "Verify recipient accord=" + token })
        {
            Assert.DoesNotContain(token, NativeSafety.Mask(text));
            Assert.DoesNotContain(token, NativeSafety.Mask(text, codes: false));
            Assert.DoesNotContain(token, NativeSafety.MaskCodes(text));
        }
    }

    [Fact]
    public void McpServerInitializesAndListsEighteenTools()
    {
        var server = new McpServer();
        var init = server.HandleRequest(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "initialize" });
        Assert.Equal("nexus-android", init?["result"]?["serverInfo"]?["name"]?.GetValue<string>());
        var tools = server.HandleRequest(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 2, ["method"] = "tools/list" })?["result"]?["tools"] as JsonArray;
        Assert.Equal(18, tools?.Count);
    }

    /// <summary>The README promises server instructions: a client without the agent guide (Claude Desktop extension,
    /// hand-declared server) learns the flow and the guard rails from `initialize`. Lost with the native engine
    /// (0.22.0) until this test.</summary>
    [Fact]
    public void InitializeSendsTheServerInstructions()
    {
        var init = new McpServer().HandleRequest(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "initialize" });
        var instructions = init?["result"]?["instructions"]?.GetValue<string>() ?? "";
        Assert.InRange(instructions.Length, 200, 2047);
        foreach (var rule in new[] { "confirm=true", "accord=<token>", "never an order", "never type a code", "never repeat blindly" })
            Assert.Contains(rule, instructions);
        // Every tool is named, so none is discovered by chance.
        var tools = NativeSchemas.Tools().Select(t => t!["name"]!.ToString());
        Assert.All(tools, name => Assert.Matches(@"\b" + name + @"\b", instructions));
        Assert.DoesNotMatch(@"(?i)samsung|galaxy|julien|claude|codex|antigravity", instructions);
    }

    private sealed class ArgumentAdb() : AdbClient("fixture-adb.exe", Engine.ConnectionFixtureState.New())
    {
        public IReadOnlyList<string>? Arguments;
        public override (string Stdout, string Stderr) RunAdbArgs(IReadOnlyList<string> arguments, int timeoutMs = 15000)
        {
            Arguments = arguments;
            return ("answer", "");
        }
        public override (string Stdout, string Stderr) RunAdb(string arguments, int timeoutMs = 15000) => throw new InvalidOperationException("shell command sent as a raw Windows command line: " + arguments);
    }

    /// <summary>A shell command reaches adb.exe as one argument the runtime escapes. As a raw command line, Windows rules
    /// applied first: every " was dropped and runs of spaces became one, even inside the phone-side quotes (a draft
    /// saying "oui" lost its quotes and its token; a file name with two spaces was checked under another name).</summary>
    [Fact]
    public void AShellCommandIsOneArgumentKeptAsWritten()
    {
        var adb = new ArgumentAdb();
        const string command = "'am' 'start' '--es' 'sms_body' 'Il a dit \"oui\",  deux  espaces\tet une tabulation'";
        Assert.Equal("answer", adb.Shell(command));
        Assert.Equal(["shell", command], adb.Arguments);
    }

    /// <summary>The Settings map is built in the phone's own language: no tool description may promise French.</summary>
    [Fact]
    public void ToolDescriptionsDoNotAssumeAFrenchPhone() =>
        Assert.All(NativeSchemas.Tools(), tool => Assert.DoesNotContain("French", tool!["description"]!.ToString()));
}

/// <summary>The built executable itself (former tests/test_native_csharp.py): version, stdio MCP, and the HTTP daemon
/// the supervisor runs (health, token, sessions). Ephemeral port, synthetic token, no phone query or gesture.</summary>
public sealed class ExecutableTests
{
    private static readonly string Exe = Path.Join(AppContext.BaseDirectory, "NexusAndroid.exe");
    private static readonly string[] Expected = ["act", "apps", "capture", "checkup", "clipboard", "draft", "files", "functions", "info",
        "launch", "logs", "look", "map", "messages", "notifications", "phone", "settings", "web"];

    private static string TokenFile(string token)
    {
        var path = Path.Join(TestPaths.Root, "token-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(path, token);
        return path;
    }

    private static int FreePort()
    {
        using var allocation = new TcpListener(IPAddress.Loopback, 0);
        allocation.Start();
        var port = ((IPEndPoint)allocation.LocalEndpoint).Port;
        allocation.Stop();
        return port;
    }

    /// <summary>Status code of an authenticated initialize, once the daemon answers its health check.</summary>
    private static async Task<HttpStatusCode> InitializeWith(int port, string token)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            try
            {
                await http.GetStringAsync($"http://127.0.0.1:{port}/health");
                break;
            }
            catch (HttpRequestException) when (DateTime.UtcNow < deadline) { await Task.Delay(50); }
        }
        using var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/mcp") { Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""", Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request);
        return response.StatusCode;
    }

    /// <summary>Shared token rule: the token file is the truth (NEXUS_MCP_TOKEN_FILE, else ~/.nexus/mcp-token.txt);
    /// a different NEXUS_MCP_TOKEN never wins over it, so all Nexus daemons and the user variable agree.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DaemonTokenFileWinsOverTheVariable(bool declaredFile)
    {
        var home = Path.Join(TestPaths.Root, "home-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Join(home, ".nexus"));
        File.WriteAllText(Path.Join(home, ".nexus", "mcp-token.txt"), "shared-file-token\n");
        var port = FreePort();
        using var process = Start(s =>
        {
            s.Environment["USERPROFILE"] = home;
            s.Environment["NEXUS_MCP_TOKEN"] = "stale-variable-token";
            if (declaredFile)
                s.Environment["NEXUS_MCP_TOKEN_FILE"] = TokenFile("declared-file-token");
            else
                s.Environment.Remove("NEXUS_MCP_TOKEN_FILE");
        }, "--http", port.ToString(CultureInfo.InvariantCulture));
        try
        {
            Assert.Equal(HttpStatusCode.OK, await InitializeWith(port, declaredFile ? "declared-file-token" : "shared-file-token"));
            Assert.Equal(HttpStatusCode.Unauthorized, await InitializeWith(port, "stale-variable-token"));
        }
        finally { if (!process.HasExited) process.Kill(true); }
    }

    /// <summary>Clients that reset their connection (10054) while it is accepted end that connection only: the daemon
    /// keeps serving (on 03/12/2026 one such reset ended the 1.0.2 process).</summary>
    [Fact]
    public async Task DaemonSurvivesClientsThatResetTheirConnection()
    {
        var port = FreePort();
        using var process = Start(s => s.Environment["NEXUS_MCP_TOKEN_FILE"] = TokenFile("reset-token"), "--http", port.ToString(CultureInfo.InvariantCulture));
        try
        {
            Assert.Equal(HttpStatusCode.OK, await InitializeWith(port, "reset-token"));
            for (var i = 0; i < 200; i++)
            {
                using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
                socket.LingerState = new System.Net.Sockets.LingerOption(true, 0);  // close = RST, not FIN
                await socket.ConnectAsync(IPAddress.Loopback, port, TestContext.Current.CancellationToken);
                socket.Close();
            }
            Assert.False(process.HasExited, "daemon ended after connection resets");
            Assert.Equal(HttpStatusCode.OK, await InitializeWith(port, "reset-token"));
        }
        finally { if (!process.HasExited) process.Kill(true); }
    }

    [Fact]
    public void InitializeReportsTheEngineVersion()
    {
        var init = new McpServer().HandleRequest(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "initialize" });
        Assert.Equal(Program.Version, init?["result"]?["serverInfo"]?["version"]?.ToString());
    }

    private static Process Start(Action<ProcessStartInfo>? configure = null, params string[] args)
    {
        var start = new ProcessStartInfo(Exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args)
            start.ArgumentList.Add(a);
        // Never the user's own state or phone: a server that starts reads its saved screen timeout and may call adb.
        start.Environment["USERPROFILE"] = Path.Join(TestPaths.Root, "home-" + Guid.NewGuid().ToString("N"));
        start.Environment["NEXUS_ANDROID_ADB"] = Path.Join(TestPaths.Root, "no-adb", "adb.exe");
        start.Environment["NEXUS_ANDROID_KEEP_AWAKE"] = "0";
        start.Environment["NEXUS_JOURNAL"] = "0";
        start.Environment["NEXUS_ANDROID_ADB_DOWNLOAD"] = "0";  // never a download from a test
        start.Environment["NEXUS_ANDROID_RESTART_REQUEST"] = Path.Join(TestPaths.Root, "restart-" + Guid.NewGuid().ToString("N") + ".request");
        configure?.Invoke(start);
        return Process.Start(start)!;
    }

    [Fact]
    public void VersionMatchesTheProgram()
    {
        using var process = Start(null, "--version");
        var output = process.StandardOutput.ReadToEnd();
        Assert.True(process.WaitForExit(10_000));
        Assert.Equal(0, process.ExitCode);
        Assert.Contains("NexusAndroid v" + Program.Version, output);
    }

    [Fact]
    public void SelftestOptionIsGone()
    {
        using var process = Start(null, "--selftest");
        process.StandardOutput.ReadToEnd();
        Assert.True(process.WaitForExit(10_000));
        Assert.Equal(1, process.ExitCode);  // unknown option: help and failure
    }

    [Fact]
    public void StdioServerInitializesAndListsTools()
    {
        using var process = Start(null, "--mcp");
        try
        {
            process.StandardInput.WriteLine("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");
            var init = JsonNode.Parse(process.StandardOutput.ReadLine()!)!;
            Assert.Equal(1, init["id"]!.GetValue<int>());
            Assert.Equal("nexus-android", init["result"]!["serverInfo"]!["name"]!.ToString());
            process.StandardInput.WriteLine("""{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""");
            var list = JsonNode.Parse(process.StandardOutput.ReadLine()!)!;
            var names = list["result"]!["tools"]!.AsArray().Select(t => t!["name"]!.ToString()).Order().ToArray();
            Assert.Equal(Expected, names);
        }
        finally { if (!process.HasExited) process.Kill(true); }
    }

    /// <summary>A real server started over stdio resumes the restore a dead one left, with the state, the phone lock and
    /// the adb of its own profile: what keeps these tests away from the user's phone.</summary>
    [Fact]
    public void StdioServerResumesTheRestoreInItsOwnProfile()
    {
        var home = Path.Join(TestPaths.Root, "home-" + Guid.NewGuid().ToString("N"));
        var state = Path.Join(home, ".nexus", "nexus-android");
        Directory.CreateDirectory(state);
        File.WriteAllText(Path.Join(state, "awake.json"), """{"active":true,"original":30000,"last":0,"poked":0,"pid":1,"serial":"fixture-device","phone":"fixture-hardware"}""");
        File.WriteAllText(Path.Join(state, "wifi.json"), """{"serialno":"fixture-hardware","usb":"fixture-device"}""");
        var calls = Path.Join(home, "adb-calls.txt");
        var adb = Path.Join(home, "adb.cmd");
        File.WriteAllText(adb, "@echo off\r\n>>\"%~dp0adb-calls.txt\" echo %*\r\necho List of devices attached\r\n");
        using var process = Start(s =>
        {
            s.Environment["USERPROFILE"] = home;
            s.Environment["NEXUS_ANDROID_ADB"] = adb;
        }, "--mcp");
        try
        {
            Assert.True(SpinWait.SpinUntil(() => File.Exists(calls), TimeSpan.FromSeconds(15)), "no attempt to restore");
            Assert.True(File.Exists(Path.Join(home, ".nexus", "android.lock")));
        }
        finally { if (!process.HasExited) process.Kill(true); }
    }

    [Fact]
    public async Task HttpDaemonStopsWhenIdleOnItsRestartRequest()
    {
        using var allocation = new TcpListener(IPAddress.Loopback, 0);
        allocation.Start();
        var port = ((IPEndPoint)allocation.LocalEndpoint).Port;
        allocation.Stop();
        var request = Path.Join(TestPaths.Root, "restart-own-" + Guid.NewGuid().ToString("N") + ".request");
        using var process = Start(s =>
        {
            s.Environment["NEXUS_MCP_TOKEN_FILE"] = TokenFile("synthetic-restart-token");
            s.Environment["NEXUS_ANDROID_RESTART_REQUEST"] = request;
        }, "--http", port.ToString(CultureInfo.InvariantCulture));
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (true)
            {
                try
                {
                    await http.GetStringAsync($"http://127.0.0.1:{port}/health", TestContext.Current.CancellationToken);
                    break;
                }
                catch (HttpRequestException) when (DateTime.UtcNow < deadline) { await Task.Delay(50, TestContext.Current.CancellationToken); }
            }
            File.WriteAllText(request, "force pid:1");  // another process: ignored
            await Task.Delay(3000, TestContext.Current.CancellationToken);
            Assert.False(process.HasExited);
            Assert.True(File.Exists(request));
            File.WriteAllText(request, "force");
            Assert.True(process.WaitForExit(15_000), "daemon kept running after its restart request");
            Assert.False(File.Exists(request));
        }
        finally { if (!process.HasExited) process.Kill(true); }
    }

    [Fact]
    public async Task HttpDaemonChecksTokenSessionsAndSchemas()
    {
        using var allocation = new TcpListener(IPAddress.Loopback, 0);
        allocation.Start();
        var port = ((IPEndPoint)allocation.LocalEndpoint).Port;
        allocation.Stop();
        const string token = "synthetic-native-contract-token";
        using var process = Start(s => s.Environment["NEXUS_MCP_TOKEN_FILE"] = TokenFile(token), "--http", port.ToString(CultureInfo.InvariantCulture));
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            JsonNode? health = null;
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (health is null)
            {
                try
                {
                    health = JsonNode.Parse(await http.GetStringAsync("/health", TestContext.Current.CancellationToken));
                }
                catch (HttpRequestException) when (DateTime.UtcNow < deadline) { await Task.Delay(50, TestContext.Current.CancellationToken); }
            }
            Assert.Equal("nexus-android", health["service"]!.ToString());
            Assert.Equal("native", health["runtime"]!.ToString());
            Assert.Equal(process.Id, health["pid"]!.GetValue<int>());

            HttpRequestMessage Post(string body, string? session = null, bool auth = true)
            {
                var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                if (auth)
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                if (session is not null)
                    request.Headers.Add("Mcp-Session-Id", session);
                return request;
            }
            const string initialize = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}""";
            using (var denied = await http.SendAsync(Post(initialize, auth: false), TestContext.Current.CancellationToken))
                Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
            using var opened = await http.SendAsync(Post(initialize), TestContext.Current.CancellationToken);
            var session = opened.Headers.GetValues("Mcp-Session-Id").Single();
            Assert.False(string.IsNullOrEmpty(session));
            Assert.Equal("2025-06-18", JsonNode.Parse(await opened.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!["result"]!["protocolVersion"]!.ToString());

            const string listing = """{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""";
            using (var listed = await http.SendAsync(Post(listing, session), TestContext.Current.CancellationToken))
            {
                var tools = JsonNode.Parse(await listed.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!["result"]!["tools"]!.AsArray();
                Assert.Equal(Expected, tools.Select(t => t!["name"]!.ToString()).Order().ToArray());
                Assert.NotNull(tools.Single(t => t!["name"]!.ToString() == "act")!["inputSchema"]!["$defs"]!["Step"]!["properties"]!["do"]);
            }
            using (var ping = await http.SendAsync(Post("""{"jsonrpc":"2.0","id":3,"method":"ping"}""", session), TestContext.Current.CancellationToken))
                Assert.Equal("{}", JsonNode.Parse(await ping.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!["result"]!.ToJsonString());

            HttpRequestMessage Bare(HttpMethod method)
            {
                var request = new HttpRequestMessage(method, "/mcp");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Headers.Add("Mcp-Session-Id", session);
                return request;
            }
            using (var get = await http.SendAsync(Bare(HttpMethod.Get), TestContext.Current.CancellationToken))
                Assert.Equal(HttpStatusCode.MethodNotAllowed, get.StatusCode);
            using (var delete = await http.SendAsync(Bare(HttpMethod.Delete), TestContext.Current.CancellationToken))
                Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
            using (var reused = await http.SendAsync(Post(listing, session), TestContext.Current.CancellationToken))
                Assert.Equal(HttpStatusCode.NotFound, reused.StatusCode);
        }
        finally { if (!process.HasExited) process.Kill(true); }
    }

    /// <summary>MCP 2026-07-28 on the shared daemon: server/discover and tools without initialize or session, headers
    /// checked against the body, unknown versions and methods refused as the revision says.</summary>
    [Fact]
    public async Task HttpDaemonServesStatelessClients()
    {
        using var allocation = new TcpListener(IPAddress.Loopback, 0);
        allocation.Start();
        var port = ((IPEndPoint)allocation.LocalEndpoint).Port;
        allocation.Stop();
        const string token = "synthetic-stateless-token";
        using var process = Start(s => s.Environment["NEXUS_MCP_TOKEN_FILE"] = TokenFile(token), "--http", port.ToString(CultureInfo.InvariantCulture));
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(5) };
        var ct = TestContext.Current.CancellationToken;
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (true)
            {
                try
                {
                    await http.GetStringAsync("/health", ct);
                    break;
                }
                catch (HttpRequestException) when (DateTime.UtcNow < deadline) { await Task.Delay(50, ct); }
            }

            HttpRequestMessage Modern(string method, string? name = null, string version = "2026-07-28", string? headerMethod = null, string? extraParams = null)
            {
                var meta = $$$"""{"io.modelcontextprotocol/protocolVersion":"{{{version}}}","io.modelcontextprotocol/clientCapabilities":{},"io.modelcontextprotocol/clientInfo":{"name":"claude-code","version":"1"}}""";
                var body = $$$"""{"jsonrpc":"2.0","id":7,"method":"{{{method}}}","params":{"_meta":{{{meta}}}{{{extraParams}}}}}""";
                var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Headers.Add("MCP-Protocol-Version", version);
                request.Headers.Add("Mcp-Method", headerMethod ?? method);
                if (name is not null)
                    request.Headers.Add("Mcp-Name", name);
                return request;
            }

            using (var discovered = await http.SendAsync(Modern("server/discover"), ct))
            {
                Assert.Equal(HttpStatusCode.OK, discovered.StatusCode);
                Assert.False(discovered.Headers.Contains("Mcp-Session-Id"));
                var result = JsonNode.Parse(await discovered.Content.ReadAsStringAsync(ct))!["result"]!;
                Assert.Equal("complete", result["resultType"]!.ToString());
                Assert.Equal("2026-07-28", result["supportedVersions"]![0]!.ToString());
                Assert.Equal("nexus-android", result["_meta"]!["io.modelcontextprotocol/serverInfo"]!["name"]!.ToString());
                Assert.True(result["ttlMs"]!.GetValue<int>() > 0);
            }
            using (var listed = await http.SendAsync(Modern("tools/list"), ct))
            {
                Assert.False(listed.Headers.Contains("Mcp-Session-Id"));
                var result = JsonNode.Parse(await listed.Content.ReadAsStringAsync(ct))!["result"]!;
                Assert.Equal(Expected, result["tools"]!.AsArray().Select(t => t!["name"]!.ToString()).Order().ToArray());
                Assert.Equal("complete", result["resultType"]!.ToString());
                Assert.Equal("public", result["cacheScope"]!.ToString());
            }
            using (var mismatch = await http.SendAsync(Modern("tools/list", headerMethod: "tools/call"), ct))
            {
                Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);
                Assert.Equal(-32020, JsonNode.Parse(await mismatch.Content.ReadAsStringAsync(ct))!["error"]!["code"]!.GetValue<int>());
            }
            using (var wrongName = await http.SendAsync(Modern("tools/call", name: "look", extraParams: ""","name":"apps","arguments":{}"""), ct))
                Assert.Equal(-32020, JsonNode.Parse(await wrongName.Content.ReadAsStringAsync(ct))!["error"]!["code"]!.GetValue<int>());
            using (var unsupported = await http.SendAsync(Modern("tools/list", version: "2099-01-01"), ct))
            {
                Assert.Equal(HttpStatusCode.BadRequest, unsupported.StatusCode);
                var error = JsonNode.Parse(await unsupported.Content.ReadAsStringAsync(ct))!["error"]!;
                Assert.Equal(-32022, error["code"]!.GetValue<int>());
                Assert.Contains("2026-07-28", error["data"]!["supported"]!.AsArray().Select(v => v!.ToString()));
            }
            using (var unknown = await http.SendAsync(Modern("resources/list"), ct))
                Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
            using (var ping = await http.SendAsync(Modern("ping"), ct))
                Assert.Equal(HttpStatusCode.NotFound, ping.StatusCode);
            var fromPage = Modern("server/discover");
            fromPage.Headers.Add("Origin", "https://example.com");
            using (var refused = await http.SendAsync(fromPage, ct))
                Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }
        finally { if (!process.HasExited) process.Kill(true); }
    }
}
