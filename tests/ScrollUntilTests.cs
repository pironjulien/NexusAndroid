using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NexusAndroid.Tests.Gestures;

/// <summary>scroll with "until", on the scripted phone of the act reports: a list of 60 rows that one notch moves by 900 px.</summary>
public sealed partial class ActReportTests
{
    private const int ListTop = 200, RowHeight = 160;
    /// <summary>The rows shown once scrolled so far; the first and last ones are cut by the edges of the list.</summary>
    private static string Rows(int scrolled, int count = 60, Func<int, string>? name = null, string extra = "clickable='true'")
    {
        scrolled = Math.Min(scrolled, count * RowHeight - (1920 - ListTop));
        return Node("", 0, ListTop, 1080, 1920, "android.widget.ScrollView", "list", "scrollable='true'", inside: string.Concat(Enumerable.Range(0, count)
            .Select(i => (Name: name?.Invoke(i) ?? "Row " + i, Top: ListTop + i * RowHeight - scrolled, Bottom: ListTop + (i + 1) * RowHeight - scrolled))
            .Where(r => r.Bottom > ListTop && r.Top < 1920)
            .Select(r => Node(r.Name, 0, Math.Max(ListTop, r.Top), 1080, Math.Min(1920, r.Bottom), "android.widget.TextView", "row", extra))));
    }

    [Fact]
    public void AScrollReachesAnElementInOneStepAndTheNextOnePressesIt()
    {
        var (engine, _, adb, _) = Start((inputs, _) => Screen(Page, Rows(inputs * 900)));
        var report = Act(engine, """[{"do": "scroll", "until": "Row 41"}, {"do": "tap", "target": "Row 41"}]""");
        Assert.Contains("✓ scroll: \"Row 41\" found, TextView \"Row 41\", after 6 notches down", report);
        Assert.Equal(7, adb.Sent.Count());
        Assert.Equal($"input tap 540 {ListTop + 41 * RowHeight - 6 * 900 + RowHeight / 2}", adb.Sent.Last());
        // Already there: nothing is sent.
        adb.Commands.Clear();
        var (still, _, none, _) = Start((_, _) => Screen(Page, Rows(0)));
        Assert.Contains("already on the screen", Act(still, """[{"do": "scroll", "until": "Row 3"}]"""));
        Assert.Empty(none.Sent);
    }

    [Fact]
    public void AScrollUntilStopsAtTheEndOfTheListWhateverMovesElsewhere()
    {
        // A clock outside the list changes at every read.
        var reads = 0;
        var (engine, _, adb, _) = Start((inputs, _) => Screen(Page, Node($"{reads++} s", 0, 0, 1080, 100, "android.widget.TextView", extra: ""), Rows(inputs * 900, 20)));
        var report = Act(engine, """[{"do": "scroll", "until": "Nowhere"}, {"do": "tap", "target": "Row 19"}]""");
        Assert.Contains("Scrolled 4 notches down, then:", report);
        Assert.Contains("✗ scroll: \"Nowhere\" not found: end of the list (down)", report);
        Assert.Contains("1 later step(s) not run", report);
        Assert.Equal(4, adb.Sent.Count());  // the last two moved nothing
        var (fixedPage, _, once, _) = Start((_, _) => Screen(Page, Open));
        Assert.Contains("nothing moved", Act(fixedPage, """[{"do": "scroll", "until": "Nowhere"}]"""));
        Assert.Single(once.Sent);
    }

