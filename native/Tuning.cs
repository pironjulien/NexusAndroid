namespace NexusAndroid;

/// <summary>Timings and gesture shapes chosen on the Fold bench (benchmarks/Banc): one place, so the bench can compare
/// each value with and without on a real phone. The product never changes them at run time.</summary>
internal static class Tuning
{
    /// <summary>After a gesture: a screen that has not changed by then is returned as is (effect unverified).</summary>
    internal static int SettleNoChangeMs = 600;
    /// <summary>After a gesture: a screen that keeps changing (video, clock) is returned after this.</summary>
    internal static int SettleMaxMs = 1500;
    /// <summary>The same, when the next step waits for what the gesture brings (26/12/2026: a shop page that took over 600 ms to
    /// open cost its wait and a turn, in the three paid rehearsals).</summary>
    internal static int SettleAwaitedMs = 5000;
    /// <summary>The names of an app's icons, read once from its fonts beside the look: the longest the first list waits for them, and
    /// the longest the read goes on before it is given up.</summary>
    internal static int IconsWaitMs = 500, IconsMs = 4000;
    /// <summary>Pause between two reads while waiting for the screen to settle.</summary>
    internal static int SettlePollMs = 30;
    /// <summary>The effect is returned as soon as it is read (false) or once two reads agree (true). Bench 2026-11-06:
    /// first change 650 ms vs 1,030 ms per tap, same 8/8 taps and 4/4 menus really done and reported ✓.</summary>
    internal static bool SettleTwoReads;
    /// <summary>When another step follows, the changed screen must also stand still (two equal reads) before that step is
    /// aimed at it, for this long at most: a list still sliding in moved its rows under the next target.</summary>
    internal static int SettleNextMs = 500;
    /// <summary>The same, once another window has come (a sheet, a dialog, a page): Android gives its elements one place for as long as they
    /// slide in, so two equal reads prove nothing. A sheet of an Android 13 app, 31/12/2026: 290 ms at a place 340 px below its own.</summary>
    internal static int SettleWindowMs = 350;
    /// <summary>The same, for a window that does not fill the width of the screen: a sheet or a dialog, or a page still sliding, told at one place
    /// until its slide ends (Fold, Android 17, 31/12/2026: 410 to 540 ms after back, everything 260 px beside its place). And the
    /// longest a window that has come is waited for.</summary>
    internal static int SettleSlideMs = 600, SettleArrivedMs = 1200;
    /// <summary>After the tap that gives a field the focus: the longest wait for it to have it, before typing nothing.</summary>
    internal static int FocusMs = 800;
    /// <summary>A step after another one: how long its named target may still take to show, wake up or come clear.</summary>
    internal static int LateTargetMs = 1500;
    /// <summary>After launch: how long an app that keeps moving, or that has drawn nothing yet, is waited for.</summary>
    internal static int LaunchStillMs = 1200, LaunchEmptyMs = 2500;
    internal static int PageFocusMs = 2500;
    /// <summary>scroll stops where the finger stops (motion events with a hold) instead of `input swipe`.</summary>
    internal static bool SteadyScroll = true;
    /// <summary>Bench 2026-12-22, Android 13: for 800 px of travel, 8 moves and the last one on the spot scroll 650 to 690 px
    /// every time; 2 moves (the choice of 2026-11-06, exact on the Fold) scrolled 0 to 3,090 px, sometimes backwards.</summary>
    internal static int SteadyMoves = 8;
    internal static int SteadyHoldMs = 60;
    /// <summary>drag: held until the item lifts, the time the page takes to make room, then a hold on the target.</summary>
    internal static int DragLiftMs = 600, DragSettleMs = 450, DragHoldMs = 500;
    /// <summary>drag: how long the phone keeps an icon held when nothing comes any more, before letting go of it by itself.</summary>
    internal static int DragReleaseSeconds = 8;
    /// <summary>scroll until: a touch this long after our own last input is the user's. Ours is dated before the call that sent
    /// it returned (6 to 92 ms before on the emulator), a finger between two notches after it (69 and 115 ms).</summary>
    internal static int OwnInputMs = 50;
    /// <summary>scroll until: how long words that changed in place are given to change again by themselves, which tells a
    /// timer or a download at the end of a list (once a second at least) from a new page.</summary>
    internal static int TickingMs = 1200;
    /// <summary>Largest image `look` sends: the shared rule of every Nexus product (NexusShared/images.md, 2026-10-27; 3 MB since 2026-11-06),
    /// lossless while it fits 3 MB, never more. Not a bench knob: the bench measures bytes and time, not how well the
    /// model reads small text, which is what the rule protects (98.8 % of characters read at full size, lossless).</summary>
    internal static int LookImageMaxBytes = ImageChain.DefaultMaxInlineBytes;
    /// <summary>Lossless format of `look` images: webp (shared rule) or png (until 0.23.19), compared on the bench.</summary>
    internal static string LookLosslessFormat = "webp";
    /// <summary>After `look` lifts a lock screen, it waits at most this long for the app below to redraw a readable tree
    /// (Fold, 2026-11-24: Gmail's tree came back empty on the first read after waking).</summary>
    internal static double UnlockRedrawSeconds = 2;
    /// <summary>After back closes a keyboard that covered the target: the longest wait for it to be gone and the screen
    /// below to stand still, before giving up without tapping.</summary>
    internal static int KeyboardCloseMs = 1500;
    /// <summary>Last lines of the crash buffer read when a gesture went unverified or left the app: enough for the
    /// newest crash, a bounded read whatever the buffer holds.</summary>
    internal static int CrashReadLines = 1000;
}
