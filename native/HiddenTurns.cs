using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NexusAndroid;

/// <summary>The conversation a call comes from, as its AI app names it. Id: the one whose end of turn gives its screens back. Root: the same,
/// but for a sub-agent of Codex, which has an id of its own and shares the screens of the conversation it works for.</summary>
internal sealed record Conversation(string Id, string Root);

/// <summary>Whose a background screen is, by the root, and who has used it since the end of its own last turn: the conversation and, with
/// Codex, its sub-agents.</summary>
internal sealed record ScreenOwner(string Root, HashSet<string> AtWork);

/// <summary>Which conversation works on which background screen: the conversations of an AI app may share one session here. Each call says whose
/// it is (<see cref="CallerOf"/>), the hooks of the plugins say when a turn ends. Once its turn is over, a screen stays open but is given at
/// once to who asks for its app; the conversation takes it up again by using it. Until then, no other conversation may work there. Once the
/// conversation is over (Claude Code alone says it), it is closed. Without these hooks (a service restarted, a sudden stop), the 30 s and the
/// 20 minutes of the phone stay the rule.</summary>
public sealed partial class NativeEngine
{
    // Read and written by the hooks without the engine's lock: a hook never waits for a call in progress.
    private readonly object turns = new();
    private readonly Dictionary<string, ScreenOwner> owners = [];
    /// <summary>The calls of Claude Code its hook has just announced: the call itself names no conversation.</summary>
    private readonly Dictionary<string, (Conversation By, DateTimeOffset At)> announced = [];
    /// <summary>By conversation of Claude Code, its sub-agents at work.</summary>
    private readonly Dictionary<string, HashSet<string>> agentsAtWork = [];
    /// <summary>Conversations of Claude Code whose turn was cut short while a sub-agent was at work.</summary>
    private readonly HashSet<string> cutShort = [];
    /// <summary>Whose call is in progress; null when its app does not say.</summary>
    internal static readonly AsyncLocal<Conversation?> Caller = new();
    /// <summary>Screens whose conversation has ended its turn, the sub-agents that used them too. Given to the others once nothing waits
    /// there (<see cref="Free"/>).</summary>
    private readonly HashSet<string> leftFree = [];
    /// <summary>Screens that hold a text not sent yet, and those where an action waits for the user's yes: not free.</summary>
    private readonly HashSet<string> unsent = [], asked = [];
    /// <summary>In the call in progress: true once it wrote a text, or was refused for want of the user's yes; false once that was sent, or
    /// done.</summary>
    private bool? leavesUnsent, leavesAsked;

    /// <summary>Whose call this is, from its _meta: Claude Code gives the id its PreToolUse hook has just told, Antigravity its conversation,
    /// Codex the conversation or sub-agent and the conversation at its root.</summary>
    internal Conversation? CallerOf(JsonObject? meta)
    {
        if (Text("claudecode/toolUseId") is { } call)
            lock (turns)
                return announced.TryGetValue(call, out var told) ? told.By : null;
        if (Text("antigravity.google/root_conversation_id") is { } conversation)
            return new(conversation, conversation);
        return Text("threadId") is { } thread ? new(thread, Text("sessionId") ?? thread) : null;
        string? Text(string key) => meta?[key] is JsonValue value && value.TryGetValue<string>(out var text) && text.Length > 0 ? text : null;
    }
    /// <summary>The end of a turn of Codex or Antigravity, in the form of Claude Code: nothing of it is left at work.</summary>
    internal static JsonObject TurnEnded(string conversation) => new() { ["session_id"] = conversation, ["hook_event_name"] = "Stop", ["background_tasks"] = new JsonArray() };

