using System.Security.Cryptography;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using NexusAndroid.Tests.Advanced;

namespace NexusAndroid.Tests.Registration;

/// <summary>What the engine leaves on the PC, and the packages the MCP registry is told about.</summary>
public sealed class LocalFilesTests
{
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    /// <summary>23/12/2026: the 118 MB Settings APK of a phone stayed on the PC after its index was built.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheSettingsApkAndTheIndexesOfOtherVersionsDoNotStay(bool indexed)
    {
        var phone = new FixturePhone();
        var adb = new FixtureAdb(phone);
        var state = Path.Join(TestPaths.Root, "local-files-" + Guid.NewGuid().ToString("N"));
        var root = Path.Join(state, "map", Hash(adb.Identity)[..12].ToLowerInvariant());
        Directory.CreateDirectory(root);
        var current = Path.Join(root, "settings-" + Hash("native-index-5|fr-FRversionCode=7lastUpdateTime=fixture|/fixture/settings.apk|12345:fixture|fixture/build")[..16] + ".json");
        var old = Path.Join(root, "settings-0123456789ABCDEF.json");
        if (indexed)
            File.WriteAllText(current, """[{"title": "Notifications", "path": "Settings > Notifications", "key": "notification_badging", "component": "com.android.settings/.Settings", "orphan": false}]""");
        File.WriteAllText(old, "[]");
        File.WriteAllText(Path.Join(root, "settings.apk"), "not an apk");
        File.WriteAllText(Path.Join(root, "notes.json"), "{}");
        var engine = new NativeEngine(adb, phone, state, () => throw new InvalidOperationException("no input here"));
        var find = new JsonObject { ["action"] = "find", ["query"] = "Notifications" };
        if (indexed)
            engine.Execute("map", find);
        else  // the APK cannot be read: it does not stay either, and the former index is not lost for nothing
            Assert.ThrowsAny<Exception>(() => engine.Execute("map", find));
        Assert.False(File.Exists(Path.Join(root, "settings.apk")));
        Assert.Equal(indexed, File.Exists(current));
        Assert.Equal(!indexed, File.Exists(old));
        Assert.True(File.Exists(Path.Join(root, "notes.json")));
    }

    [Fact]
    public void OnlyThisEnginesPhoneHelperStays()
    {
        var folder = Path.Join(TestPaths.Root, "helpers-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Join(folder, "nexus-query-000000000000.dex"), "old");
        File.WriteAllText(Path.Join(folder, "other.dex"), "not ours");
        var helper = new AndroidQuery(new FixtureAdb(new FixturePhone())).LocalHelper(folder);
        Assert.Equal(new[] { helper, Path.Join(folder, "other.dex") }.Order(StringComparer.Ordinal), Directory.GetFiles(folder).Order(StringComparer.Ordinal));
        Assert.NotEmpty(File.ReadAllBytes(helper));
    }

    [Fact]
    public void TheRegistryListsBothBundlesOfThisVersion()
    {
        var server = JsonNode.Parse(File.ReadAllText(Server()))!;
        Assert.Equal(Program.Version, (string?)server["version"]);
        var packages = server["packages"]!.AsArray();
        var release = $"https://github.com/pironjulien/NexusAndroid/releases/download/v{Program.Version}/";
        Assert.Equal([release + "nexus-android.mcpb", release + "nexus-android-arm64.mcpb"], packages.Select(p => (string)p!["identifier"]!));
        Assert.All(packages, p => Assert.Equal(Program.Version, (string?)p!["version"]));
        Assert.Equal(packages[0]!["environmentVariables"]!.ToJsonString(), packages[1]!["environmentVariables"]!.ToJsonString());
    }
    private static string Server([CallerFilePath] string source = "") => Path.GetFullPath(Path.Join(Path.GetDirectoryName(source)!, "..", "server.json"));
}
