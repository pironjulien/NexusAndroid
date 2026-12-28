using System.IO.Compression;
using System.Text;

namespace NexusAndroid.Tests;

/// <summary>The settings map read from a Settings APK, on a small one written here in Android's binary XML.</summary>
public sealed class ApkSettingsIndexTests
{
    private sealed record Tag(string Name, (string Name, string Value)[] Attributes, params Tag[] Children);

    /// <summary>The root of every path was "Paramètres", whatever the language of the phone.</summary>
    [Theory]
    [InlineData("Einstellungen", "Settings app", "Einstellungen > Anzeige")]
    [InlineData("", "Settings app", "Settings app > Anzeige")]
    [InlineData("", "", "Settings > Anzeige")]
    public void PathsStartWithTheNameOfTheSettingsAppOnThePhone(string activity, string application, string path)
    {
        var apk = Path.Join(TestPaths.Root, "settings-" + Guid.NewGuid().ToString("N") + ".apk");
        using (var zip = ZipFile.Open(apk, ZipArchiveMode.Create))
        {
            Add(zip, "resources.arsc", [2, 0, 12, 0, 12, 0, 0, 0, 0, 0, 0, 0]);
            Add(zip, "AndroidManifest.xml", Xml(new("manifest", [("package", "com.android.settings")],
                new Tag("application", [("label", application)], new Tag("activity", [("name", ".Settings"), ("exported", "true"), ("label", activity)])))));
            Add(zip, "res/xml/top_level_settings.xml", Xml(new("PreferenceScreen", [], new Tag("SwitchPreference", [("title", "Anzeige"), ("key", "display")]))));
        }
        Assert.Equal(path, (string?)ApkSettingsIndex.Build(apk, "de", "DE").Single(e => (string?)e["key"] == "display")["path"]);
    }

    private static void Add(ZipArchive zip, string name, byte[] content)
    {
        using var stream = zip.CreateEntry(name).Open();
        stream.Write(content);
    }

    private static byte[] Chunk(ushort type, ushort header, byte[] rest) => [.. BitConverter.GetBytes(type), .. BitConverter.GetBytes(header), .. BitConverter.GetBytes(rest.Length + 8), .. rest];
    private static byte[] Ints(params int[] values) => [.. values.SelectMany(BitConverter.GetBytes)];
    private static byte[] Xml(Tag root)
    {
        var strings = new List<string>();
        int Id(string value)
        {
            if (!strings.Contains(value))
                strings.Add(value);
            return strings.IndexOf(value);
        }
        byte[] Element(Tag tag)
        {
            var attributes = tag.Attributes.SelectMany(a => Ints(-1, Id(a.Name), Id(a.Value), 8 | 3 << 24, Id(a.Value))).ToArray();
            return [.. Chunk(0x102, 16, [.. Ints(0, -1, -1, Id(tag.Name), 20 | 20 << 16, tag.Attributes.Length, 0), .. attributes]), .. tag.Children.SelectMany(Element), .. Chunk(0x103, 16, Ints(0, -1, -1, Id(tag.Name)))];
        }
        var elements = Element(root);
        var texts = new List<byte>();
        var offsets = new List<int>();
        foreach (var bytes in strings.Select(Encoding.UTF8.GetBytes))
        {
            offsets.Add(texts.Count);
            texts.AddRange([(byte)bytes.Length, (byte)bytes.Length, .. bytes, 0]);
        }
        var pool = Chunk(1, 28, [.. Ints(strings.Count, 0, 0x100, 28 + 4 * strings.Count, 0), .. Ints([.. offsets]), .. texts]);
        return Chunk(3, 8, [.. pool, .. elements]);
    }
}
