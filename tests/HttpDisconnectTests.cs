using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using NexusAndroid.Tests.Engine;

namespace NexusAndroid.Tests;

/// <summary>MCP 2026-07-28 over HTTP: a client that closes its connection cancels its own call, and only that one. The
/// real server listens on the loopback, over a fixture phone whose screen shows "Ready" when the test says so.</summary>
public sealed class HttpDisconnectTests : IDisposable
{
    private const string Token = "disconnect-token";
    private const double SignOfLife = 1;
    private const string Ok = "<node text='OK' content-desc='' resource-id='ok' package='com.example.app' class='android.widget.Button' bounds='[100,1500][500,1600]' enabled='true' clickable='true'/>";
    private const string Ready = "<node text='Ready' content-desc='' resource-id='state' package='com.example.app' class='android.widget.TextView' bounds='[100,200][500,300]' enabled='true'/>";
    private static readonly string[] Variables = ["NEXUS_MCP_TOKEN_FILE", "NEXUS_ANDROID_RESTART_REQUEST"];

    private readonly string folder = Path.Join(TestPaths.Root, "disconnect-" + Guid.NewGuid().ToString("N"));
    private readonly string?[] saved = [.. Variables.Select(Environment.GetEnvironmentVariable)];
    private readonly CancellationTokenSource stop = new();
    private readonly ConfiguredPhone phone;
    private readonly ConfiguredAdb adb;
    private readonly int port;
    private readonly Task running;

