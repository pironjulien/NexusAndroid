using System.Text.Json.Nodes;
using NexusAndroid.Tests.Engine;

namespace NexusAndroid.Tests;

/// <summary>`files` pull and push: a copy takes the name of its file once whole, replaces nothing, and leaves no
/// cut file when it fails; what a cut folder already brought is kept and named.</summary>
public sealed class FileCopyTests
{
    private readonly string folder = Path.Join(TestPaths.Transfers, "copies-" + Guid.NewGuid().ToString("N"));
    private readonly ConfiguredPhone phone;
    private readonly ConfiguredAdb adb;
    private readonly NativeEngine engine;

    public FileCopyTests()
    {
        Directory.CreateDirectory(folder);
        phone = new ConfiguredPhone(new JsonObject { ["shell"] = new JsonObject() });
        adb = new ConfiguredAdb(phone);
        engine = new NativeEngine(adb, phone, Path.Join(TestPaths.Root, "copies-" + Guid.NewGuid().ToString("N")), () => new ConfiguredControl(phone));
    }

    private string Pull(string path) => engine.Execute("files", new JsonObject { ["action"] = "pull", ["path"] = path, ["dest"] = folder, ["confirm"] = true })["content"]![0]!["text"]!.ToString();
    private string Push()
    {
        var source = Path.Join(folder, "photo.jpg");
        File.WriteAllText(source, "whole");
        return engine.Execute("files", new JsonObject { ["action"] = "push", ["path"] = source, ["dest"] = "/sdcard/DCIM", ["confirm"] = true })["content"]![0]!["text"]!.ToString();
    }
    private string[] Names => [.. Directory.GetFileSystemEntries(folder).Select(p => Path.GetFileName(p)).Order(StringComparer.Ordinal)];
    private string[] Commands => [.. adb.Commands.Select(c => c.Replace("'", "").Replace("\\", ""))];

    [Fact]
    public void APulledFileTakesAFreeNameOnceWholeAndReplacesNothing()
    {
        File.WriteAllText(Path.Join(folder, "photo.jpg"), "mine");
        adb.Copying = arguments =>
        {
            Assert.EndsWith(".partial", arguments[3], StringComparison.Ordinal);
            File.WriteAllText(arguments[3], "whole");
            File.WriteAllText(Path.Join(folder, "photo (1).jpg"), "came meanwhile");
        };
        Assert.EndsWith("photo (2).jpg", Pull("/sdcard/DCIM/photo.jpg"), StringComparison.Ordinal);
        Assert.Equal(["photo (1).jpg", "photo (2).jpg", "photo.jpg"], Names);
        Assert.Equal("mine", File.ReadAllText(Path.Join(folder, "photo.jpg")));
        Assert.Equal("came meanwhile", File.ReadAllText(Path.Join(folder, "photo (1).jpg")));
        Assert.Equal("whole", File.ReadAllText(Path.Join(folder, "photo (2).jpg")));
    }

