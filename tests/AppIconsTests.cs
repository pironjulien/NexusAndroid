using System.Text;

namespace NexusAndroid.Tests;

/// <summary>The names of the icons of an app, read in its font files.</summary>
public sealed class AppIconsTests
{
    private static byte[] U16(params int[] values) => values.SelectMany(v => new[] { (byte)(v >> 8), (byte)v }).ToArray();
    private static byte[] U32(params long[] values) => values.SelectMany(v => U16((int)(v >> 16), (int)(v & 0xFFFF))).ToArray();

    private static byte[] Font(params (string Tag, byte[] Data)[] tables)
    {
        var (head, body) = (new List<byte>([.. U32(0x10000), .. U16(tables.Length, 0, 0, 0)]), new List<byte>());
        foreach (var (tag, data) in tables)
        {
            head.AddRange([.. Encoding.Latin1.GetBytes(tag), .. U32(0, 12 + 16 * tables.Length + body.Count, data.Length)]);
            body.AddRange(data);
        }
        return [.. head, .. body];
    }
    private static byte[] Cmap(params (int Rune, int Glyph)[] map) =>
        [.. U16(0, 1, 3, 10), .. U32(12), .. U16(12, 0), .. U32(16 + 12 * map.Length, 0, map.Length), .. map.SelectMany(m => U32(m.Rune, m.Rune, m.Glyph))];
    /// <summary>A font that names its glyphs, from the first one after .notdef.</summary>
    internal static byte[] Named(params (int Rune, string Name)[] glyphs) => Font(
        ("cmap", Cmap(glyphs.Select((g, i) => (g.Rune, i + 1)).ToArray())),
        ("post", [.. U32(0x20000), .. new byte[28], .. U16([glyphs.Length + 1, 0, .. glyphs.Select((_, i) => 258 + i)]), .. glyphs.SelectMany(g => (byte[])[(byte)g.Name.Length, .. Encoding.Latin1.GetBytes(g.Name)])]));

    [Fact]
    public void AFontNamesItsGlyphs()
    {
        var names = AppIcons.Names(Named((0xF0066, "attachment"), (0xE5D2, "menu_open"), (0xE601, "uniE601"), (0x41, "A"), (0xE700, "Pay now! \"x\"")));
        Assert.Equal("attachment", names[0xF0066]);
        Assert.Equal("menu-open", names[0xE5D2]);
        Assert.Equal("", names[0xE601]);   // a number is no name
        Assert.Equal("", names[0xE700]);   // nor is a sentence: what an app's file says is data
        Assert.DoesNotContain(0x41, names.Keys);
    }

    [Fact]
    public void LigaturesNameTheGlyphsOfMaterialIcons()
    {
        // "go" drawn as glyph 3: g is glyph 1, o is glyph 2.
        byte[] ligature = [.. U16(3, 2, 2)], set = [.. U16(1, 4), .. ligature], coverage = U16(1, 1, 1);
        byte[] table = [.. U16(1, 8 + set.Length, 1, 8), .. set, .. coverage], lookup = [.. U16(4, 0, 1, 8), .. table];
        byte[] gsub = [.. U16(1, 0, 0, 0, 10), .. U16(1, 4), .. lookup];
        var cmap = Cmap(('g', 1), ('o', 2), (0xE5C4, 3), (0xE5C5, 4));
        var names = AppIcons.Names(Font(("cmap", cmap), ("post", U32(0x30000)), ("GSUB", gsub)));
        Assert.Equal("go", names[0xE5C4]);
        Assert.Equal("", names[0xE5C5]);
    }

    [Fact]
    public void ACharacterDrawnBySeveralFontsKeepsTheirNamesOrNone()
    {
        var merged = AppIcons.Merge([
            new() { [1] = "send", [2] = "plus", [3] = "menu", [4] = "a1", [5] = "one", [6] = "checkbox-blank-circle-outline" },
            new() { [1] = "display", [2] = "plus", [3] = "", [4] = "b1", [6] = "radiobox-blank" },
            new() { [4] = "c1" }, new() { [4] = "d1" }]);
        Assert.Equal("display or send", merged[1]);
        Assert.Equal("plus", merged[2]);
        Assert.DoesNotContain(3, merged.Keys);
        Assert.DoesNotContain(4, merged.Keys);
        Assert.DoesNotContain(6, merged.Keys);
        Assert.Equal("one", merged[5]);
    }

    [Fact]
    public void ABrokenFontIsAnErrorOfTheFile()
    {
        var font = Named((0xF0066, "attachment"));
        foreach (var length in new[] { 0, 3, 12, 40, font.Length - 5 })
            Assert.Throws<InvalidDataException>(() => AppIcons.Names(font[..length]));
        for (var i = 0; i < font.Length; i++)
        {
            var bad = (byte[])font.Clone();
            bad[i] = 0xFF;
            Assert.True(Record.Exception(() => AppIcons.Names(bad)) is null or InvalidDataException);
        }
    }

    [Fact]
    public void AFontThatClaimsTooMuchIsGivenUpAtOnce()
    {
        // 40,000 groups that each cover 65,536 characters: minutes of work in half a megabyte.
        const int Groups = 40_000;
        var group = U32(0xF0000, 0xFFFFF, 1);
        byte[] cmap = [.. U16(0, 1, 3, 10), .. U32(12), .. U16(12, 0), .. U32(16 + 12 * Groups, 0, Groups), .. Enumerable.Repeat(group, Groups).SelectMany(g => g)];
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Throws<InvalidDataException>(() => AppIcons.Names(Font(("cmap", cmap))));
        Assert.True(clock.ElapsedMilliseconds < 2000, clock.ElapsedMilliseconds + " ms");
    }

    [Fact]
    public void OnlyFontsOfTheAppAreListed() => Assert.Equal([("assets/fonts/Material Icons.ttf", 356840), ("res/font/a_b.otf", 12)], AppIcons.Listed(
        "Archive:  base.apk\n  Length      Date    Time    Name\n---------  ---------- -----   ----\n   356840  1981-01-01 01:01   assets/fonts/Material Icons.ttf\n       12  1981-01-01 01:01   res/font/a_b.otf\n        9  1981-01-01 01:01   assets/x'; rm -rf y.ttf\n        9  1981-01-01 01:01   lib/x.so\n"));
}