    /// <summary>A phone whose list follows the finger, as a real one does: only a finger inside the list moves it.</summary>
    private static (NativeEngine Engine, ScriptedAdb Adb) Follow(int top, int bottom, Func<int, string> screen, string keyboard = "")
    {
        ScriptedAdb? adb = null;
        var (engine, _, commands, _) = Start((_, _) =>
        {
            var scrolled = 0;
            foreach (var sent in adb?.Sent ?? [])
            {
                var path = Regex.Matches(sent, @"(DOWN|UP) \d+ (\d+)").Select(m => int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
                if (path.Count == 2 && path[0] >= top && path[0] < bottom)
                    scrolled = Math.Max(0, scrolled + path[0] - path[1]);
            }
            var shown = Screen(Page, screen(scrolled));
            return shown with { State = shown.State + keyboard };
        });
        adb = commands;
        return (engine, commands);
    }

    [Theory]
    [InlineData(350, 1150, true)]     // above the keyboard
    [InlineData(350, 1150, false)]
    [InlineData(1050, 1850, false)]   // a sheet at the bottom: the middle of the screen is above it
    [InlineData(200, 1920, true)]     // a list that goes on behind the keyboard
    public void EveryRowOfAShortListIsSeen(int top, int bottom, bool typing)
    {
        const int Count = 30, Height = 160;
        var shown = Math.Min(bottom, typing ? 1160 : 1920);
        string List(int scrolled)
        {
            // Lists behind the keyboard can be scrolled until their last row stands above it.
            scrolled = Math.Min(scrolled, Count * Height - (shown - top));
            return Node("", 0, top, 1080, bottom, "android.widget.ScrollView", "list", "scrollable='true'", inside: string.Concat(Enumerable.Range(0, Count)
                .Select(i => (Name: "Row " + i, Top: top + i * Height + 55 - scrolled)).Where(r => r.Top + 50 > top && r.Top < bottom)
                .Select(r => Node(r.Name, 0, Math.Max(top, r.Top), 1080, Math.Min(bottom, r.Top + 50), "android.widget.TextView", "row", ""))));
        }
        var keyboard = typing ? "\n  InsetsSource id=3 type=ime frame=[0,1160][1080,1920] visible=true" : "";
        var missed = Enumerable.Range(0, Count).Where(i =>
        {
            var (engine, _) = Follow(top, bottom, List, keyboard);
            return !Act(engine, $$"""[{"do": "scroll", "until": "/^Row {{i}}$/"}]""", "none").Contains("✓ scroll", StringComparison.Ordinal);
        });
        Assert.Empty(missed);
    }

    [Fact]
    public void ACarouselUnderTheFingerDoesNotShortenTheNotches()
    {
        // Cards side by side across the middle of the page, and a row of chips below: neither is the list searched.
        static string Shelf(string id, int top, int height) => Node("", 0, top, 1080, top + height, "androidx.recyclerview.widget.RecyclerView", id, "scrollable='true'",
            inside: Node(id + " A", 0, top, 500, top + height) + Node(id + " B", 520, top, 1080, top + height));
        string List(int scrolled) => Node("", 0, 200, 1080, 1920, "android.widget.ScrollView", "list", "scrollable='true'", inside: string.Concat(Enumerable.Range(0, 30)
            .Select(i => (Name: i, Top: 200 + i * 400 - scrolled)).Where(r => r.Top >= 200 && r.Top + 380 < 1920)
            .Select(r => r.Name % 2 == 0 ? Node("Row " + r.Name, 0, r.Top, 1080, r.Top + 300) : Shelf("shelf" + r.Name, r.Top, 380) + Shelf("chips" + r.Name, r.Top + 382, 16))));
        var (engine, adb) = Follow(200, 1920, List);
        Assert.Contains("✓ scroll: \"Row 20\" found", Act(engine, """[{"do": "scroll", "until": "Row 20"}]"""));
        Assert.InRange(adb.Sent.Count(), 7, 8);  // 8,000 px away, 960 px a notch
    }

    [Fact]
    public void WhatTicksInsideTheListDoesNotHideItsEnd()
    {
        // A download counts beside its name, and takes more room as it does.
        var reads = 0;
        string Tick(int i) => i == 18 ? $"Download {reads += 7} kB" : "Row " + i;
        var (engine, _, adb, _) = Start((inputs, _) => Screen(Page, Rows(inputs * 900, 20, Tick)));
        Assert.Contains("✗ scroll: \"Nowhere\" not found: end of the list (down)", Act(engine, """[{"do": "scroll", "until": "Nowhere"}]"""));
        Assert.Equal(4, adb.Sent.Count());
        // Pages that take each other's place, all but a word the same: that is no end.
        var (pages, _, turned, _) = Start((inputs, _) => Screen(Page, Node("", 0, 200, 1080, 1920, "androidx.viewpager.widget.ViewPager", "pager", "scrollable='true'",
            inside: Node("Photo " + Math.Min(inputs, 5), 0, 300, 1080, 400) + Node("Like", 0, 1000, 300, 1100) + Node("Comment", 300, 1000, 600, 1100) + Node("Share", 600, 1000, 900, 1100))));
        Assert.Contains("✓ scroll: \"Photo 4\" found", Act(pages, """[{"do": "scroll", "until": "Photo 4"}]"""));
        Assert.Contains("end of the list", Act(pages, """[{"do": "scroll", "until": "Photo 9"}]"""));
        Assert.Equal(7, turned.Sent.Count());
    }

    [Fact]
    public void AListThatLoadsItsNextRowsLateIsNotAtItsEnd()
    {
        // Twenty rows at first; the others come only once a notch has found the end of those, twice in the way.
        var (engine, _, adb, _) = Start((inputs, _) => Screen(Page, inputs switch
        {
            <= 3 => Rows(Math.Min(inputs, 2) * 900, 20),
            <= 6 => Rows(Math.Min(inputs - 1, 4) * 900, 40),
            _ => Rows((inputs - 2) * 900),
        }));
        Assert.Contains("✓ scroll: \"Row 41\" found", Act(engine, """[{"do": "scroll", "until": "Row 41"}]"""));
        Assert.InRange(adb.Sent.Count(), 8, 9);
        // The search starts where the former one stopped, on the last row there is.
        var (edge, _, _, _) = Start((inputs, _) => Screen(Page, inputs <= 1 ? Rows(9999, 20) : Rows((inputs + 1) * 900)));
        Assert.Contains("✓ scroll: \"Row 41\" found", Act(edge, """[{"do": "scroll", "until": "Row 41"}]"""));
        // A list that never moves is said so, after its second notch.
        var (still, _, twice, _) = Start((_, _) => Screen(Page, Rows(0)));
        Assert.Contains("nothing moved, already at the end", Act(still, """[{"do": "scroll", "until": "Nowhere"}]"""));
        Assert.Equal(2, twice.Sent.Count());
    }

    /// <summary>A sheet of an Android 13 app: another window, whose elements all stand at one place lower than their own while it slides in.
    /// The next step pressed that place, and the end of the slide passed for its effect.</summary>
    [Fact]
    public void ASheetThatSlidesInIsWaitedForBeforeTheNextStep()
    {
        static NativeScreen Sheet(int top) => Screen(Node("Detail", 0, top, 600, top + 100, "android.widget.TextView", extra: ""), Node("", 900, top, 1000, top + 100, "android.widget.ImageView", "app:id/delete"))
            is var shown ? shown with { State = shown.State.Replace("fixture", "abc123", StringComparison.Ordinal) } : shown;
        var (engine, _, adb, _) = Start((inputs, ms) => inputs switch
        {
            0 => Screen(Page, Open),
            1 => Sheet(ms < 290 ? 1500 : 1160),
            _ => Screen(Node("Delete?", 0, 900, 600, 1000)),
        });
        Assert.Contains("✓ tap", Act(engine, """[{"do": "tap", "target": "Open"}, {"do": "tap", "target": "id:app:id/delete"}]"""));
        Assert.Equal("input tap 950 1210", adb.Sent.Last());
    }

    /// <summary>The user's screen of the Fold, Android 17: while a page slides, its elements have no place at all (forward) or all stand at one
    /// place beside their own (back), without another step to wait for. The list told these places.</summary>
    [Theory]
    [InlineData(0, 0, 0, 200)]
    [InlineData(-260, 0, 820, 540)]
    [InlineData(260, 260, 1080, 400)]
    public void ThePlacesOfAPageAreToldOnceItHasSlidIn(int shift, int left, int right, int slide)
    {
        NativeScreen Coming(bool there) => Screen(there
            ? Node("", 0, 0, 1080, 1920, "android.widget.FrameLayout", extra: "", inside: Node("Wi-Fi", 300, 800, 500, 900))
            : Node("", left, 0, right, right == 0 ? 0 : 1920, "android.widget.FrameLayout", extra: "", inside: right == 0 ? Node("Wi-Fi", 0, 0, 0, 0) : Node("Wi-Fi", 300 + shift, 800, 500 + shift, 900)))
            is var shown ? shown with { State = shown.State.Replace("fixture", "abc123", StringComparison.Ordinal) } : shown;
        var (engine, _, _, _) = Start((inputs, ms) => inputs == 0 ? Screen(Page, Open) : Coming(ms >= slide));
        var told = Act(engine, """[{"do": "tap", "target": "Open"}]""");
        Assert.Contains("✓ tap", told);
        Assert.Contains("@400,850", told);
    }

    /// <summary>The mark of the press is read first, on the page that is about to leave: it is its effect, and the page comes right after.</summary>
    [Theory]
    [InlineData("""[{"do": "tap", "target": "Open"}]""", "@400,850")]
    [InlineData("""[{"do": "tap", "target": "Open"}, {"do": "tap", "target": "Wi-Fi"}]""", "input tap 400 850")]
    public void APageThatComesRightAfterTheEffectIsWaitedFor(string steps, string expected)
    {
        static NativeScreen Coming(int right, int left) => Screen(Node("", 0, 0, right, 1920, "android.widget.FrameLayout", extra: "", inside: Node("Wi-Fi", left, 800, left + 200, 900)))
            is var shown ? shown with { State = shown.State.Replace("fixture", "abc123", StringComparison.Ordinal) } : shown;
        // Pressed for its first reads, then sliding for 500 ms, whatever the time a read takes.
        var reads = 0;
        var clock = new System.Diagnostics.Stopwatch();
        var (engine, _, adb, _) = Start((inputs, _) =>
        {
            if (inputs == 0)
                return Screen(Page, Open);
            if (inputs > 1)
                return Screen(Page, Node("Networks", 0, 0, 1080, 100));
            if (++reads <= (steps.Contains("Wi-Fi", StringComparison.Ordinal) ? 2 : 1))
                return Screen(Page, Open.Replace("clickable='true'", "clickable='true' focused='true'", StringComparison.Ordinal), Node("Pressed", 0, 0, 100, 100));
            clock.Start();
            return clock.ElapsedMilliseconds < 500 ? Coming(820, 40) : Coming(1080, 300);
        });
        var told = Act(engine, steps);
        Assert.Contains(expected, told + "\n" + adb.Sent.Last());
    }

    [Fact]
    public void ALookWaitsForThePlacesOfAPageThatSlidesIn()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var (engine, _, _, _) = Start((_, _) => clock.ElapsedMilliseconds < 300 ? Screen(Node("Wi-Fi", 0, 0, 0, 0), Node("Bluetooth", 0, 0, 0, 0)) : Screen(Node("Wi-Fi", 300, 800, 500, 900)));
        Assert.Contains("@400,850", Look(engine));
    }

