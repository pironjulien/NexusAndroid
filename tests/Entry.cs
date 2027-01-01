using System.Text.Json.Nodes;

namespace NexusAndroid.Tests;

/// <summary>xUnit's own entry point, plus one fixture mode: `--argv-fixture …` prints its arguments as JSON, so the
/// adb process test can prove each argument reaches a real child process unchanged (quotes, spaces, Unicode).</summary>
internal static class Entry
{
    /// <summary>An "adb pull" of this file never ends: it holds the half it wrote until it is killed.</summary>
    public const string SlowFile = "/sdcard/slow-copy-fixture.bin";
    public static bool SlowCopy(string[] args) => args.Contains("pull", StringComparer.Ordinal) && args.Contains(SlowFile, StringComparer.Ordinal);

    public static int Main(string[] args)
    {
        if (args.Contains("--argv-fixture", StringComparer.Ordinal))
        {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            Console.WriteLine(new JsonArray(args.Select(a => (JsonNode?)JsonValue.Create(a)).ToArray()).ToJsonString());
            return 0;
        }
        if (SlowCopy(args))
        {
            using var file = new FileStream(args[^1], FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            file.Write("half a file"u8);
            file.Flush(true);
            Thread.Sleep(30_000);
            return 0;
        }
        if (args.Any(arg => arg is "--server" or "--internal-msbuild-node"))
            return Xunit.MicrosoftTestingPlatform.TestPlatformTestFramework.RunAsync(args, SelfRegisteredExtensions.AddSelfRegisteredExtensions).GetAwaiter().GetResult();
        return Xunit.Runner.InProc.SystemConsole.ConsoleRunner.Run(args).GetAwaiter().GetResult();
    }
}
