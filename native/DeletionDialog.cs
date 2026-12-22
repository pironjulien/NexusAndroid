using System.Text.RegularExpressions;

namespace NexusAndroid;

/// <summary>A dialog or a sheet that asks to delete for good. Its "OK", "Yes" or "Continue" says nothing by itself, so the
/// button is judged on the question: any button but a refusal then needs confirm=true. A dialog window has a tree of its
/// own and is judged whole; a sheet or a dialog drawn inside a page is the smallest part of the tree around the button that
/// asks the question. A page that only tells it (a trash folder, a mail, a help page) is not one. A question that sends,
/// pays, publishes or calls is found the same way (AnswersOutward) and needs the accord.</summary>
internal static class DeletionDialog
{
    // The shape of a question drawn inside a page: a few texts, a few buttons.
    private const int MostTexts = 14, MostButtons = 8, WordsOfAButton = 5;
    private static readonly TimeSpan MatchTime = TimeSpan.FromMilliseconds(500);
    private static readonly Regex Navigation = new(DeletionWords.Navigation, RegexOptions.CultureInvariant, MatchTime);
    private static readonly Regex Later = new(DeletionWords.Later, RegexOptions.CultureInvariant, MatchTime);
    private static readonly Regex LaterScript = new(DeletionWords.LaterScript, RegexOptions.CultureInvariant, MatchTime);
    private static readonly Regex Held = new(DeletionWords.Held, RegexOptions.CultureInvariant, MatchTime);
    private static readonly Regex HeldScript = new(DeletionWords.HeldScript, RegexOptions.CultureInvariant, MatchTime);
    private static readonly Regex SentenceEnd = new(@"(?<=[.!?…。！？؟])\s*|[\r\n]+", RegexOptions.CultureInvariant, MatchTime);

    private sealed record Words(UiElement Element, List<string> Labels);

    /// <summary>Whether pressing this element answers yes to a question that deletes for good.</summary>
    /// <param name="ownWindow">The foreground window is a dialog: its whole tree is the question.</param>
    internal static bool AnswersYes(List<UiElement> elements, UiElement? target, int width, int height, bool ownWindow)
    {
        if (target is null || target.Editable || target.Checkable)
            return false;
        var policy = SafetyPolicy.Current;
        if (target.IsOcr)
            return DrawnYes(policy, elements, target);
        var (shown, buttons, checks, pressed, label) = Pressed(elements, target, width, height, ownWindow);
        // A text that nothing says can be pressed is a button only when it reads like the answer: "Delete".
        if (pressed is null && (target.Clickable || !label.Any(t => t.IndexOfAny(['?', '？']) < 0 && Short(t) && policy.Deletion(t).Verb)))
            return false;
        if (Refuses(policy, label))
            return false;
        var deletes = label.Any(t => Destroys(policy, t));
        // "Move to the bin": the opposite of a deletion for good, whatever the text says of the bin.
        if (!deletes && label.Any(policy.GoesToBin) && !label.Any(NativeSafety.Local))
            return false;
        var aimed = pressed ?? target;
        var texts = TextsAround(shown, buttons, checks, aimed);
        if (ownWindow)
        {
            var question = Question(policy, texts, buttons, shown, Around.Window);
            // One button under a statement is an information ("The item was deleted for good." OK), not a question.
            return question is { } asked && (buttons.Count > 1 || deletes || asked.Asks);
        }
        var parts = aimed.ZPath.Split('/');
        (int, int) before = (-1, -1);
        for (var depth = parts.Length - 1; depth >= 0; depth--)
        {
            var path = string.Join('/', parts, 0, depth);
            var (some, near) = (texts.Where(e => Inside(e, path)).ToList(), buttons.Where(e => Inside(e, path)).ToList());
            if (some.Count > MostTexts || near.Count > MostButtons)
                return false;
            if ((some.Count, near.Count) == before)
                continue;
            before = (some.Count, near.Count);
            var named = near.Select(b => new Words(b, Labels(b, shown))).ToList();
            var refusals = named.Where(b => b.Labels.Any(t => !Navigation.IsMatch(NativeSafety.Normalize(t))) && Refuses(policy, b.Labels)).ToList();
            var verbs = named.Where(b => !Refuses(policy, b.Labels) && b.Labels.Any(t => Destroys(policy, t))).ToList();
            var all = some.Concat(near).ToList();
            if (all.Count == 0)
                continue;
            var (top, bottom) = (all.Min(e => e.Top), all.Max(e => e.Bottom));
            // A sheet or a small box, or a whole page that asks: a question, and its "no" beside the button.
            var box = bottom - top <= height * 6 / 10 || top >= height / 4;
            if (Question(policy, some, near, shown, box && refusals.Count > 0 ? Around.Box : Around.Page) is not { } asked)
                continue;
            if (!(box ? refusals.Count + verbs.Count > 0 || asked.Asks && near.Count > 1 : asked.Asks && (refusals.Count > 0 || deletes) || refusals.Count > 0 && verbs.Count > 0))
                continue;
            return deletes || !Apart(aimed, [.. asked.Said, .. refusals.Concat(verbs).Select(b => b.Element)], height);
        }
        return false;
    }