    [Theory]
    [InlineData(true)]    // no place but for the title
    [InlineData(false)]   // all beside their own
    public void APageReadBeforeItsNameIsWaitedForToo(bool unplaced)
    {
        static string Frame(int right, string inside) => Node("", 0, 0, right, 1920, "android.widget.FrameLayout", extra: "", inside: inside);
        var (engine, _, _, _) = Start((inputs, ms) => inputs == 0 ? Screen(Frame(1080, Open))
            : ms < 300 ? Screen(unplaced ? Frame(1080, Node("Title", 0, 100, 500, 200) + Node("Wi-Fi", 0, 0, 0, 0) + Node("Bluetooth", 0, 0, 0, 0)) : Frame(820, Node("Title", 0, 100, 240, 200) + Node("Wi-Fi", 40, 800, 240, 900)))
            : Screen(Frame(1080, Node("Title", 0, 100, 500, 200) + Node("Wi-Fi", 300, 800, 500, 900))));
        Assert.Contains("@400,850", Act(engine, """[{"do": "tap", "target": "Open"}]"""));
    }

    [Fact]
    public void APageThatOnlyFinishedSlidingIsNotTheEffectOfAPress()
    {
        static NativeScreen Other(NativeScreen shown) => shown with { State = shown.State.Replace("fixture", "abc123", StringComparison.Ordinal) };
        static string Delete(int top) => Node("Delete", 100, top, 500, top + 100);
        // Its slide outlasts the wait.
        var (engine, _, _, _) = Start((inputs, _) => inputs == 0 ? Screen(Page, Open) : Other(Screen(Page, Delete(inputs == 1 ? 1500 : 1160))));
        Assert.Contains("✓ tap effect read back\n~ tap sent, effect unverified", Act(engine, """[{"do": "tap", "target": "Open"}, {"do": "tap", "target": "Delete"}]"""));
        // The handle of a sheet that has long been there, a field its keyboard pushes up: moving is their effect.
        var (handle, _, _, _) = Start((inputs, _) => Screen(Page, Delete(inputs == 0 ? 1500 : 1160)));
        Assert.Contains("✓ tap", Act(handle, """[{"do": "tap", "target": "Delete"}]"""));
        // Pushed away by what it opened, it did act.
        var (menu, _, _, _) = Start((inputs, _) => Screen(Page, Node("More", 100, inputs == 0 ? 1500 : 1160, 500, inputs == 0 ? 1600 : 1260), inputs == 0 ? "" : Node("Share", 100, 1300, 500, 1400)));
        Assert.Contains("✓ tap", Act(menu, """[{"do": "tap", "target": "More"}]"""));
    }

