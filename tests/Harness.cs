global using Xunit;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;

[assembly: AssemblyFixture(typeof(NexusAndroid.Tests.TestDataCleanup))]

namespace NexusAndroid.Tests;

/// <summary>Test data of this run: ~\.nexus\build\nexus-android\test-data\&lt;pid&gt; (never OneDrive or AppData), removed
/// after the last test. Files the engine must accept as ordinary PC files (transfers, recordings) cannot live under .nexus, which it
/// refuses as agent configuration: those go to a temporary folder of this run, removed as well.</summary>
internal static class TestPaths
{
    public static readonly string Root = Path.Join(
        Environment.GetEnvironmentVariable("USERPROFILE") is { Length: > 0 } home ? home : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".nexus", "build", "nexus-android", "test-data", Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
    public static readonly string Transfers = Path.Join(Path.GetTempPath(), "nexus-android-tests", Environment.ProcessId.ToString(CultureInfo.InvariantCulture));

    [ModuleInitializer]
    internal static void Offline()
    {
        if (Environment.GetCommandLineArgs().Contains("--argv-fixture", StringComparer.Ordinal) || Entry.SlowCopy(Environment.GetCommandLineArgs()))
            return;  // the argv-echo and slow copy children (Entry.cs) run no test
        Environment.SetEnvironmentVariable("NEXUS_ANDROID_KEEP_AWAKE", "0");
        Environment.SetEnvironmentVariable("NEXUS_JOURNAL", "0");
        Environment.SetEnvironmentVariable("NEXUS_ANDROID_ADB_DOWNLOAD", "0");
        Environment.SetEnvironmentVariable("NEXUS_ANDROID_ADB_SOCKET", "0");  // the adb server of this PC is never spoken to
        // Dates of a fixed year stay without it whatever day the tests run.
        NativeEngine.Today = () => new DateTime(2026, 12, 31);
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Transfers);
    }
}

/// <summary>Removes the test data of this run once its last test has ended, and first what runs that no longer exist left.
/// Never at process exit: xUnit ends a process still there 11 s after its tests with code 1, although all of them passed
/// (GitHub, 24/12/2026).</summary>
public sealed class TestDataCleanup : IDisposable
{
    public TestDataCleanup()
    {
        foreach (var run in new[] { TestPaths.Root, TestPaths.Transfers }.SelectMany(own => Directory.GetDirectories(Path.GetDirectoryName(own)!)))
            if (int.TryParse(Path.GetFileName(run), NumberStyles.None, CultureInfo.InvariantCulture, out var pid) && !Running(pid))
                Remove(run);
    }
    public void Dispose()
    {
        Remove(TestPaths.Root);
        Remove(TestPaths.Transfers);
    }
    private static bool Running(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return true;
        }
        catch (ArgumentException) { return false; }
    }
    private static void Remove(string folder)
    {
        try
        {
            Directory.Delete(folder, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* a file still held: the next run removes it */ }
    }
}

/// <summary>A contract suite written as ordered `Test(name, body)` calls sharing fixtures: run once, in declaration
/// order (later contracts build on the fixture state of earlier ones), each contract reported as its own test case.</summary>
internal sealed class ContractSuite(Action<Action<string, Action>> run)
{
    private readonly Lazy<Dictionary<string, Exception?>> results = new(() =>
    {
        var found = new Dictionary<string, Exception?>(StringComparer.Ordinal);
        run((name, body) =>
        {
            try
            {
                body();
                found[name] = null;
            }
            catch (Exception error) when (NativeSafety.Recoverable(error)) { found[name] = error; } // suite boundary: every failure is recorded against its own test case
        });
        return found;
    });

    /// <summary>Contract names, collected without running any contract body.</summary>
    public TheoryData<string> Names()
    {
        var names = new TheoryData<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        run((name, _) =>
        {
            if (!seen.Add(name))
                throw new InvalidOperationException("Duplicate contract name: " + name);
            names.Add(name);
        });
        return names;
    }

    public void Check(string name)
    {
        Assert.True(results.Value.TryGetValue(name, out var error), "contract not run: " + name);
        if (error is not null)
            Assert.Fail(error.GetType().Name + ": " + error.Message);
    }
}

public sealed class EngineContractTests
{
    private static readonly ContractSuite Suite = new(Engine.EngineContracts.Run);
    public static TheoryData<string> Contracts => Suite.Names();
    [Theory, MemberData(nameof(Contracts))] public void Contract(string name) => Suite.Check(name);
}

public sealed class AdvancedContractTests
{
    private static readonly ContractSuite Suite = new(Advanced.AdvancedContracts.Run);
    public static TheoryData<string> Contracts => Suite.Names();
    [Theory, MemberData(nameof(Contracts))] public void Contract(string name) => Suite.Check(name);
}

public sealed class ConnectionContractTests
{
    private static readonly ContractSuite Suite = new(Connection.ConnectionContracts.Run);
    public static TheoryData<string> Contracts => Suite.Names();
    [Theory, MemberData(nameof(Contracts))] public void Contract(string name) => Suite.Check(name);
}