    /// <summary>What a press on the target presses, its words, and the controls around it.</summary>
    private static (List<UiElement> Shown, List<UiElement> Buttons, List<UiElement> Checks, UiElement? Pressed, List<string> Label) Pressed(List<UiElement> elements, UiElement target, int width, int height, bool ownWindow)
    {
        var shown = elements.Where(e => !e.IsOcr && e.PackageName == target.PackageName && e.Right > e.Left && e.Bottom > e.Top).ToList();
        // What presses something: the clickable elements that hold no other control (a card or a whole dialog may be
        // clickable too) and are not the shade a tap closes the sheet on.
        var controls = shown.Where(e => e.Clickable || e.Editable || e.Checkable).OrderBy(e => e.ZPath, StringComparer.Ordinal).ToList();
        var buttons = controls.Where((e, i) => e.Clickable && !e.Editable && !e.Checkable && !e.Scrollable && !Outside(e, width, height) && !(i + 1 < controls.Count && Inside(controls[i + 1], e.ZPath))).ToList();
        var checks = controls.Where(e => e.Checkable).ToList();
        // In a dialog window, a long text that can be pressed is the question itself, in a view that takes the touches.
        if (ownWindow)
            buttons.RemoveAll(b => !ReferenceEquals(b, target) && !Labels(b, shown).Any(Short) && Labels(b, shown).Count > 0);
        var pressed = buttons.FirstOrDefault(b => ReferenceEquals(b, target)) ?? (target.Clickable ? null : buttons.FirstOrDefault(b => Inside(target, b.ZPath)));
        var label = pressed is null ? Own(target) : Labels(pressed, shown);
        return (shown, buttons, checks, pressed, label);
    }
    /// <summary>The texts that are neither a control nor a part of one.</summary>
    private static List<UiElement> TextsAround(List<UiElement> shown, List<UiElement> buttons, List<UiElement> checks, UiElement aimed) =>
        shown.Where(e => !e.Editable && !e.Checkable && !ReferenceEquals(e, aimed) && !buttons.Contains(e) && Own(e).Count > 0 && !buttons.Any(b => Inside(e, b.ZPath)) && !checks.Any(c => Inside(e, c.ZPath))).ToList();

    /// <summary>The sentence that a press on this element answers yes to when it sends, pays, publishes or calls ("Send this
    /// message to everyone?"), else "". Read in the dialog window, or in the smallest box of the page that holds the
    /// button, its refusal and that sentence.</summary>
    internal static string AnswersOutward(List<UiElement> elements, UiElement? target, int width, int height, bool ownWindow)
    {
        if (target is null || target.Editable || target.Checkable)
            return "";
        var policy = SafetyPolicy.Current;
        if (target.IsOcr)
        {
            var lines = elements.Where(e => e.IsOcr && !ReferenceEquals(e, target)).Select(e => e.RawText).ToList();
            return lines.Count is > 0 and <= MostTexts ? OutwardQuestion.Find(policy, target.RawText, lines) : "";
        }
        var (shown, buttons, checks, pressed, label) = Pressed(elements, target, width, height, ownWindow);
        if (label.FirstOrDefault(t => Short(t) && OutwardQuestion.Approves(policy, t)) is not { } yes || Refuses(policy, label))
            return "";
        var aimed = pressed ?? target;
        var texts = TextsAround(shown, buttons, checks, aimed);
        string Asks(IEnumerable<UiElement> some) => OutwardQuestion.Find(policy, yes, some.SelectMany(Own).Distinct());
        if (ownWindow)
            return Asks(texts);
        var parts = aimed.ZPath.Split('/');
        for (var depth = parts.Length - 1; depth >= 0; depth--)
        {
            var path = string.Join('/', parts, 0, depth);
            var (some, near) = (texts.Where(e => Inside(e, path)).ToList(), buttons.Where(e => Inside(e, path)).ToList());
            if (some.Count > MostTexts || near.Count > MostButtons)
                return "";
            if (some.Count > 0 && near.Any(b => !ReferenceEquals(b, aimed) && Labels(b, shown) is var words && words.Any(t => !Navigation.IsMatch(NativeSafety.Normalize(t))) && Refuses(policy, words)) && Asks(some) is { Length: > 0 } asked)
                return asked;
        }
        return "";
    }

    /// <summary>A dialog its app draws itself: the question and the buttons are only the lines read on the image.</summary>
    private static bool DrawnYes(SafetyPolicy policy, List<UiElement> elements, UiElement target)
    {
        var lines = elements.Where(e => e.IsOcr).Select(e => e.RawText).ToList();
        return lines.Count is > 1 and <= MostTexts && Short(target.RawText) && !policy.Refuses(target.RawText) && ForGood(policy, [string.Join(' ', lines)], [], Around.Window);
    }