    /// <summary>An event of a conversation, as Claude Code gives it to its hooks. At once: what it returns only ends later, when the screens
    /// of a conversation that is over are closed.</summary>
    internal Task ConversationEvent(JsonObject told)
    {
        if (told["session_id"]?.ToString() is not { Length: > 0 } conversation)
            return Task.CompletedTask;
        var agent = told["agent_id"]?.ToString();
        lock (turns)
        {
            var agents = agentsAtWork.GetValueOrDefault(conversation);
            switch (told["hook_event_name"]?.ToString())
            {
                case "PreToolUse" when told["tool_use_id"]?.ToString() is { Length: > 0 } call:
                    var now = DateTimeOffset.UtcNow;
                    foreach (var old in announced.Where(a => now - a.Value.At > TimeSpan.FromMinutes(10)).Select(a => a.Key).ToList())
                        announced.Remove(old);
                    announced[call] = (new(conversation, conversation), now);
                    // A new turn has begun.
                    if (agent is null)
                        cutShort.Remove(conversation);
                    break;
                // A conversation opened with the plugin of 1.6.13, which told its calls afterwards.
                case "PostToolUse" when ScreenOf(told) is { } opened:
                    owners[opened] = new(conversation, [conversation]);
                    break;
                case "SubagentStart" when agent is not null:
                    if (agents is null)
                        agentsAtWork[conversation] = agents = [];
                    agents.Add(agent);
                    break;
                // Its background_tasks still name the sub-agent that ends. After a turn that ended by itself, another one follows, with its Stop.
                case "SubagentStop" when agent is not null && agents is not null:
                    agents.Remove(agent);
                    if (agents.Count > 0)
                        break;
                    agentsAtWork.Remove(conversation);
                    if (cutShort.Remove(conversation))
                        Leave();
                    break;
                // Its agents in the background may be at work there: the turn that follows their end will tell.
                case "Stop" when agent is null && told["background_tasks"] is JsonArray tasks && !tasks.Any(MayUseAScreen):
                    agentsAtWork.Remove(conversation);
                    cutShort.Remove(conversation);
                    Leave();
                    break;
                // These two never say what is left at work.
                case "Interrupt" or "StopFailure" when agent is null:
                    if (agents is null)
                        Leave();
                    else
                        cutShort.Add(conversation);
                    break;
                // Claude Code may end a conversation at rest and open it again later: an unsent text stays there for the 20 minutes.
                case "SessionEnd":
                    agentsAtWork.Remove(conversation);
                    cutShort.Remove(conversation);
                    var over = Leave();
                    foreach (var name in over)
                        owners.Remove(name);
                    return over.Count == 0 ? Task.CompletedTask : Task.Run(() => CloseLeft(over));
            }
        }
        return Task.CompletedTask;
        List<string> Leave()
        {
            var left = new List<string>();
            foreach (var (name, owner) in owners)
                if ((owner.AtWork.Remove(conversation) || owner.Root == conversation) && owner.AtWork.Count == 0)
                    left.Add(name);
            leftFree.UnionWith(left);
            return left;
        }
    }
    /// <summary>The turn is over there and nothing waits. Judged when the screen is asked for: a turn may be cut short in the middle of the
    /// gesture that leaves a text there, or of the one that sends it.</summary>
    private bool Free(string name)
    {
        lock (turns)
            return leftFree.Contains(name) && !unsent.Contains(name) && !asked.Contains(name);
    }
    /// <summary>A task of Claude Code that may be at work on a screen: a sub-agent, a workflow, a teammate, a call of this server put in the
    /// background. Not a command, a monitor, nor a call of another server (one that waits for a message, for instance).</summary>
    private static bool MayUseAScreen(JsonNode? task) => task?["type"]?.ToString() switch
    {
        "shell" or "monitor" => false,
        "MCP task" => task["server"]?.ToString() is not { Length: > 0 } server || server.Contains("nexus-android", StringComparison.Ordinal),
        _ => true,
    };
    /// <summary>The background screen a call worked on: the one it named, else the one its answer gave.</summary>
    private static string? ScreenOf(JsonObject told)
    {
        if ((told["tool_input"] as JsonObject)?["screen"]?.ToString() is { } given && Regex.IsMatch(given, @"^b[a-z0-9]{6}\z"))
            return given;
        return Texts(told["tool_response"]).Select(t => Regex.Match(t, @"(?i)give screen=\\?""(b[a-z0-9]{6})\\?""")).FirstOrDefault(m => m.Success)?.Groups[1].Value;
        static IEnumerable<string> Texts(JsonNode? node) => node switch
        {
            JsonObject fields => fields.SelectMany(f => Texts(f.Value)),
            JsonArray items => items.SelectMany(Texts),
            JsonValue value when value.GetValueKind() == System.Text.Json.JsonValueKind.String => [value.ToString()],
            _ => [],
        };
    }
    private void CloseLeft(List<string> names)
    {
        lock (gate)
        {
            // Without a selected phone, adb would act on whichever is plugged in.
            if (adb.SelectedSerial is null)
                return;
            foreach (var name in names)
            {
                // In use again meanwhile, or something waits there.
                if (!Free(name))
                    continue;
                CloseScreens(key => key.EndsWith("\0" + name, StringComparison.Ordinal));
                ForgetScreen(name);
            }
        }
    }
    private void ForgetScreen(string name)
    {
        lock (turns)
        {
            leftFree.Remove(name);
            unsent.Remove(name);
            asked.Remove(name);
            owners.Remove(name);
        }
    }
    /// <summary>The call works on this screen: its conversation has it, or has it again. Refused while another is in its turn there.</summary>
    private void TakeUp(string name)
    {
        lock (turns)
        {
            var another = OfAnother(name);
            if (another && !Free(name))
                throw new InvalidOperationException($"The background screen {name} belongs to another conversation: nothing sent. launch(app) opens yours");
            leftFree.Remove(name);
            if (Caller.Value is not { } caller)
                return;
            if (another || !owners.TryGetValue(name, out var owner))
                owners[name] = owner = new(caller.Root, []);
            owner.AtWork.Add(caller.Id);
        }
    }
    /// <summary>The screen is known to be another conversation's. A sub-agent and its conversation share theirs.</summary>
    private bool OfAnother(string name)
    {
        lock (turns)
            return Caller.Value is { } caller && owners.TryGetValue(name, out var owner) && owner.Root != caller.Root;
    }
    private void NoteUnsent()
    {
        if (hidden && hiddenId.Length > 0)
            lock (turns)
            {
                Note(unsent, leavesUnsent);
                Note(asked, leavesAsked);
            }
        leavesUnsent = leavesAsked = null;
        void Note(HashSet<string> waiting, bool? left)
        {
            if (left == true)
                waiting.Add(hiddenId);
            else if (left == false)
                waiting.Remove(hiddenId);
        }
    }
    /// <summary>Starts the app there; taken first from a conversation whose turn is over. That screen is closed, not only emptied, as the phone
    /// itself does after 30 s: its next call must hear so, never press on the page of another.</summary>
    private string StartHidden(string package, string[] intent)
    {
        try
        {
            return query.HiddenStart(HiddenName, package, intent);
        }
        catch (HiddenElsewhereException e) when (LeftFreeAt(e.Holder) is { } name)
        {
            query.HiddenClose(e.Holder);
            ForgetScreen(name);
            // An app may be one of several a link opens, each on a screen of its own.
            return StartHidden(package, intent);
        }
    }
    private string? LeftFreeAt(string holder)
    {
        var name = HiddenOpen().Keys.Where(k => HiddenNameOf(k) == holder).Select(k => k.Split('\0')[^1]).FirstOrDefault();
        return name is not null && Free(name) ? name : null;
    }
}
