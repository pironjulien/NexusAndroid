namespace NexusAndroid.Tests;

/// <summary>Which adb the engine runs, on folders of this run: a Platform Tools copy before one bundled with another
/// program, and another look once the copy in use has gone.</summary>
public sealed class AdbChoiceTests
{
    private readonly string root = Path.Join(TestPaths.Root, "adb-" + Guid.NewGuid().ToString("N"));

    /// <summary>An adb.exe (never run) in a folder of its own, with the source.properties of Platform Tools or without.</summary>
    private string Adb(string folder, string? revision = null)
    {
        var directory = Directory.CreateDirectory(Path.Join(root, folder)).FullName;
        File.WriteAllText(Path.Join(directory, "adb.exe"), "");
        if (revision is not null)
            File.WriteAllText(Path.Join(directory, "source.properties"), "Pkg.UserSrc=false\r\nPkg.Revision=" + revision + "\r\n");
        return Path.Join(directory, "adb.exe");
    }

    [Fact]
    public void PlatformToolsComeBeforeACopyBundledWithAnotherProgram()
    {
        // 21/12/2026: scrcpy's adb 37.0.1, first on the PATH, was used although Platform Tools 37.0.4 was installed.
        var (scrcpy, tools, other) = (Adb("scrcpy"), Adb("tools", "37.0.4"), Adb("other", "36.0.0"));
        Assert.Equal(tools, AdbClient.Preferred([scrcpy, tools, other]));
        // The user's own order stands between Platform Tools copies, and a bundled copy is better than none.
        Assert.Equal(other, AdbClient.Preferred([other, tools]));
        Assert.Equal(scrcpy, AdbClient.Preferred([scrcpy]));
        Assert.Null(AdbClient.Preferred([]));
    }

    [Fact]
    public void PlatformToolsOfAnotherServerProtocolDoNotReplaceTheBundledCopy()
    {
        // Two adb of different protocols stop each other's server at every command.
        var (scrcpy, old) = (Adb("scrcpy"), Adb("old", "28.0.0"));
        Assert.Equal(scrcpy, AdbClient.Preferred([scrcpy, old]));
    }

    [Fact]
    public void ANewerInstalledCopyIsNamed()
    {
        var (scrcpy, tools, newest) = (Adb("scrcpy"), Adb("tools", "37.0.2"), Adb("newest", "37.0.4"));
        Assert.Equal((newest, new Version(37, 0, 4)), AdbClient.Newer([scrcpy, tools, newest], new Version(37, 0, 1)));
        Assert.Null(AdbClient.Newer([scrcpy, tools, newest], new Version(37, 0, 4)));
        // A copy the caller chose is not questioned.
        Assert.Null(new AdbClient(scrcpy, Path.Join(root, "wifi.json")).NewerAdb(new Version(1, 0, 0)));
    }

    [Fact]
    public void TheCopyInUseIsLookedForAgainOnceItHasGone()
    {
        var saved = (Path: Environment.GetEnvironmentVariable("PATH"), Adb: Environment.GetEnvironmentVariable("NEXUS_ANDROID_ADB"));
        try
        {
            var (first, second) = (Adb("first", "37.0.1"), Adb("second", "37.0.4"));
            Environment.SetEnvironmentVariable("NEXUS_ANDROID_ADB", null);
            Environment.SetEnvironmentVariable("PATH", Path.GetDirectoryName(first) + Path.PathSeparator + Path.GetDirectoryName(second));
            var adb = new AdbClient(connectionStatePath: Path.Join(root, "wifi.json"));
            Assert.Equal(first, adb.AdbPath);
            File.Delete(first);  // its program was updated while the engine runs
            Assert.Equal(second, adb.AdbPath);

            // NEXUS_ANDROID_ADB is used as it is, before everything else.
            Environment.SetEnvironmentVariable("NEXUS_ANDROID_ADB", first);
            Assert.Equal(first, new AdbClient(connectionStatePath: Path.Join(root, "wifi.json")).AdbPath);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", saved.Path);
            Environment.SetEnvironmentVariable("NEXUS_ANDROID_ADB", saved.Adb);
        }
    }
}