    /// <summary>The texts that ask to delete for good, and whether one of them is a question; null when none does.</summary>
    private static (List<UiElement> Said, bool Asks)? Question(SafetyPolicy policy, List<UiElement> texts, List<UiElement> buttons, List<UiElement> shown, Around around)
    {
        var words = texts.Select(e => new Words(e, Own(e))).ToList();
        if (!ForGood(policy, words.SelectMany(w => w.Labels).Distinct().ToList(), buttons.SelectMany(b => Labels(b, shown)).ToList(), around))
            return null;
        var said = words.Where(w => w.Labels.Any(t => policy.Deletion(t) is { Verb: true } or { Permanence: true } || NativeSafety.Local(t))).ToList();
        return (said.Select(w => w.Element).ToList(), said.Any(w => w.Labels.Any(t => t.IndexOfAny(['?', '？', '؟']) >= 0)));
    }

    /// <summary>What holds the texts: a dialog window, a sheet or a small box with its refusal, or any part of a page.</summary>
    private enum Around { Window, Box, Page }

    // "Delete" and "for good" in one text, or in two when none sends to the bin ("Delete this note?", "This can't be
    // undone."); the verb may be the button's. "Empty the trash?" says both.
    private static bool ForGood(SafetyPolicy policy, List<string> texts, List<string> buttons, Around around)
    {
        var bin = texts.Concat(buttons).Any(t => policy.Deletion(t).Bin);
        // What the bin does later by itself is not the question ("Items in the bin are deleted for good after 30 days").
        // A page says it without naming the bin, which is then its title or its place; a box that asks says it
        // only of "items": "Your account will be deleted for good in 30 days" is what its button does.
        bool BinsOwn(string s) => HappensLater(s) && (bin || around == Around.Page || around == Around.Box && (Held.IsMatch(NativeSafety.Normalize(s)) || SafetyPolicy.OtherScript(s) && HeldScript.IsMatch(SafetyPolicy.Script(s))));
        var kept = texts.Select(t => string.Join(' ', SentenceEnd.Split(t).Where(s => s.EndsWith('?') || s.EndsWith('？') || !BinsOwn(s)))).ToList();
        var said = kept.Select(policy.Deletion).ToList();
        return said.Any(w => w.Verb && w.Permanence)
            || said.Any(w => w.Permanence) && !texts.Any(policy.GoesToBin) && (said.Any(w => w.Verb) || buttons.Any(b => policy.Deletion(b).Verb))
            || kept.Any(t => t.Length <= 40 && NativeSafety.Local(t) && policy.Deletion(t).Bin);
    }

    private static bool HappensLater(string sentence) => Later.IsMatch(NativeSafety.Normalize(sentence)) || SafetyPolicy.OtherScript(sentence) && LaterScript.IsMatch(SafetyPolicy.Script(sentence));
    private static bool Refuses(SafetyPolicy policy, List<string> labels) => labels.Any(policy.Refuses) && !labels.Any(t => Destroys(policy, t) && !policy.Refuses(t));
    /// <summary>A button that deletes, or that refuses to keep ("Don't save").</summary>
    private static bool Destroys(SafetyPolicy policy, string label) => policy.Deletion(label).Verb || SafetyPolicy.Loses(label);
    private static bool Short(string text) => NativeSafety.Comparable(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length is > 0 and <= WordsOfAButton;
    private static bool Inside(UiElement element, string path) => path.Length == 0 || element.ZPath.StartsWith(path + "/", StringComparison.Ordinal);
    /// <summary>The shade around a sheet: a tap on it closes the sheet.</summary>
    private static bool Outside(UiElement e, int width, int height) => e.ResourceId.EndsWith("/touch_outside", StringComparison.Ordinal) || Own(e).Count == 0 && (long)(e.Right - e.Left) * (e.Bottom - e.Top) >= (long)width * height * 6 / 10;
    private static List<string> Own(UiElement e) => new[] { e.RawText.Trim(), e.RawDescription.Trim() }.Where(t => t.Length > 0).Distinct().ToList();
    /// <summary>A button's words: its own, else those drawn inside it.</summary>
    private static List<string> Labels(UiElement button, List<UiElement> shown) =>
        Own(button) is { Count: > 0 } own ? own : shown.Where(e => !ReferenceEquals(e, button) && !e.Editable && (Inside(e, button.ZPath) || e.Left >= button.Left && e.Top >= button.Top && e.Right <= button.Right && e.Bottom <= button.Bottom)).SelectMany(Own).Distinct().ToList();
    /// <summary>A button of the page around the dialog: under another branch of the tree than the question and its answers,
    /// and well away from them on the screen.</summary>
    private static bool Apart(UiElement button, List<UiElement> dialog, int height)
    {
        var path = dialog[0].ZPath.Split('/').SkipLast(1).ToArray();
        foreach (var element in dialog)
            path = path.Zip(element.ZPath.Split('/')).TakeWhile(p => p.First == p.Second).Select(p => p.First).ToArray();
        return !Inside(button, string.Join('/', path)) && (button.Bottom < dialog.Min(e => e.Top) - height / 10 || button.Top > dialog.Max(e => e.Bottom) + height / 10);
    }
}
