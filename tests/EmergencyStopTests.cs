using System.Runtime.CompilerServices;

namespace NexusAndroid.Tests;

/// <summary>The emergency stop shared by the Nexus products: held in memory for 120 s, whatever becomes of its file. Every
/// test has its own file: the one of the real profile is never written.</summary>
public sealed class EmergencyStopTests : IDisposable
{
    private readonly string folder = Path.Join(TestPaths.Root, "stop-" + Guid.NewGuid().ToString("N"));
    private string StopFile => Path.Join(folder, "stop");
    private double clock = 1000;

    public EmergencyStopTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);

    private EmergencyLatch Latch() => new(StopFile, () => clock);

    private void Press(int secondsAgo = 0)
    {
        File.WriteAllText(StopFile, $$"""{"by":"test","hold_s":120,"nonce":"{{Guid.NewGuid():N}}"}""");
        if (secondsAgo != 0)
            File.SetLastWriteTimeUtc(StopFile, DateTime.UtcNow.AddSeconds(-secondsAgo));
    }

    [Fact]
    public void DeletingTheFileDoesNotLiftTheStop()
    {
        var latch = Latch();
        latch.ThrowIfStopped();  // no file: free
        Press();
        Assert.Throws<NativeSafety.EmergencyStop>(latch.ThrowIfStopped);
        File.Delete(StopFile);
        Assert.Throws<NativeSafety.EmergencyStop>(latch.ThrowIfStopped);
        clock += 100;
        Assert.InRange(latch.RemainingSeconds(), 15, 20.1);
        clock += 21;
        latch.ThrowIfStopped();
    }

    [Fact]
    public void AnOlderDateOrAnUnreadableFileDoesNotLiftIt()
    {
        var latch = Latch();
        Press();
        Assert.True(latch.RemainingSeconds() > 0);
        File.SetLastWriteTimeUtc(StopFile, DateTime.UtcNow.AddHours(-1));
        Assert.True(latch.RemainingSeconds() > 0);
        using (new FileStream(StopFile, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.True(latch.RemainingSeconds() > 0);
    }

    [Fact]
    public void AFreshFileThatCannotBeOpenedStopsToo()
    {
        Press();
        var latch = Latch();
        using (new FileStream(StopFile, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.True(latch.RemainingSeconds() > 115);
        File.Delete(StopFile);
        Assert.True(latch.RemainingSeconds() > 115);
    }

    [Fact]
    public void OnlyTimeEndsItAndANewPressStartsItAgain()
    {
        var latch = Latch();
        Press();
        Assert.True(latch.RemainingSeconds() > 115);
        clock += 121;
        Assert.Equal(0, latch.RemainingSeconds());  // the same file never stops twice
        Press();
        Assert.True(latch.RemainingSeconds() > 115);
    }

    [Fact]
    public void AnOldFileStopsNothingAndAFutureDateStopsNoLongerThanAPress()
    {
        Press(secondsAgo: 300);
        Latch().ThrowIfStopped();
        Press(secondsAgo: 60);
        Assert.InRange(Latch().RemainingSeconds(), 50, 60.1);
        Press(secondsAgo: -3600);
        var latch = Latch();
        Assert.Equal(120, latch.RemainingSeconds(), 0.001);
        clock += 121;
        Assert.Equal(0, latch.RemainingSeconds());
    }

    [Fact]
    public async Task APressBetweenTwoGesturesIsHeldEvenIfItsFileIsGoneBeforeTheNext()
    {
        var latch = Latch();
        latch.Watch();
        Press();
        // Read by the watch alone: nothing here asks the latch before the file is gone.
        await Task.Delay(1500, TestContext.Current.CancellationToken);
        File.Delete(StopFile);
        Assert.Throws<NativeSafety.EmergencyStop>(latch.ThrowIfStopped);
    }

    [Fact]
    public void TheGuardOfTheGesturesUsesTheLatch()
    {
        NativeSafety.StopForTest.Value = Latch();
        try
        {
            NativeSafety.StopGuard();
            Press();
            Assert.Throws<NativeSafety.EmergencyStop>(NativeSafety.StopGuard);
            File.Delete(StopFile);
            var error = Assert.Throws<NativeSafety.EmergencyStop>(NativeSafety.StopGuard);
            Assert.Contains("do not bypass", error.Message, StringComparison.Ordinal);
        }
        finally { NativeSafety.StopForTest.Value = null; }
    }

    private static string EntryPoint([CallerFilePath] string source = "") =>
        Path.GetFullPath(Path.Join(Path.GetDirectoryName(source)!, "..", "native", "Program.cs"));

    [Theory]
    [InlineData("--http")]
    [InlineData("--mcp")]
    public void TheServersWatchTheFileFromTheirStart(string mode)
    {
        // Source check: the watch belongs to the entry points, so that a server built inside a test never reads the real file.
        var program = File.ReadAllText(EntryPoint());
        var start = program.IndexOf($"args.Contains(\"{mode}\"", StringComparison.Ordinal);
        Assert.True(start >= 0);
        Assert.Contains("NativeSafety.WatchStop();", program[start..program.IndexOf("return 0;", start, StringComparison.Ordinal)], StringComparison.Ordinal);
    }
}
