using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;

namespace NexusAndroid.Tests;

/// <summary>The Stop hook of the Antigravity plugin: what it tells the service, and that it never holds or breaks the turn.</summary>
public sealed class TurnHookTests
{
    /// <summary>As the documentation of the app gives it (agy-customizations/docs/hooks.md).</summary>
    private static string Told(string conversation = "c1", string root = "c1", string idle = "true", string reason = "USER_CANCELED") =>
        $$"""{"conversationId": "{{conversation}}", "rootConversationId": "{{root}}", "hookEventName": "Stop", "executionNum": 1, "terminationReason": "{{reason}}", "error": "", "fullyIdle": {{idle}}, "lastUserInput": "a private message", "workspacePaths": ["C:/private"], "transcriptPath": "C:/private/transcript.jsonl"}""";

    public static TheoryData<string, string?> Ends() => new()
    {
        { Told(), "c1" },
        { Told(reason: "MODEL_STOP"), "c1" },
        { Told(conversation: "sub"), null },  // a sub-agent
        { Told(idle: "false"), null },        // something is still at work in the background
        { """{"conversationId": "c1", "rootConversationId": "c1"}""", null },
        { """{"conversationId": "c1", "fullyIdle": true}""", null },
        { "", null },
        { "[]", null },
    };

    [Theory]
    [MemberData(nameof(Ends))]
    public void OnlyTheEndOfAWholeConversationIsOne(string told, string? conversation) => Assert.Equal(conversation, TurnHook.EndedConversation(told));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]  // a service that does not answer
    public async Task TheServiceHearsOfTheConversationAndNothingElse(bool answers)
    {
        var stop = TestContext.Current.CancellationToken;
        using var service = new TcpListener(IPAddress.Loopback, 0);
        service.Start();
        var clock = Stopwatch.StartNew();
        var hook = TurnHook.RunAsync(new StringReader(Told()), new Uri($"http://127.0.0.1:{((IPEndPoint)service.LocalEndpoint).Port}/hook"), "a-token");
        using var client = await service.AcceptTcpClientAsync(stop);
        var said = "";
        var buffer = new byte[4096];
        while (!said.EndsWith('}'))
            said += Encoding.UTF8.GetString(buffer, 0, await client.GetStream().ReadAsync(buffer, stop));
        if (answers)
            await client.GetStream().WriteAsync("HTTP/1.1 204 No Content\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), stop);
        await hook;
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"held for {clock.Elapsed}");
        Assert.StartsWith("POST /hook HTTP/1.1", said, StringComparison.Ordinal);
        Assert.Contains("Authorization: Bearer a-token", said);
        Assert.DoesNotContain("private", said);
        Assert.True(JsonNode.DeepEquals(NativeEngine.TurnEnded("c1"), JsonNode.Parse(said[said.IndexOf("\r\n\r\n", StringComparison.Ordinal)..])), said);
    }

    [Fact]
    public async Task AServiceThatIsNotThereIsNoError()
    {
        using var free = new TcpListener(IPAddress.Loopback, 0);
        free.Start();
        var port = ((IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();
        await TurnHook.RunAsync(new StringReader(Told()), new Uri($"http://127.0.0.1:{port}/hook"), null);
    }

    private static string Plugin(string file, [CallerFilePath] string source = "") => Path.GetFullPath(Path.Join(Path.GetDirectoryName(source)!, "..", "plugin", "antigravity", file));

    /// <summary>The command of hooks.json as Antigravity starts it, by cmd.exe in the folder of the plugin. Nothing here ends a turn: the
    /// service of this PC is told nothing.</summary>
    [Theory]
    [InlineData("", "NexusAndroid.exe")]
    [InlineData(" A&B (x86) ^!100% ;,", "NexusAndroid.exe")]
    [InlineData("", null)]  // no engine on this PC
    [InlineData("", @"C:\Windows\System32\ipconfig.exe")]  // as an engine that does not know --hook: prints its help, here with an error code
    public async Task TheHookAnswersAnEmptyObjectWhateverHappens(string suffix, string? engine)
    {
        var stop = TestContext.Current.CancellationToken;
        var hook = Assert.Single(JsonNode.Parse(File.ReadAllText(Plugin("hooks.json")))!["nexus-android"]!["Stop"]!.AsArray())!;
        Assert.InRange(hook["timeout"]!.GetValue<int>(), 2, 5);
        var home = Path.Join(TestPaths.Root, "hook-" + Guid.NewGuid().ToString("N") + suffix);
        Directory.CreateDirectory(Path.Join(home, ".nexus", "nexus-android"));
        if (engine is not null)
            await File.WriteAllTextAsync(Path.Join(home, ".nexus", "nexus-android", "engine.txt"), Path.Combine(AppContext.BaseDirectory, engine) + "\r\n", stop);
        var start = new ProcessStartInfo("cmd.exe", ["/c", hook["command"]!.ToString()])
        {
            WorkingDirectory = Path.GetDirectoryName(Plugin("hooks.json"))!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        };
        start.Environment["USERPROFILE"] = home;
        using var process = Process.Start(start)!;
        await process.StandardInput.WriteAsync(Told(idle: "false").AsMemory(), stop);
        process.StandardInput.Close();
        var said = await process.StandardOutput.ReadToEndAsync(stop);
        Assert.True(process.WaitForExit(15_000));
        Assert.Equal("{}", said.Trim());
        Assert.Equal(0, process.ExitCode);
    }
}