    [Fact]
    public void AFolderIsPulledTheSameWay()
    {
        adb.Copying = arguments =>
        {
            Directory.CreateDirectory(arguments[3]);
            File.WriteAllText(Path.Join(arguments[3], "a.jpg"), "a");
        };
        Pull("/sdcard/DCIM/Trip");
        Assert.Equal(["Trip"], Names);
        Assert.Equal("a", File.ReadAllText(Path.Join(folder, "Trip", "a.jpg")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]  // cut before its first file: nothing to keep
    public void ACutFolderKeepsWhatItBroughtAndSaysWhere(bool brought)
    {
        string? partial = null;
        adb.Copying = arguments =>
        {
            partial = arguments[3];
            Directory.CreateDirectory(Path.Join(partial, "day 1"));
            if (brought)
                File.WriteAllText(Path.Join(partial, "day 1", "a.jpg"), "a");
            throw new AdbFailure(1, "adb: error: failed to copy: device offline");
        };
        var error = Assert.ThrowsAny<Exception>(() => Pull("/sdcard/DCIM/code"));
        Assert.Equal("offline, exit 1", AdbFailure.CauseOf(error));
        if (!brought)
        {
            Assert.Empty(Names);
            return;
        }
        Assert.Equal([Path.GetFileName(partial)], Names);
        Assert.Equal("a", File.ReadAllText(Path.Join(partial, "day 1", "a.jpg")));
        Assert.Contains("incomplete", error.Message);
        // The path reaches the agent as it is, also next to a word that has codes masked.
        Assert.Contains(Path.GetFileName(partial)!, NativeSafety.Mask("verification code: " + error.Message));
    }

    /// <summary>The real way of a cancelled call: the adb process is killed while it holds the file it writes.</summary>
    [Fact]
    public async Task ACancelledPullLeavesNoHalfFile()
    {
        adb.Copying = arguments => new AdbClient(Environment.ProcessPath!, ConnectionFixtureState.New()).RunAdbArgs(arguments, 20_000);
        using var cancel = new CancellationTokenSource();
        var copy = Task.Run(() =>
        {
            NativeSafety.Cancellation.Value = cancel.Token;
            return Pull(Entry.SlowFile);
        }, TestContext.Current.CancellationToken);
        for (var i = 0; i < 100 && Names.Length == 0; i++)
            await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.EndsWith(".partial", Assert.Single(Names), StringComparison.Ordinal);
        cancel.Cancel();
        Assert.Contains("cancelled", (await Assert.ThrowsAnyAsync<Exception>(() => copy)).Message);
        Assert.Empty(Names);
    }

    /// <summary>Another program (an antivirus) holds the finished copy: minutes of transfer are not thrown away.</summary>
    [Fact]
    public void AWholeCopyThatCannotTakeItsNameIsKeptAndNamed()
    {
        string? partial = null;
        FileStream? held = null;
        adb.Copying = arguments =>
        {
            partial = arguments[3];
            File.WriteAllText(partial, "whole");
            held = new FileStream(partial, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        };
        try
        {
            var message = Assert.ThrowsAny<Exception>(() => Pull("/sdcard/DCIM/video.mp4")).Message;
            Assert.Contains("whole on the PC", message);
            Assert.Contains(partial!, message);
        }
        finally { held?.Dispose(); }
        Assert.Equal("whole", File.ReadAllText(partial!));
    }

    [Fact]
    public void AHalfFileLeftOnALostPhoneIsNamed()
    {
        string? partial = null;
        adb.Copying = arguments =>
        {
            partial = arguments[2];
            throw new TimeoutException("ADB command timed out");
        };
        adb.LostOn = "rm -f";
        var message = Assert.ThrowsAny<Exception>(Push).Message;
        Assert.Contains("timed out", message);
        Assert.Contains("may be left on the phone: " + partial, message);
    }

    [Fact]
    public void APushedFileTakesItsNameOnceWhole()
    {
        string? partial = null;
        adb.Copying = arguments => partial = arguments[2];
        Assert.Equal("Copied to phone: /sdcard/DCIM/photo.jpg", Push());
        Assert.Matches(@"\A/sdcard/DCIM/nexus-[a-z]{24}\.partial\z", partial);
        Assert.Contains(Commands, c => c.Contains($"mv -n {partial} /sdcard/DCIM/photo.jpg", StringComparison.Ordinal));
        Assert.DoesNotContain(Commands, c => c.StartsWith("rm ", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]  // adb fails midway
    [InlineData(true)]   // a file of that name appeared on the phone during the copy
    public void AFailedPushLeavesNoHalfFileAndReplacesNothing(bool appeared)
    {
        string? partial = null;
        using var cancel = new CancellationTokenSource();
        adb.Copying = arguments =>
        {
            partial = arguments[2];
            if (appeared)
                return;
            cancel.Cancel();
            throw new IOException("ADB call cancelled during transport");
        };
        if (appeared)
            phone.Configuration["shell"]!["mv -n"] = "exists\n";
        NativeSafety.Cancellation.Value = cancel.Token;
        try
        {
            Assert.Contains(appeared ? "never overwritten" : "cancelled", Assert.ThrowsAny<Exception>(Push).Message);
        }
        finally { NativeSafety.Cancellation.Value = default; }
        Assert.Equal("rm -f " + partial, Commands[^1]);
        Assert.DoesNotContain(Commands, c => c.Contains("MEDIA_SCANNER", StringComparison.Ordinal));
    }
}