    [Fact]
    public void TheNotchForACutRowNeverSendsItAway()
    {
        // A short list whose last row in sight is tall: a full notch would push its top out by the other edge.
        static string List(int scrolled)
        {
            var rows = new[] { (Name: "Intro", Top: 350, Bottom: 750), (Name: "Card", Top: 760, Bottom: 1400), (Name: "End", Top: 1410, Bottom: 3000) };
            return Node("", 0, 350, 1080, 1150, "android.widget.ScrollView", "list", "scrollable='true'", inside: string.Concat(rows.Select(r => (r.Name, Top: Math.Max(350, r.Top - scrolled), Bottom: Math.Min(1150, r.Bottom - scrolled)))
                .Where(r => r.Bottom > r.Top).Select(r => Node(r.Name, 0, r.Top, 1080, r.Bottom))));
        }
        var (engine, adb) = Follow(350, 1150, List);
        Assert.Contains("found, Button \"Card\", after 1 notch down", Act(engine, """[{"do": "scroll", "until": "Card"}]"""));
        var path = Regex.Matches(Assert.Single(adb.Sent), @"(?:DOWN|UP) \d+ (\d+)").Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        Assert.InRange(path[0] - path[1], 40, 760 - 350);
    }

    [Fact]
    public void ARowCutByTheBottomOfItsListIsBroughtInWhole()
    {
        // Row 16 stands at 1860-1920 after one notch: its middle is under Android's own bar.
        var (engine, _, adb, _) = Start((inputs, _) => Screen(Page, Rows(inputs * 900)));
        Assert.Contains("after 2 notches down", Act(engine, """[{"do": "scroll", "until": "Row 16"}]"""));
        // The last row of a list that goes no further is taken as it stands.
        var (last, _, ends, _) = Start((_, _) => Screen(Page, Rows(0, 60)));
        Assert.Contains("✓ scroll: \"Row 10\" found", Act(last, """[{"do": "scroll", "until": "Row 10"}]"""));
        Assert.Single(ends.Sent);
    }

