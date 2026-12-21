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
        running = new McpServer(new NativeEngine(adb, phone, folder, () => new ConfiguredControl(phone))).RunHttpAsync(port, stop.Token);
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
    private async Task<Socket> Send(string method, string parameters, string name = "")
    {
        var body = $$$"""{"jsonrpc":"2.0","id":7,"method":"{{{method}}}","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientInfo":{"name":"claude-code","version":"1"}},{{{parameters}}}}}""";
        var head = $"POST /mcp HTTP/1.1\r\nHost: 127.0.0.1\r\nAuthorization: Bearer {Token}\r\nMCP-Protocol-Version: 2026-07-28\r\nMcp-Method: {method}\r\n{(name.Length > 0 ? $"Mcp-Name: {name}\r\n" : "")}Content-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n";
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await socket.ConnectAsync(IPAddress.Loopback, port, Now);
        await socket.SendAsync(Encoding.UTF8.GetBytes(head + body), Now);
        return socket;
    }

    /// <summary>An act that waits for "Ready" and then taps OK; returns once the call is waiting.</summary>
    private async Task<Socket> SendWaitThenTap()
    {
        var socket = await Send("tools/call", """ "name":"act","arguments":{"steps":[{"do":"wait","text":"Ready","timeout":20},{"do":"tap","target":"id:ok"}]}""", "act");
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
    [InlineData(false)]  // an orderly close (FIN), what most HTTP clients do to abort
    [InlineData(true)]   // a reset
    public async Task AClientThatLeavesDuringAWaitSendsNoLaterStep(bool reset)
    {
        var socket = await SendWaitThenTap();
        if (reset)
            socket.LingerState = new LingerOption(true, 0);
        socket.Close();
        await Task.Delay(500, Now);
        phone.InputSeen = true;  // the wait would succeed from here on
        await Task.Delay(2000, Now);
        Assert.False(Tapped, "a step was sent for a client that had left");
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
