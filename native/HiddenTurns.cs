using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NexusAndroid;

/// <summary>Which conversation of Claude Code works on which background screen, told by the hooks of its plugin: its conversations share one
/// session here. Once its turn is over, a screen stays open but is given at once to who asks for its app; the conversation takes it up
/// again by using it. Once the conversation is over, it is closed. Without these hooks (another app, a service restarted, a sudden stop), the 30 s
/// and the 20 minutes of the phone stay the rule.</summary>
public sealed partial class NativeEngine
{
    // Read and written by the hooks without the engine's lock: a hook never waits for a call in progress.
    private readonly object turns = new();
    private readonly Dictionary<string, HashSet<string>> conversationScreens = [];
    /// <summary>Screens whose conversation has ended its turn.</summary>
    private readonly HashSet<string> leftFree = [];
    /// <summary>Screens that hold a text not sent yet, and those where an action waits for the user's yes: never left free.</summary>
    private readonly HashSet<string> unsent = [], asked = [];
    /// <summary>In the call in progress: true once it wrote a text, or was refused for want of the user's yes; false once that was sent, or
    /// done.</summary>
    private bool? leavesUnsent, leavesAsked;

    /// <summary>An event of a conversation, as Claude Code gives it to its hooks. At once: what it returns only ends later, when the screens
    /// of a conversation that is over are closed.</summary>
    internal Task ConversationEvent(JsonObject told)
    {
        if (told["session_id"]?.ToString() is not { Length: > 0 } conversation)
            return Task.CompletedTask;
        lock (turns)
        {
            var screens = conversationScreens.GetValueOrDefault(conversation);
            switch (told["hook_event_name"]?.ToString())
            {
                case "PostToolUse" when ScreenOf(told) is { } opened:
                    if (screens is null)
                        conversationScreens[conversation] = screens = [];
                    screens.Add(opened);
                    break;
                // Its agents in the background may be at work there: the turn that follows their end will tell. An interruption that does not
                // say whether one is leaves the 30 s of the phone.
                case "Stop" or "Interrupt" when screens is not null && told["background_tasks"] is JsonArray tasks && tasks.All(t => (t as JsonObject)?["type"]?.ToString() is "shell" or "monitor"):
                    leftFree.UnionWith(screens.Where(Done));
                    break;
                // Claude Code may end a conversation at rest and open it again later: an unsent text stays there for the 20 minutes.
                case "SessionEnd" when screens is not null:
                    conversationScreens.Remove(conversation);
                    var over = screens.Where(Done).ToList();
                    leftFree.UnionWith(over);
                    return over.Count == 0 ? Task.CompletedTask : Task.Run(() => CloseLeft(over));
            }
        }
        return Task.CompletedTask;
        bool Done(string name) => !unsent.Contains(name) && !asked.Contains(name);
    }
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
                // In use again meanwhile.
                lock (turns)
                    if (!leftFree.Contains(name))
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
            foreach (var screens in conversationScreens.Values)
                screens.Remove(name);
        }
    }
    /// <summary>The call works on this screen: its conversation has it again.</summary>
    private void TakeUp(string name)
    {
        lock (turns)
            leftFree.Remove(name);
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
        lock (turns)
            return name is not null && leftFree.Contains(name) ? name : null;
    }
}