    [Theory]
    [InlineData("row 2", "Row 2\"")]          // its very name, before "Row 20" which comes first below
    [InlineData("languages", "Languages and input")]
    [InlineData("/^Lang.*input$/", "Languages and input")]
    [InlineData("/^lang/i", "Languages and input")]
    [InlineData("id:deep", "Deep")]
    public void WhatIsLookedForIsNamedByWordsAPatternOrAnId(string until, string found)
    {
        var (engine, _, _, _) = Start((inputs, _) => inputs < 2 ? Screen(Page, Rows(inputs * 100, name: _ => "x"))
            : Screen(Page, Node("Row 20", 0, 300, 1080, 400), Node("Row 2", 0, 400, 1080, 500), Node("Languages and input", 0, 500, 1080, 600), Node("Deep", 0, 600, 1080, 700, id: App + ":id/deep")));
        var report = Act(engine, $$"""[{"do": "scroll", "until": "{{until}}"}]""");
        Assert.Contains("found, Button \"" + found, report);
        Assert.Contains("after 2 notches", report);
    }

    [Fact]
    public void AScrollUntilKeepsToItsLimits()
    {
        var (engine, _, adb, _) = Start((inputs, _) => Screen(Page, Rows(inputs * 900)));
        Assert.Contains("✗ scroll: \"Row 41\" not reached within 2 notches, end of the list not seen: same step again", Act(engine, """[{"do": "scroll", "until": "Row 41", "amount": 2}]"""));
        Assert.Equal(2, adb.Sent.Count());
        Assert.Contains("not reached within 0 s", Act(engine, """[{"do": "scroll", "until": "Row 59", "timeout": 0}]"""));
        Assert.Contains("until needs what to look for", Act(engine, """[{"do": "scroll", "until": "[3]"}]"""));
        Assert.Contains("until needs what to look for", Act(engine, """[{"do": "scroll", "until": "…"}]"""));
        Assert.Contains("An accord authorizes one scroll only", Act(engine, """[{"do": "scroll", "until": "Row 59", "accord": "x"}]"""));
        Assert.Equal(2, adb.Sent.Count());
    }

