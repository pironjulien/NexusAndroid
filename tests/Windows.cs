using System.Text.RegularExpressions;

namespace NexusAndroid.Tests;

/// <summary>The window list of "dumpsys window", in the shape read on Android 11, 13 and 17 (Samsung) phones.</summary>
internal static class Windows
{
    /// <summary>One window. <paramref name="drawn"/> without <paramref name="visible"/>: closing, still on the screen.</summary>
    public static string Of(string package, string type = "BASE_APPLICATION", int w = 1080, int h = 940, bool visible = true, bool drawn = true, int display = 0) =>
        $"  Window #0 Window{{1a2b u0 {package}/{package}.Main}}:\n    mDisplayId={display} rootTaskId=2 mSession=Session{{1 2:u0a3}} mClient=android.os.BinderProxy@4\n" +
        $"    mOwnerUid=10124 showForAllUsers=false package={package} appop=NONE\n    mAttrs={{(0,0)(fillxfill) sim={{adjust=pan}} ty={type} wanim=0x10302fd\n      fl=81910100}}\n" +
        $"    Requested w={w} h={h} mLayoutSeq=265\n    mHasSurface=true isReadyForDisplay()=true mWindowRemovalAllowed=false\n" +
        $"    mForceSeamlesslyRotate=false seamlesslyRotate: pending=null    isOnScreen={(drawn ? "true" : "false")}\n    isVisible={(visible ? "true" : "false")}\n";
    public const string Display = "  Display: mDisplayId=0 (organized)\n    init=1200x1900 240dpi cur=1200x1900 app=1200x1810\n";
    /// <summary>The status bar of Android 13: lines of its layouts by rotation start as a heading would.</summary>
    public const string StatusBar = "  Window #1 Window{a6d2d70 u0 StatusBar}:\n    mDisplayId=0 rootTaskId=1\n    mOwnerUid=10157 showForAllUsers=true package=com.android.systemui appop=NONE\n    mAttrs={(0,0)(fillx36) ty=STATUS_BAR fmt=TRANSLUCENT\n" +
        "      paramsForRotation={(0,0)(fillx36) ty=STATUS_BAR fmt=TRANSLUCENT\n  fl=NOT_FOCUSABLE SPLIT_TOUCH\n  bhv=DEFAULT}\n    Requested w=1200 h=36 mLayoutSeq=265\n    isOnScreen=true\n    isVisible=true\n";
    /// <summary>What Android writes once the list is over.</summary>
    public const string End = "\n  mGlobalConfiguration={1.0 310mcc260mnc [en_US]}\n  mHasPermanentDpad=false\n";
    /// <summary>The focus lines, followed by a window of each app they name, unless the dump has its own list.</summary>
    public static string Behind(string focus) => focus.Contains("  Window #", StringComparison.Ordinal) ? focus
        : focus + "\n" + Display + string.Concat(Regex.Matches(focus, @"\su0 ([\w.]+)/").Select(m => m.Groups[1].Value).Distinct().Select(p => Of(p))) + End;
}
