using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NexusAndroid;

/// <summary>`NexusAndroid.exe --hook antigravity`: the Stop hook of the Antigravity plugin, whose hooks can only start a program. Tells the
/// service that the turn of a conversation is over, by its id alone: what else the hook is given (the last message of the user, the folders)
/// is neither sent nor written. Antigravity waits for it: a service that does not answer is left after a second. The answer
/// it reads is that of scripts\turn-ended.cmd, whatever the engine installed here says.</summary>
internal static class TurnHook
{
    internal static readonly Uri Service = new("http://127.0.0.1:16180/hook");

    public static async Task<int> RunConsoleAsync()
    {
        using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        await RunAsync(input, Service, McpServer.ConfiguredToken());
        return 0;
    }

    internal static async Task RunAsync(TextReader input, Uri service, string? token)
    {
        try
        {
            if (EndedConversation(await input.ReadToEndAsync()) is not { } conversation)
                return;
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(1) };
            using var request = new HttpRequestMessage(HttpMethod.Post, service) { Content = new StringContent(NativeEngine.TurnEnded(conversation).ToJsonString(), Encoding.UTF8, "application/json") };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var answer = await http.SendAsync(request);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or FormatException) { /* the 30 s and the 20 minutes of the phone stay the rule */ }
    }

    /// <summary>The conversation whose turn is over: not that of a sub-agent, nor one that still has something at work in the background.</summary>
    internal static string? EndedConversation(string told)
    {
        try
        {
            return JsonNode.Parse(told) is JsonObject said && said["fullyIdle"]?.ToJsonString() == "true"
                && said["conversationId"]?.ToString() is { Length: > 0 } conversation && said["rootConversationId"]?.ToString() == conversation ? conversation : null;
        }
        catch (JsonException) { return null; }
    }
}