    [Fact]
    public void EveryNotchIsGuardedOnTheScreenItFinds()
    {
        // The third notch would start on a slider that pays.
        var (engine, _, adb, _) = Start((inputs, _) => Screen(Page, inputs < 2 ? Rows(inputs * 900) : Node("Glisser pour payer 20 €", 0, 1000, 1080, 1900, "android.widget.SeekBar")));
        var report = Act(engine, """[{"do": "scroll", "until": "Row 41"}]""");
        Assert.Contains("Scrolled 2 notches down, then:", report);
        Assert.Contains("accord=", report);
        Assert.Equal(2, adb.Sent.Count());
        // An app that comes to the front is neither scrolled nor searched.
        var (other, _, sent, _) = Start((inputs, _) => Screen(Page, Rows(inputs * 900)) is var page && inputs < 2 ? page : page with { State = page.State.Replace(App, "com.revolut.revolut", StringComparison.Ordinal), Xml = page.Xml.Replace(App, "com.revolut.revolut", StringComparison.Ordinal) });
        Assert.Contains("✗ scroll: another app came to the front", Act(other, """[{"do": "scroll", "until": "Row 41"}]"""));
        Assert.Equal(2, sent.Sent.Count());
    }

    [Fact]
    public void TheUsersFingerOrTheStopEndsAScrollUntil()
    {
        // Nobody for a minute, then a touch right after our second notch.
        var (engine, _, adb, _) = Start((inputs, ms) => Screen(Page, Rows(inputs * 900)) with { ReadAt = DateTimeOffset.UtcNow, Idle = inputs == 0 ? 60 : inputs == 1 ? ms / 1000.0 + 0.05 : -0.2 });
        var report = Act(engine, """[{"do": "scroll", "until": "Row 41"}]""");
        Assert.Contains("✗ scroll: The user touched the phone meanwhile", report);
        Assert.Equal(2, adb.Sent.Count());

        using var stop = new CancellationTokenSource();
        var (halted, _, sent, _) = Start((inputs, _) =>
        {
            if (inputs == 2)
                stop.Cancel();
            return Screen(Page, Rows(inputs * 900));
        });
        var previous = NativeSafety.Cancellation.Value;
        NativeSafety.Cancellation.Value = stop.Token;
        try
        {
            Assert.Contains("✗ scroll", Act(halted, """[{"do": "scroll", "until": "Row 41"}]""", "none"));
        }
        finally { NativeSafety.Cancellation.Value = previous; }
        Assert.Equal(2, sent.Sent.Count());
    }

    [Fact]
    public void AScrollUntilReadsTheWordsThatOnlyTheImageShows()
    {
        // One word a page, the same one from the fifth on; two pictures, since the game's tree says nothing.
        var page = 0;
        var picture = ImageChain.EncodePng(PixelBuffer.CreateSyntheticScreen(1080, 1920));
        var (engine, _, adb, _) = Start((inputs, _) =>
        {
            page = Math.Min(inputs, 5);
            return Screen(Page) with { Image = picture };
        });
        engine.OcrReader = _ => [new("Level " + page, 400, 900, 700, 1000)];
        Assert.Contains("✓ scroll: \"level 3\" found, OCR \"Level 3\", after 3 notches down", Act(engine, """[{"do": "scroll", "until": "level 3"}]"""));
        Assert.Contains("end of the list", Act(engine, """[{"do": "scroll", "until": "Level 9"}]"""));
        Assert.Equal(7, adb.Sent.Count());
    }

