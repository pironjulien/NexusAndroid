using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NexusAndroid;

/// <summary>What the icons of an app are called. React Native apps (and others) draw their buttons with an icon font: the
/// tree then holds a private character ("󰁦") where a person sees a paperclip, and an agent asked for an image to know. The app's
/// own font files name each glyph ("attachment"). These names are only shown: no guard reads them, and a button that has nothing
/// but an icon stays a button without a name.</summary>
internal static class AppIcons
{
    /// <summary>All the fonts of one app together: a dozen icon libraries weigh 5 MB.</summary>
    internal const int MaxBytes = 16_000_000;
    private const int MaxSteps = 2_000_000;
    internal static bool IsPrivate(int rune) => rune is >= 0xE000 and <= 0xF8FF or >= 0xF0000 and <= 0x10FFFD;

    /// <summary>The fonts of an APK, from `unzip -l`.</summary>
    internal static List<(string Path, int Size)> Listed(string listing) =>
        Regex.Matches(listing, @"(?m)^\s*(\d{1,9})\s+\S+\s+\S+\s+((?:assets|res)/[\w./ -]+\.(?:ttf|otf))\s*$").Select(m => (m.Groups[2].Value, int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))).ToList();

    /// <summary>The screen does not say which font drew a character: one that two or three fonts of the app draw under different
    /// names keeps them all ("display or send"); with more, when they are long, or when one of them leaves it unnamed, it has none.</summary>
    internal static Dictionary<int, string> Merge(IEnumerable<Dictionary<int, string>> fonts)
    {
        return fonts.SelectMany(f => f).GroupBy(p => p.Key, p => p.Value).Select(g => (Rune: g.Key, Names: g.Distinct().Order(StringComparer.Ordinal).ToList()))
            .Where(g => g.Names.Count <= 3 && !g.Names.Contains("")).Select(g => (g.Rune, Names: string.Join(" or ", g.Names))).Where(g => g.Names.Length <= 40).ToDictionary(g => g.Rune, g => g.Names);
    }

    /// <summary>The private characters a font draws, with the name it gives each ("" when it gives none).</summary>
    internal static Dictionary<int, string> Names(byte[] font)
    {
        try
        {
            return Read(font);
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            throw new InvalidDataException("Unreadable font", e);
        }
    }

    private static Dictionary<int, string> Read(byte[] font)
    {
        int U16(int at) => BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(at, 2));
        // What is counted in the file is not trusted: the largest fonts (65,000 glyphs, mapped twice) stay far below.
        var steps = 0;
        void Work(int more)
        {
            if (more < 0 || (steps += Math.Min(more, MaxSteps)) >= MaxSteps)
                throw new InvalidDataException("Unreadable font: too much to read");
        }
        int I32(int at) => checked((int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(at, 4)));
        var tables = new Dictionary<string, (int At, int Length)>();
        for (var i = 0; i < U16(4); i++)
            tables[Encoding.Latin1.GetString(font, 12 + 16 * i, 4)] = (I32(20 + 16 * i), I32(24 + 16 * i));
        if (!tables.TryGetValue("cmap", out var cmap))
            return [];
        var glyphs = new Dictionary<int, int>();
        void Map(int rune, int glyph)
        {
            if (glyph > 0 && (IsPrivate(rune) || rune is >= 0x20 and < 0x7F))
                glyphs.TryAdd(rune, glyph);
        }
        for (var i = 0; i < U16(cmap.At + 2); i++)
        {
            var at = cmap.At + I32(cmap.At + 8 + 8 * i);
            if (U16(at) == 12)
                for (var g = 0; g < I32(at + 12); g++)
                {
                    var (first, last, glyph) = (I32(at + 16 + 12 * g), I32(at + 20 + 12 * g), I32(at + 24 + 12 * g));
                    Work(1 + Math.Clamp(last - first, 0, 0xFFFF));
                    for (var rune = Math.Max(first, 0x20); rune <= Math.Min(last, Math.Min(first + 0xFFFF, 0x10FFFD)); rune++)
                        Map(rune, glyph + rune - first);
                }
            else if (U16(at) == 4)
            {
                var twice = U16(at + 6);
                for (var s = 0; s < twice; s += 2)
                {
                    var (last, first, delta, offset) = (U16(at + 14 + s), U16(at + 16 + twice + s), U16(at + 16 + 2 * twice + s), U16(at + 16 + 3 * twice + s));
                    Work(1 + Math.Max(0, last - first));
                    for (var rune = first; rune <= last && rune < 0xFFFF; rune++)
                    {
                        var glyph = offset == 0 ? rune : U16(at + 16 + 3 * twice + s + offset + 2 * (rune - first));
                        Map(rune, glyph == 0 ? 0 : glyph + delta & 0xFFFF);
                    }
                }
            }
        }
        var named = tables.TryGetValue("post", out var post) && I32(post.At) == 0x20000 ? Posted(post.At, post.Length) : [];
        if (named.Count == 0 && tables.TryGetValue("GSUB", out var gsub))
            named = Ligatures(gsub.At);
        return glyphs.Where(p => IsPrivate(p.Key)).ToDictionary(p => p.Key, p => named.TryGetValue(p.Value, out var name) ? Clean(name) : "");

        // The names of the glyphs, as the PostScript table gives them.
        Dictionary<int, string> Posted(int at, int length)
        {
            var names = new List<string>();
            var count = U16(at + 32);
            for (var p = at + 34 + 2 * count; p < at + length; p += 1 + font[p])
                names.Add(Encoding.Latin1.GetString(font, p + 1, font[p]));
            return Enumerable.Range(0, count).Select(g => (Glyph: g, Name: U16(at + 34 + 2 * g) - 258)).Where(g => g.Name >= 0 && g.Name < names.Count).ToDictionary(g => g.Glyph, g => names[g.Name]);
        }
        // Google's Material Icons name nothing there: a page writes "attach_file", which a ligature turns into the glyph.
        Dictionary<int, string> Ligatures(int at)
        {
            var letters = glyphs.Where(p => !IsPrivate(p.Key)).GroupBy(p => p.Value).ToDictionary(g => g.Key, g => (char)g.First().Key);
            var names = new Dictionary<int, string>();
            var lookups = at + U16(at + 8);
            for (var l = 0; l < U16(lookups); l++)
            {
                var lookup = lookups + U16(lookups + 2 + 2 * l);
                for (var s = 0; s < U16(lookup + 4); s++)
                {
                    Work(1);
                    var (kind, table) = (U16(lookup), lookup + U16(lookup + 6 + 2 * s));
                    if (kind == 7)
                        (kind, table) = (U16(table + 2), table + I32(table + 4));
                    if (kind != 4)
                        continue;
                    var firsts = Covered(table + U16(table + 2));
                    for (var f = 0; f < Math.Min(U16(table + 4), firsts.Count); f++)
                    {
                        var set = table + U16(table + 6 + 2 * f);
                        Work(1);
                        for (var g = 0; g < U16(set); g++)
                        {
                            var ligature = set + U16(set + 2 + 2 * g);
                            Work(1 + U16(ligature + 2));
                            var parts = Enumerable.Range(0, Math.Max(0, U16(ligature + 2) - 1)).Select(c => U16(ligature + 4 + 2 * c)).Prepend(firsts[f]).ToList();
                            if (parts.All(letters.ContainsKey))
                                names.TryAdd(U16(ligature), string.Concat(parts.Select(c => letters[c])));
                        }
                    }
                }
            }
            return names;
        }
        List<int> Covered(int at)
        {
            var glyphs = new List<int>();
            for (var i = 0; i < U16(at + 2); i++)
            {
                var (first, last) = U16(at) == 1 ? (U16(at + 4 + 2 * i), U16(at + 4 + 2 * i)) : (U16(at + 4 + 6 * i), U16(at + 6 + 6 * i));
                Work(1 + Math.Max(0, last - first));
                for (var glyph = first; glyph <= last; glyph++)
                    glyphs.Add(glyph);
            }
            return glyphs;
        }
    }

    /// <summary>Words, or "": "uniE601" and "glyph12" say nothing. An app's file is data: letters, digits and hyphens only.</summary>
    private static string Clean(string name)
    {
        var words = name.Trim().Replace('_', '-').ToLowerInvariant();
        return Regex.IsMatch(words, @"\A[a-z0-9]+(?:-[a-z0-9]+)*\z") && words.Length is > 1 and <= 40 && words.Any(char.IsAsciiLetter)
            && !Regex.IsMatch(words, @"\A(?:uni|u|glyph|icon|char|cid|g)?-?[0-9a-f]*[0-9][0-9a-f]*\z") ? words : "";
    }
}