    public HttpDisconnectTests()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Join(folder, "token.txt"), Token);
        Environment.SetEnvironmentVariable(Variables[0], Path.Join(folder, "token.txt"));
        Environment.SetEnvironmentVariable(Variables[1], Path.Join(folder, "restart.request"));
        phone = new ConfiguredPhone(new JsonObject { ["xml"] = $"<hierarchy>{Ok}</hierarchy>", ["xml_after_input"] = $"<hierarchy>{Ready}{Ok}</hierarchy>" });
        adb = new ConfiguredAdb(phone);
        using (var free = new TcpListener(IPAddress.Loopback, 0))
        {
            free.Start();
            port = ((IPEndPoint)free.LocalEndpoint).Port;
        }
        running = new McpServer(new NativeEngine(adb, phone, folder, () => new ConfiguredControl(phone))) { SignOfLife = TimeSpan.FromSeconds(SignOfLife) }.RunHttpAsync(port, stop.Token);
    }

    public void Dispose()
    {
        stop.Cancel();
        Assert.True(running.Wait(TimeSpan.FromSeconds(10)), "server still running");
        stop.Dispose();
        for (var i = 0; i < Variables.Length; i++)
            Environment.SetEnvironmentVariable(Variables[i], saved[i]);
    }

    private static CancellationToken Now => TestContext.Current.CancellationToken;
    private bool Tapped => adb.Commands.ToArray().Any(c => c.Replace("'", "").StartsWith("input ", StringComparison.Ordinal));

    /// <summary>A client of its own, its request written on a raw socket: what closing does is the test's choice.</summary>
    private async Task<Socket> Send(string method, string parameters, string name = "", bool streams = false, string meta = "")
    {
        var body = $$$"""{"jsonrpc":"2.0","id":7,"method":"{{{method}}}","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientInfo":{"name":"claude-code","version":"1"}{{{meta}}}},{{{parameters}}}}}""";
        var head = $"POST /mcp HTTP/1.1\r\nHost: 127.0.0.1\r\nAuthorization: Bearer {Token}\r\nMCP-Protocol-Version: 2026-07-28\r\nMcp-Method: {method}\r\n{(name.Length > 0 ? $"Mcp-Name: {name}\r\n" : "")}{(streams ? "Accept: application/json, text/event-stream\r\n" : "")}Content-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n";
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await socket.ConnectAsync(IPAddress.Loopback, port, Now);
        await socket.SendAsync(Encoding.UTF8.GetBytes(head + body), Now);
        return socket;
    }

    /// <summary>An act that waits for "Ready" and then taps OK; returns once the call is waiting.</summary>
    private async Task<Socket> SendWaitThenTap(bool streams = false, string meta = "")
    {
        var socket = await Send("tools/call", """ "name":"act","arguments":{"steps":[{"do":"wait","text":"Ready","timeout":20},{"do":"tap","target":"id:ok"}]}""", "act", streams, meta);
        await Task.Delay(700, Now);
        Assert.False(Tapped, "tapped before the wait ended");
        return socket;
    }

    private static async Task<string> Answer(Socket socket)
    {
        var text = new StringBuilder();
        var buffer = new byte[65536];
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Now);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        while (await socket.ReceiveAsync(buffer, limit.Token) is > 0 and var read)
            text.Append(Encoding.UTF8.GetString(buffer, 0, read));
        return text.ToString();
    }

    [Theory]
    [InlineData(false, false)]  // an orderly close (FIN), what most HTTP clients do to abort
    [InlineData(true, false)]   // a reset
    [InlineData(false, true)]   // the same two once an event stream has started
    [InlineData(true, true)]
    public async Task AClientThatLeavesDuringAWaitSendsNoLaterStep(bool reset, bool streams)
    {
        var socket = await SendWaitThenTap(streams);
        if (reset)
            socket.LingerState = new LingerOption(true, 0);
        socket.Close();
        await Task.Delay(500, Now);
        phone.InputSeen = true;  // the wait would succeed from here on
        await Task.Delay(2000, Now);
        Assert.False(Tapped, "a step was sent for a client that had left");
    }

    /// <summary>A hook of Claude Code waits for no call in progress; without the token, or from a web page, it is refused.</summary>
    [Theory]
    [InlineData(Token, "", "204")]
    [InlineData("other", "", "401")]
    [InlineData(Token, "Origin: https://example.com\r\n", "403")]
    public async Task AHookIsAnsweredAtOnceDuringACall(string token, string header, string status)
    {
        using var call = await SendWaitThenTap();
        const string Body = """{"session_id":"one","hook_event_name":"SessionEnd"}""";
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await socket.ConnectAsync(IPAddress.Loopback, port, Now);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await socket.SendAsync(Encoding.UTF8.GetBytes($"POST /hook HTTP/1.1\r\nHost: 127.0.0.1\r\nAuthorization: Bearer {token}\r\n{header}Content-Length: {Body.Length}\r\n\r\n{Body}"), Now);
        Assert.StartsWith("HTTP/1.1 " + status, await Answer(socket), StringComparison.Ordinal);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"answered after {clock.Elapsed}");
        phone.InputSeen = true;
        await Answer(call);
    }

    [Fact]
    public async Task AClientThatOnlyClosesItsSendingSideStillGetsItsAnswer()
    {
        using var socket = await SendWaitThenTap();
        socket.Shutdown(SocketShutdown.Send);
        await Task.Delay(1500, Now);
        phone.InputSeen = true;
        var answer = await Answer(socket);
        Assert.True(Tapped, answer);
        // Interim responses come before the final one, never inside it.
        Assert.Matches(@"\A(?:HTTP/1\.1 100 Continue\r\n\r\n)+HTTP/1\.1 200 OK\r\n", answer);
        Assert.EndsWith("}", answer, StringComparison.Ordinal);
    }

    /// <summary>Claude drops a call that has answered nothing for 60 s: a file copy has ten minutes.</summary>
    [Fact]
    public async Task AClientThatReadsEventStreamsGetsTheHeadOfItsAnswerBeforeTheEnd()
    {
        using var socket = await SendWaitThenTap(streams: true);
        var head = new byte[4096];
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(Now))
        {
            limit.CancelAfter(TimeSpan.FromSeconds(5));
            var early = Encoding.UTF8.GetString(head, 0, await socket.ReceiveAsync(head, limit.Token));
            Assert.Matches(@"\AHTTP/1\.1 200 OK\r\nContent-Type: text/event-stream\r\n", early);
            Assert.EndsWith("\r\n\r\n", early, StringComparison.Ordinal);
            Assert.DoesNotContain("Content-Length", early);
            Assert.DoesNotContain("Mcp-Session-Id", early);
        }
        Assert.False(Tapped);
        socket.Shutdown(SocketShutdown.Send);  // still reading: the probes are comments of the stream, and the call goes on
        await Task.Delay(1500, Now);
        phone.InputSeen = true;
        var body = await Answer(socket);
        Assert.True(Tapped, body);
        Assert.Matches(@"\A(?::\n\n)+event: message\ndata: \{[^\n]+\}\n\n\z", body);
        Assert.Equal(7, (int)JsonNode.Parse(body[(body.IndexOf("data: ", StringComparison.Ordinal) + 6)..])!["id"]!);
    }

    /// <summary>Claude also drops a call whose stream stays silent for 5 minutes: progress when it gave a token, else comments,
    /// each written whole among the probes of the disconnection watcher, and nothing after the result.</summary>
    [Theory]
    [InlineData(""" ,"progressToken":"copy-1" """, "\"copy-1\"")]
    [InlineData(""" ,"progressToken":42 """, "42")]
    [InlineData("", null)]
    [InlineData(""" ,"progressToken":{"not":"a token"} """, null)]
    public async Task ALongStreamedCallGivesSignsOfLifeBeforeItsResult(string meta, string? token)
    {
        using var socket = await SendWaitThenTap(streams: true, meta);
        if (token is not null)
            socket.Shutdown(SocketShutdown.Send);  // the watcher writes its probes between the notifications
        await Task.Delay(2800, Now);
        phone.InputSeen = true;
        var answer = await Answer(socket);
        var body = answer[(answer.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..];
        Assert.Matches(@"\A(?::\n\n|event: message\ndata: \{[^\n]+\}\n\n)+\z", body);
        var messages = body.Split('\n').Where(l => l.StartsWith("data: ", StringComparison.Ordinal)).Select(l => JsonNode.Parse(l[6..])!).ToArray();
        Assert.Equal(7, (int)messages[^1]["id"]!);
        if (token is null)
        {
            Assert.Single(messages);
            Assert.StartsWith(":\n\n:\n\n", body, StringComparison.Ordinal);
            return;
        }
        var progress = messages[..^1];
        Assert.True(progress.Length >= 2, body);
        Assert.All(progress, p => Assert.Equal("notifications/progress", (string?)p["method"]));
        Assert.All(progress, p => Assert.False(p.AsObject().ContainsKey("id")));
        Assert.All(progress, p => Assert.Equal(token, p["params"]!["progressToken"]!.ToJsonString()));
        var values = progress.Select(p => (double)p["params"]!["progress"]!).ToArray();
        Assert.Equal(values.Distinct().Order(), values);
    }

    /// <summary>The initialize era, through the bridge of Antigravity: the progress goes on to the client, and only the result
    /// counts as the answer.</summary>
    [Fact]
    public async Task TheBridgePassesProgressOnThenTheResult()
    {
        using var output = new MemoryStream();
        using var errors = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        using var bridge = new StdioBridge(new Uri($"http://127.0.0.1:{port}/mcp"), "NexusAndroid", Token, output, errors);
        var relay = bridge.RunAsync(new StringReader("""
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}
            {"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"_meta":{"progressToken":"t"},"name":"act","arguments":{"steps":[{"do":"wait","text":"Ready","timeout":20},{"do":"tap","target":"id:ok"}]}}}
            """));
        await Task.Delay(2800, Now);
        phone.InputSeen = true;
        await relay;
        var lines = Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!).ToArray();
        Assert.Equal("", errors.ToString());
        Assert.True(lines.Length >= 4, $"{lines.Length} lines");
        Assert.Equal(1, (int)lines[0]["id"]!);
        Assert.All(lines[1..^1], l => Assert.Equal("t", (string?)l["params"]!["progressToken"]));
        Assert.Equal(2, (int)lines[^1]["id"]!);
        Assert.NotNull(lines[^1]["result"]);
    }

    [Theory]
    [InlineData("tools/list", """ "x":1""", "", "200 OK")]
    [InlineData("tools/call", """ "name":"look","arguments":{}""", "act", "400 Bad Request")]  // the header names another tool
    public async Task OnlyToolCallsAreStreamed(string method, string parameters, string name, string status)
    {
        using var socket = await Send(method, parameters, name, streams: true);
        Assert.StartsWith($"HTTP/1.1 {status}\r\nContent-Type: application/json\r\n", await Answer(socket), StringComparison.Ordinal);
    }

    /// <summary>The initialize era (Antigravity, its Marketplace bridge): the bridge reads the same stream to its end, and
    /// a client that takes JSON only keeps getting JSON, a failed call included.</summary>
    [Fact]
    public async Task TheBridgeReadsTheStreamAndAJsonClientKeepsJson()
    {
        var service = new Uri($"http://127.0.0.1:{port}/mcp");
        const string call = """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"files","arguments":{"action":"nothing","path":"x"}}}""";
        const string initialize = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}""";
        using var output = new MemoryStream();
        using var errors = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        using (var bridge = new StdioBridge(service, "NexusAndroid", Token, output, errors))
            await bridge.RunAsync(new StringReader(initialize + "\n" + call + "\n"));
        var lines = Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("", errors.ToString());
        Assert.Equal(2, lines.Length);

        using var http = new HttpClient(new HttpClientHandler { UseProxy = false });
        http.DefaultRequestHeaders.Add("Authorization", "Bearer " + Token);
        using var opened = await http.PostAsync(service, new StringContent(initialize, Encoding.UTF8, "application/json"), Now);
        http.DefaultRequestHeaders.Add("Mcp-Session-Id", opened.Headers.GetValues("Mcp-Session-Id").Single());
        async Task<(string? Type, string Body)> Call()
        {
            using var answer = await http.PostAsync(service, new StringContent(call, Encoding.UTF8, "application/json"), Now);
            Assert.Equal(http.DefaultRequestHeaders.GetValues("Mcp-Session-Id"), answer.Headers.GetValues("Mcp-Session-Id"));
            return (answer.Content.Headers.ContentType?.MediaType, await answer.Content.ReadAsStringAsync(Now));
        }
        var json = await Call();
        Assert.Equal("application/json", json.Type);
        Assert.Contains("\"isError\":true", json.Body);
        Assert.Equal(json.Body, lines[1]);
        http.DefaultRequestHeaders.Add("Accept", "application/json, text/event-stream");
        Assert.Equal(("text/event-stream", "event: message\ndata: " + json.Body + "\n\n"), await Call());
    }

    [Fact]
    public async Task AnotherConversationWithTheSameRequestIdCancelsNothing()
    {
        // Two conversations of one AI app share the session key, and both number their requests from the same ids.
        using var first = await SendWaitThenTap();
        using (var second = await Send("notifications/cancelled", """ "requestId":7"""))
            Assert.StartsWith("HTTP/1.1 202", await Answer(second), StringComparison.Ordinal);
        var third = await Send("tools/call", """ "name":"look","arguments":{}""", "look");
        await Task.Delay(200, Now);
        third.Close();
        await Task.Delay(300, Now);
        phone.InputSeen = true;
        Assert.StartsWith("HTTP/1.1 200", await Answer(first), StringComparison.Ordinal);
        Assert.True(Tapped, "the call of another conversation was cancelled");
    }
}