    [Fact]
    public void AFoundFieldThatHoldsASecretIsNamedWithoutIt()
    {
        var (engine, _, _, _) = Start((_, _) => Screen(Page, Node("hunter2", 0, 300, 1080, 400, "android.widget.EditText", "app:id/password", "password='true'")));
        var report = Act(engine, """[{"do": "scroll", "until": "id:app:id/password"}]""");
        Assert.Contains("✓ scroll", report);
        Assert.DoesNotContain("hunter2", report);
    }

    [Fact]
    public void ACarouselThatOnlySlidesSidewaysIsReadBack()
    {
        var (engine, _, _, _) = Start((inputs, _) => Screen(Page, Node("Card A", 600 - inputs * 300, 800, 800 - inputs * 300, 1000), Node("Card B", 850 - inputs * 300, 800, 1050 - inputs * 300, 1000)));
        Assert.Contains("✓ scroll", Act(engine, """[{"do": "scroll", "direction": "right"}]"""));
    }

    [Fact]
    public void ARoutineKeepsWhatAScrollLooksFor()
    {
        var (engine, _, _, state) = Start((inputs, _) => Screen(Page, Rows(inputs * 900)));
        engine.Execute("act", new JsonObject { ["steps"] = JsonNode.Parse("""[{"do": "scroll", "until": "Row 14"}]"""), ["remember"] = "to-14" });
        Assert.Equal("Row 14", JsonNode.Parse(File.ReadAllText(Path.Join(state, "routine-to-14.json")))!["steps"]![0]!["until"]!.ToString());
    }

    [Fact]
    public void AScrollOfSeveralNotchesStopsWhenTheUserOrAnotherAppComes()
    {
        // The same limits as with "until": the notches left went on in the app the user had just opened (28/12/2026).
        var (engine, _, adb, _) = Start((inputs, ms) => Screen(Page, Rows(inputs * 900)) with { ReadAt = DateTimeOffset.UtcNow, Idle = inputs == 0 ? 60 : inputs == 1 ? ms / 1000.0 + 0.05 : 0 }); // a finger on the screen now
        Assert.Contains("✗ scroll: The user touched the phone meanwhile: scrolling stopped after 2 of 5 notches down", Act(engine, """[{"do": "scroll", "amount": 5}, {"do": "tap", "target": "Row 3"}]"""));
        Assert.Equal(2, adb.Sent.Count());
        var (other, _, sent, _) = Start((inputs, _) => Screen(Page, Rows(inputs * 900)) is var page && inputs < 1 ? page
            : page with { State = page.State.Replace(App, "com.example.other", StringComparison.Ordinal), Xml = page.Xml.Replace(App, "com.example.other", StringComparison.Ordinal) });
        Assert.Contains("✗ scroll: another app came to the front: scrolling stopped after 1 of 3 notches down", Act(other, """[{"do": "scroll", "amount": 3}]"""));
        Assert.Single(sent.Sent);
        var (whole, _, all, _) = Start((inputs, _) => Screen(Page, Rows(inputs * 900)));
        Assert.Contains("✓ scroll", Act(whole, """[{"do": "scroll", "amount": 3}]"""));
        Assert.Equal(3, all.Sent.Count());
    }

    [Fact]
    public void ChecksInARowStopWhenTheUserTouchesTheirScreen()
    {
        static string Box(int n, int inputs) => Node("Box " + n, 0, 300 * n, 200, 300 * n + 100, "android.widget.CheckBox", "app:id/box" + n, $"clickable='true' checkable='true' checked='{(inputs >= n ? "true" : "false")}'");
        static NativeScreen Boxes(int inputs) => Screen(Page, Box(1, inputs), Box(2, inputs), Box(3, inputs));
        const string steps = """[{"do": "tap", "targets": ["Box 1", "Box 2", "Box 3"]}]""";
        var (engine, _, adb, _) = Start((inputs, ms) => Boxes(inputs) with { ReadAt = DateTimeOffset.UtcNow, Idle = inputs == 0 ? 60 : inputs == 1 ? ms / 1000.0 + 0.05 : 0 });
        Assert.Contains("The user touched the phone meanwhile: stopped after 2 of 3", Act(engine, steps));
        Assert.Equal(2, adb.Sent.Count());
        var (whole, _, all, _) = Start((inputs, _) => Boxes(inputs));
        Assert.Contains("✓ tap: 3 of 3 changed", Act(whole, steps));
        Assert.Equal(3, all.Sent.Count());
    }

