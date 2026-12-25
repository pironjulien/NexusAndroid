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
    bool SuggestedReply = false
);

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
        var page = NativeSafety.HasCodeKeyword(string.Join(' ', elements.Select(e => $"{e.RawText} {e.RawDescription} {e.Text} {e.ContentDesc} {e.State}")));
        var asked = AsksCode(elements);
        for (var i = 0; i < elements.Count; i++)
        {
            // Codes arrive in what stands over the app, and the page that waits for one may only draw its words.
            var context = page || elements[i].Window > 0;
            elements[i] = elements[i] with { Text = NativeSafety.MaskCodes(NativeSafety.Mask(elements[i].Text), context, asked), ContentDesc = NativeSafety.MaskCodes(NativeSafety.Mask(elements[i].ContentDesc), context, asked), State = NativeSafety.MaskCodes(NativeSafety.Mask(elements[i].State), context, asked) };
        }
        return elements;
    }
    /// <summary>A window that asks for a code or a password: words that name one, and a field to type in. A search box or the field of a
    /// message asks for none, unless it says so itself: every list of messages has one, and messages speak of codes.</summary>
    internal static bool AsksCode(IEnumerable<UiElement> elements) => elements.GroupBy(e => e.Window).Any(window =>
        window.Any(e => e.IsPassword) || window.Any(e => e.Editable && !Free(e)) && NativeSafety.NamesCode(string.Join(' ', window.Select(e => e.Text + " " + e.RawText + " " + e.ContentDesc + " " + e.State))));
    private static readonly Regex SearchOrCompose = new(@"search|recherch|compose ?(?:r\b|message|mail|area|body)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // The whole hint, not a word of it: "Message", "Text message", "SMS message", "Écrire un message".
    private static readonly Regex MessageField = new(@"^(?:(?:text|sms|rcs|mms|new|your|a|type|write|nouveau|votre|un|écrire) )*message(?: texte| sms| rcs)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // smsOtp, searchOTPBox: a word of an id may start with a capital only.
    private static readonly Regex WordsOfId = new(@"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", RegexOptions.CultureInvariant);
    private static bool Free(UiElement field)
    {
        var (id, hint, desc) = (WordsOfId.Replace(field.ResourceId[(field.ResourceId.LastIndexOf('/') + 1)..].Replace('_', ' '), " "), field.ShowingHint ? field.Text.Trim() : "", field.ContentDesc.Trim());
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
                        node.Ancestors("node").Any(a => a.Attribute("resource-id")?.Value.Contains("smart_reply", StringComparison.Ordinal) == true)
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

    public static string FormatCompactTree(IEnumerable<UiElement> elements, double scaleX = 1, double scaleY = 1)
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
            string label = !string.IsNullOrEmpty(el.Text) ? $"\"{el.Text}\"" : (!string.IsNullOrEmpty(el.ContentDesc) ? $"desc:\"{el.ContentDesc}\"" : el.ClassName);

            // The description names what the text does not say ("Mute" on a button showing "12:04"), once.
            if (el.Text.Length > 0 && el.ContentDesc.Length > 0 && !NativeSafety.Comparable(el.Text).Contains(NativeSafety.Comparable(el.ContentDesc), StringComparison.Ordinal))
                label += $" ({el.ContentDesc})";
            // On and off already say what a switch's own state text repeats.
            if (el.State.Length > 0 && !el.Checkable)
                label += $" = {el.State}";
            label = NativeSafety.Mask(label);
            sb.AppendLine($"[{el.Id.TrimStart('e')}] {el.ClassName.Split('.').Last()} {label}{flagStr} @{(int)Math.Round(el.CenterX * scaleX)},{(int)Math.Round(el.CenterY * scaleY)}" + (el.ResourceId.Length > 0 ? $" #{el.ResourceId}" : "") + (el.Other.Length > 0 ? $" (over the app: {el.Other})" : ""));
        }
        return sb.ToString();
    }
}
