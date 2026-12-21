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
    int Web = -1
);

public static class ScreenParser
{
    private static readonly Regex BoundsRegex = new(@"\[(\d+),(\d+)\]\[(\d+),(\d+)\]", RegexOptions.Compiled);
    private static readonly Regex SensitiveKeywordRegex = new(@"\b(password|mot de passe|secret|pin|cvv|otp|code de validation)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static List<UiElement> ParseXml(string xmlContent)
    {
        var elements = new List<UiElement>();
        if (string.IsNullOrWhiteSpace(xmlContent))
            return elements;

        try
        {
            var doc = XDocument.Parse(xmlContent);
            int index = 0;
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

                var (left, top, right, bottom) = ParseBounds(bounds);
                int cx = (left + right) / 2;
                int cy = (top + bottom) / 2;

                // Keep actionable or informative elements
                if (clickable || scrollable || editable || !string.IsNullOrWhiteSpace(text) || !string.IsNullOrWhiteSpace(desc))
                {
                    elements.Add(new UiElement(
                        $"e{++index}",
                        text,
                        desc,
                        cls,
                        pkg,
                        left,
                        top,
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
                        string.Join('/', node.AncestorsAndSelf().Reverse().Where(e => e.Name == "node").Select(e => Math.Max(0, int.TryParse(e.Attribute("drawing-order")?.Value, out var order) ? order : 0).ToString("D8", CultureInfo.InvariantCulture) + ":" + e.ElementsBeforeSelf("node").Count().ToString("D8", CultureInfo.InvariantCulture))),
                        node.Attribute("selected")?.Value == "true",
                        showingHint,
                        node.Attribute("checkable")?.Value == "true",
                        hidden ? "" : node.Attribute("state")?.Value ?? "",
                        int.TryParse(node.Attribute("web")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var web) ? web : -1
                    ));
                }
            }
        }
        catch (Exception e) when (e is System.Xml.XmlException or FormatException or OverflowException)
        {
            // Fallback: return empty on unparseable xml or bounds
        }

        var context = NativeSafety.HasCodeKeyword(string.Join(' ', elements.Select(e => e.RawText + " " + e.RawDescription)));
        for (var i = 0; i < elements.Count; i++)
            elements[i] = elements[i] with { Text = NativeSafety.MaskCodes(NativeSafety.Mask(elements[i].Text), context), ContentDesc = NativeSafety.MaskCodes(NativeSafety.Mask(elements[i].ContentDesc), context), State = NativeSafety.MaskCodes(NativeSafety.Mask(elements[i].State), context) };
        return elements;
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
            sb.AppendLine($"[{el.Id.TrimStart('e')}] {el.ClassName.Split('.').Last()} {label}{flagStr} @{(int)Math.Round(el.CenterX * scaleX)},{(int)Math.Round(el.CenterY * scaleY)}" + (el.ResourceId.Length > 0 ? $" #{el.ResourceId}" : ""));
        }
        return sb.ToString();
    }
}