    private sealed class Restored(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    [Fact]
    public void ALookNeverPassesForOurOwnTouch()
    {
        // Our tap raises the screen timeout; the agent looks; the user then touches the phone, 0.6 s after that look: held for them.
        var kept = Environment.GetEnvironmentVariable("NEXUS_ANDROID_KEEP_AWAKE");
        Environment.SetEnvironmentVariable("NEXUS_ANDROID_KEEP_AWAKE", null);
        using var back = new Restored(() => Environment.SetEnvironmentVariable("NEXUS_ANDROID_KEEP_AWAKE", kept));
        var touched = false;
        var (engine, phone, adb, _) = Start((_, _) => Screen(Open) with { Idle = touched ? 0.4 : 60, ReadAt = DateTimeOffset.UtcNow });
        Act(engine, """[{"do": "tap", "target": "Open"}]""");
        Thread.Sleep(1200);
        Look(engine);
        Thread.Sleep(600);
        touched = true;
        adb.Idle = "lastUserActivityTime=1 (60000 ms ago)";
        adb.Commands.Clear();
        Act(engine, """[{"do": "tap", "target": "Open"}]""");
        Assert.Contains(adb.Commands, c => c.Contains("lastUserActivityTime", StringComparison.Ordinal));  // asked again: it waited
        Assert.True(phone.Inputs > 0);
    }

    [Fact]
    public void AStopWhileTheEffectIsReadSaysThatTheGestureLeft()
    {
        var stopped = false;
        var (engine, phone, _, _) = Start((inputs, _) =>
        {
            if (inputs == 0 || stopped)
                return Screen(Open);
            stopped = true;
            throw new NativeSafety.EmergencyStop("Emergency stop requested");
        });
        var report = Act(engine, """[{"do": "tap", "target": "Open"}]""");
        Assert.Contains("? tap: sent", report);
        Assert.Contains("Emergency stop requested", report);
        Assert.Equal(1, phone.Inputs);
    }

    [Fact]
    public void ACaptureSaysWhenItsCodesCouldNotAllBeMasked()
    {
        var picture = ImageChain.EncodePng(PixelBuffer.CreateSyntheticScreen(1080, 1920));
        var (engine, _, adb, _) = Start((_, _) => Screen(Open) with { Image = picture });
        adb.Answer = c => c == "dumpsys window" ? Windows.Behind($"mCurrentFocus=Window{{1 u0 {App}/.Main}}") : null;
        engine.OcrReader = _ => throw new IOException("No Windows OCR language installed");
        var saved = Text(engine.Execute("capture", new JsonObject { ["action"] = "screenshot", ["unmasked"] = true, ["dest"] = TestPaths.Transfers, ["confirm"] = true }));
        Assert.Contains("codes NOT all masked: Windows OCR unavailable", saved);
        engine.OcrReader = _ => [];
        Assert.Contains("(codes masked)", Text(engine.Execute("capture", new JsonObject { ["action"] = "screenshot", ["dest"] = TestPaths.Transfers, ["confirm"] = true })));
    }

    [Fact]
    public void AStopBetweenTwoNotchesSaysThatOneLeft()
    {
        // The screen is read again after the first notch: the stop comes there.
        var (engine, phone, _, _) = Start((inputs, _) => inputs == 0 ? Screen(Page, Rows(0)) : throw new NativeSafety.EmergencyStop("Emergency stop requested"));
        string report;
        try
        {
            report = Act(engine, """[{"do": "scroll", "amount": 3}]""", "none");
        }
        catch (NativeSafety.EmergencyStop e) { report = e.Message; }
        Assert.Contains("? scroll: sent", report);
        Assert.Equal(1, phone.Inputs);
    }
}
