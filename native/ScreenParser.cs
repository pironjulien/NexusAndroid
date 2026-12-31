using System.Globalization;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NexusAndroid;

public sealed record UiElement(
    string Id,
    string Text,
    string ContentDesc,
    string ClassName,
    string PackageName,
    int Left,
    int Top,
    int Right,
    int Bottom,
    int CenterX,
    int CenterY,
    bool Clickable,
    bool Scrollable,
    bool Enabled,
    bool Focused,
    bool IsPassword,
    bool Editable = false,
    bool Checked = false,
    bool LongClickable = false,
    string RawText = "",
    string ResourceId = "",
    string RawDescription = "",
    bool IsOcr = false,
    string ZPath = "",
    bool Selected = false,
    bool ShowingHint = false,
    bool Checkable = false,
    string State = "",
    int Web = -1,
    // 0: the active window; above: the windows over it, from the lowest.
    int Window = 0,
    // The app of a window that is not the active one's.
    string Other = "",
    // The frame of the parent that holds this element and one other, when this one holds nothing.
    string Pair = "",
    // One of the replies Android suggests on a notification: pressed, it is sent.
    bool SuggestedReply = false,
    // All the text of the field is selected, as the phone helper reads it.
    bool AllSelected = false,
    // The frames of what a scrolling container holds, when it says nothing and takes no press itself.
    string Holds = ""
)
{
    /// <summary>A finger there goes through: a sheet's container is as large as the screen, its sheet is not (Google Maps, whose
    /// search field stands under it).</summary>
    public bool LetsThrough(int x, int y) => Holds.Length > 0 && Holds.Split(' ').Select(ScreenParser.ParseBounds).All(b => x < b.Left || x >= b.Right || y < b.Top || y >= b.Bottom);
    public bool IsAt(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom && !LetsThrough(x, y);
}

public static class ScreenParser
{
    private static readonly Regex BoundsRegex = new(@"\[(\d+),(\d+)\]\[(\d+),(\d+)\]", RegexOptions.Compiled);
    private static readonly Regex SensitiveKeywordRegex = new(@"\b(password|mot de passe|secret|pin|cvv|otp|code de validation)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <param name="over">What stands over the active window (NativeScreen.Over): menus of the app, notifications, other apps.</param>
    public static List<UiElement> ParseXml(string xmlContent, string over = "")
    {
        var elements = new List<UiElement>();
        Read(xmlContent, elements, "");
        // Without the active window, nothing says what stands over what.
        if (over.Length > 0 && Regex.Match(xmlContent, @"<node\b[^>]*?\spackage=[""']([^""']+)") is { Success: true } active)
            Read(over, elements, active.Groups[1].Value);
        // All that is displayed, hints and states included.
        var words = elements.Select(e => string.Join('\n', e.RawText, e.RawDescription, e.Text, e.ContentDesc, e.State)).ToList();
        var (page, asked, references) = (NativeSafety.HasCodeKeyword(string.Join(' ', words).Replace('\n', ' ')), AsksCode(elements), References(elements));
        // Text by text: "Open source" beside "Code: 482913" is no source code.
        var sourceOnly = page && !NativeSafety.HasCodeKeyword(string.Join(' ', words.Select(NativeSafety.WithoutSourceCode)));
        for (var i = 0; i < elements.Count; i++)
        {
            // Codes arrive in what stands over the app, and the page that waits for one may only draw its words.
            var context = (page || elements[i].Window > 0) && (asked || !NumberOfSender(elements[i]));
            elements[i] = elements[i] with { Text = Masked(elements[i].Text), ContentDesc = Masked(elements[i].ContentDesc), State = Masked(elements[i].State) };
            string Masked(string text) => NativeSafety.MaskCodes(NativeSafety.Mask(text), context, asked, elements[i].Window > 0 ? NativeSafety.NoReference : references, sourceOnly && elements[i].Window == 0);
        }
        return elements;
    }
    /// <summary>NativeSafety.References of a screen and of the lines read on its image: the field of a search or of a message is not
    /// one to sign in with.</summary>
    internal static Regex References(IReadOnlyCollection<UiElement> elements, params IEnumerable<OcrLine> lines) => elements.Any(e => e.IsPassword) ? NativeSafety.NoReference :
        NativeSafety.References(elements.SelectMany(e => new[] { e.RawText, e.RawDescription, e.Text, e.ContentDesc, e.State }).Concat(lines.Select(l => l.Text)), elements.Any(e => e.Editable && !Free(e)));
    /// <summary>A list of messages names a conversation by its number when the sender is not a contact: no code is written there.</summary>
    private static bool NumberOfSender(UiElement e) => e.ResourceId.EndsWith("/conversation_name", StringComparison.Ordinal) && Regex.IsMatch(e.Text, @"\A\+?\d[\d ()-]+\z");
    /// <summary>A window that asks for a code or a password: words that name one, and a field to type in. A search box or the field of a
    /// message asks for none, unless it says so itself: every list of messages has one, and messages speak of codes.</summary>
    internal static bool AsksCode(IEnumerable<UiElement> elements) => elements.GroupBy(e => e.Window).Any(window =>
        window.Any(e => e.IsPassword) || window.Any(e => e.Editable && !Free(e)) && NativeSafety.NamesCode(string.Join(' ', window.Select(e => e.Text + " " + e.RawText + " " + e.ContentDesc + " " + e.State))));
    private static readonly Regex SearchOrCompose = new(@"search|recherch|compose ?(?:r\b|message|mail|area|body)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // The whole hint, not a word of it: "Message", "Text message", "SMS message", "Écrire un message".
    private static readonly Regex MessageField = new(@"^(?:(?:text|sms|rcs|mms|new|your|a|type|write|nouveau|votre|un|écrire) )*message(?: texte| sms| rcs)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // smsOtp, searchOTPBox: a word of an id may start with a capital only.
    private static readonly Regex WordsOfId = new(@"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", RegexOptions.CultureInvariant);
    /// <summary>What a field says of itself, never what is typed in it.</summary>
    private static (string Id, string Hint, string Desc) Named(UiElement field) =>
        (WordsOfId.Replace(field.ResourceId[(field.ResourceId.LastIndexOf('/') + 1)..].Replace('_', ' '), " "), field.ShowingHint ? field.Text.Trim() : "", field.ContentDesc.Trim());
    private static readonly Regex OnlySearches = new(@"\bsearch\b(?! or\b)|\brecherche[rz]?\b(?! ou\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // "Search recipients", "Search for a group", "Search to share": who gets the message is chosen there. "Type to search" is not.
    private static readonly Regex People = new(@"recipient|contact|people|person|friend|member|destinataire|\bamis?\b|membre|\buser|utilisateur|\bgroup|\bchats?\b|\bconversation|\bdiscussion|\bchannel|\bcana(?:l|ux)\b|\bnames?\b|\bnoms?\b|\b(?:send|forward|share)\b|\bto\s*:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // "channel_files.search_bar", "group_media_search": an id that says where the files are, not who gets a message.
    private static readonly Regex ThingsOfPeople = new(@"\b(?:channel|group|chat|conversation|discussion|member|user|contact)s?[ .-]+(?:files?|media|documents?|photos?|pictures?|images?|videos?|links?|attachments?)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    /// <summary>A field where a message, its subject or its recipient may be written: any but one that only searches.</summary>
    internal static bool Composes(UiElement e) => e.Editable && Named(e) is var (id, hint, desc) && (!OnlySearches.IsMatch($"{id} {hint} {desc}") || People.IsMatch($"{ThingsOfPeople.Replace(id, " ")} {hint} {desc}"));
    private static bool Free(UiElement field)
    {
        var (id, hint, desc) = Named(field);
        return !NativeSafety.NamesCode($"{id} {hint} {desc}") && (SearchOrCompose.IsMatch($"{id} {hint} {desc}") || MessageField.IsMatch(hint) || MessageField.IsMatch(desc));
    }
    private static void Read(string xmlContent, List<UiElement> elements, string under)
    {
        if (string.IsNullOrWhiteSpace(xmlContent))
            return;

        try
        {
            var doc = XDocument.Parse(xmlContent);
            foreach (var node in doc.Descendants("node"))
            {
                string text = node.Attribute("text")?.Value ?? "";
                string desc = node.Attribute("content-desc")?.Value ?? "";
                string resId = node.Attribute("resource-id")?.Value ?? "";
                string cls = node.Attribute("class")?.Value ?? "";
                string pkg = node.Attribute("package")?.Value ?? "";
                string bounds = node.Attribute("bounds")?.Value ?? "";
                bool clickable = bool.TryParse(node.Attribute("clickable")?.Value, out bool c) && c;
                bool scrollable = bool.TryParse(node.Attribute("scrollable")?.Value, out bool s) && s;
                bool enabled = !bool.TryParse(node.Attribute("enabled")?.Value, out bool e) || e;
                bool focused = bool.TryParse(node.Attribute("focused")?.Value, out bool f) && f;
                bool isPassword = bool.TryParse(node.Attribute("password")?.Value, out bool p) && p;
                bool editable = node.Attribute("editable")?.Value == "true" || cls.EndsWith("EditText", StringComparison.Ordinal) || cls.EndsWith("AutoCompleteTextView", StringComparison.Ordinal);

                var showingHint = node.Attribute("showing-hint")?.Value == "true";
                var rawText = showingHint ? "" : text;
                var rawDescription = desc;
                var hidden = isPassword || SensitiveKeywordRegex.IsMatch(resId);
                if (hidden)
                {
                    if (!string.IsNullOrEmpty(text))
                        text = "[MASKED]";
                    if (!string.IsNullOrEmpty(desc))
                        desc = "[MASKED]";
                }

                var (left, upper, right, bottom) = ParseBounds(bounds);
                int cx = (left + right) / 2;
                int cy = (upper + bottom) / 2;

                // A window over the app is kept whole: where it says nothing, it still takes the finger.
                var top = under.Length > 0 ? node.AncestorsAndSelf("node").Last() : null;
                // Keep actionable or informative elements
                if (ReferenceEquals(top, node) || clickable || scrollable || editable || !string.IsNullOrWhiteSpace(text) || !string.IsNullOrWhiteSpace(desc))
                {
                    var parent = node.Parent is { } holder && holder.Name == "node" ? holder : null;
                    elements.Add(new UiElement(
                        $"e{elements.Count + 1}",
                        text,
                        desc,
                        cls,
                        pkg,
                        left,
                        upper,
                        right,
                        bottom,
                        cx,
                        cy,
                        clickable,
                        scrollable,
                        enabled,
                        focused,
                        isPassword,
                        editable,
                        node.Attribute("checked")?.Value == "true",
                        node.Attribute("long-clickable")?.Value == "true",
                        rawText,
                        resId,
                        rawDescription,
                        false,
                        (top is null ? "" : $"{90000000 + top.ElementsBeforeSelf("node").Count()}/") + string.Join('/', node.AncestorsAndSelf().Reverse().Where(e => e.Name == "node").Select(e => Math.Max(0, int.TryParse(e.Attribute("drawing-order")?.Value, out var order) ? order : 0).ToString("D8", CultureInfo.InvariantCulture) + ":" + e.ElementsBeforeSelf("node").Count().ToString("D8", CultureInfo.InvariantCulture))),
                        node.Attribute("selected")?.Value == "true",
                        showingHint,
                        node.Attribute("checkable")?.Value == "true",
                        hidden ? "" : node.Attribute("state")?.Value ?? "",
                        int.TryParse(node.Attribute("web")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var web) ? web : -1,
                        top is null ? 0 : top.ElementsBeforeSelf("node").Count() + 1,
                        top?.Attribute("package")?.Value is { } owner && owner != under ? owner : "",
                        parent is null || node.Elements("node").Any() || parent.Elements("node").Count() != 2 ? "" : parent.Attribute("bounds")?.Value ?? "",
                        node.Ancestors("node").Any(a => a.Attribute("resource-id")?.Value.Contains("smart_reply", StringComparison.Ordinal) == true),
                        node.Attribute("all-selected")?.Value == "true",
                        !scrollable || clickable || editable || node.Attribute("web") is not null || node.Attribute("long-clickable")?.Value == "true" || !string.IsNullOrWhiteSpace(text + desc) ? "" : string.Join(' ', node.Elements("node").Select(n => n.Attribute("bounds")?.Value ?? "").Where(b => b.Length > 0))
                    ));
                }
            }
        }
        catch (Exception e) when (e is System.Xml.XmlException or FormatException or OverflowException)
        {
            // Fallback: nothing more on unparseable xml or bounds
        }
    }

    public static (int Left, int Top, int Right, int Bottom) ParseBounds(string boundsStr)
    {
        var m = BoundsRegex.Match(boundsStr ?? "");
        if (m.Success)
        {
            int l = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            int t = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            int r = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            int b = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
            return (l, t, r, b);
        }
        return (0, 0, 0, 0);
    }

    /// <summary>What the list says an element shows, "" when it says nothing of itself.</summary>
    private static string Label(UiElement el)
    {
        var label = !string.IsNullOrEmpty(el.Text) ? $"\"{el.Text}\"" : !string.IsNullOrEmpty(el.ContentDesc) ? $"desc:\"{el.ContentDesc}\"" : "";
        // The description names what the text does not say ("Mute" on a button showing "12:04"), once.
        if (el.Text.Length > 0 && el.ContentDesc.Length > 0 && !NativeSafety.Comparable(el.Text).Contains(NativeSafety.Comparable(el.ContentDesc), StringComparison.Ordinal))
            label += $" ({el.ContentDesc})";
        // On and off already say what a switch's own state text repeats.
        if (el.State.Length > 0 && !el.Checkable)
            label += (label.Length > 0 ? " " : "") + $"= {el.State}";
        return label;
    }
    /// <summary>An id of the app itself without its package, which the first line of the list gives: "id:" takes both forms.</summary>
    private static string ShortId(UiElement el) =>
        el.PackageName.Length > 0 && el.ResourceId.StartsWith(el.PackageName + ":id/", StringComparison.Ordinal) ? el.ResourceId[(el.PackageName.Length + 4)..] : el.ResourceId;
    /// <summary>The labels of a button that is named by nothing else than the texts it holds (React Native joins them in the name of
    /// the button, then lists each one again): left out of the list only, they stay targets. What a label alone tells stays:
    /// something to press, a state of its own, a glyph with an id ("offline"). A button that says more, or less, than what it
    /// holds keeps all of it.</summary>
    internal static HashSet<string> Repeated(IReadOnlyList<UiElement> elements)
    {
        var repeated = new HashSet<string>();
        var buttons = elements.Where(e => e.Clickable && !e.Scrollable && !e.Editable && !e.IsOcr && e.ZPath.Length > 0 && (e.Text.Length > 0 || e.ContentDesc.Length > 0)).ToList();
        if (buttons.Count == 0)
            return repeated;
        foreach (var held in elements.Where(e => !e.IsOcr && Said(e).Length > 0).Select(e => (Inner: e, Button: buttons.Where(b => b.Window == e.Window && e.ZPath.StartsWith(b.ZPath + "/", StringComparison.Ordinal)).MaxBy(b => b.ZPath.Length)))
                     .Where(p => p.Button is not null).GroupBy(p => p.Button!.Id, p => p))
        {
            var button = held.First().Button!;
            var name = Label(button);
            var left = $" {(name.StartsWith("desc:", StringComparison.Ordinal) ? name[5..] : name)} ";
            var said = new List<UiElement>();
            foreach (var (inner, _) in held.OrderByDescending(p => Said(p.Inner).Length))
            {
                var words = Said(inner);
                for (var at = left.IndexOf(words, StringComparison.Ordinal); at >= 0; at = left.IndexOf(words, at + 1, StringComparison.Ordinal))
                {
                    var end = at + words.Length;
                    if (char.IsLetterOrDigit(words[0]) && char.IsLetterOrDigit(left[at - 1]) || char.IsLetterOrDigit(words[^1]) && char.IsLetterOrDigit(left[end]))
                        continue;
                    left = left[..at] + "\0" + left[end..];
                    said.Add(inner);
                    break;
                }
            }
            if (!left.Any(char.IsLetterOrDigit))
                repeated.UnionWith(said.Where(e => !e.Clickable && !e.LongClickable && !e.Scrollable && !e.Editable && !e.Checkable && !e.Focused && !e.IsPassword && e.State.Length == 0
                    && (e.Text.Length == 0 || e.ContentDesc.Length == 0 || e.Text == e.ContentDesc) && (e.ResourceId.Length == 0 || Said(e).Any(char.IsLetterOrDigit))
                    && e.Enabled == button.Enabled && (button.Selected || !e.Selected)).Select(e => e.Id));
        }
        return repeated;
        static string Said(UiElement e) => (e.Text.Length > 0 ? e.Text : e.ContentDesc).Trim();
    }

    /// <param name="icon">What the icon of an element without a name is called, "" when unknown.</param>
    public static string FormatCompactTree(IEnumerable<UiElement> elements, double scaleX = 1, double scaleY = 1, Func<UiElement, string>? icon = null)
    {
        var sb = new StringBuilder();
        foreach (var el in elements)
        {
            var flags = new List<string>();
            if (el.Clickable)
                flags.Add("click");
            if (el.Scrollable)
                flags.Add("scroll");
            if (el.Focused)
                flags.Add("focus");
            if (el.IsPassword)
                flags.Add("pwd");
            if (el.Checkable)
                flags.Add(el.Checked ? "on" : "off");
            if (el.Selected)
                flags.Add("selected");
            if (!el.Enabled)
                flags.Add("disabled");

            string flagStr = flags.Count > 0 ? $" [{string.Join(",", flags)}]" : "";
            var label = NativeSafety.Mask(Label(el));
            if (icon?.Invoke(el) is { Length: > 0 } drawn)
                label += $"{(label.Length > 0 ? " " : "")}(icon: {drawn})";
            sb.AppendLine($"[{el.Id.TrimStart('e')}] {el.ClassName.Split('.').Last()}{(label.Length > 0 ? " " : "")}{label}{flagStr} @{(int)Math.Round(el.CenterX * scaleX)},{(int)Math.Round(el.CenterY * scaleY)}" + (el.ResourceId.Length > 0 ? $" #{ShortId(el)}" : "") + (el.Other.Length > 0 ? $" (over the app: {el.Other})" : ""));
        }
        return sb.ToString();
    }
}
