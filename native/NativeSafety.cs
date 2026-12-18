using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NexusAndroid;

public static partial class NativeSafety
{
    // Boundary filter (host, connection, step, timer): every failure is reported or contained, except the fatal ones
    // the process cannot recover from, which must still bring it down.
    public static bool Recoverable(Exception error) => error is not (OutOfMemoryException or InsufficientExecutionStackException);
    /// <summary>A guard rail stopped the gesture before anything reached the phone (confirmation or accord missing,
    /// password field, protected app): the common journal counts it as "refus", not as a failure.</summary>
    public sealed class GuardRefusal(string message) : InvalidOperationException(message);
    /// <summary>The user's emergency stop (~\.nexus\stop) halted the call: journaled as "arrêt".</summary>
    public sealed class EmergencyStop(string message) : InvalidOperationException(message);
    /// <summary>The user had the phone in hand for the whole wait, so nothing was sent: journaled as "différé".</summary>
    public sealed class UserActive(string message) : InvalidOperationException(message);
    /// <summary>The ADB link dropped while a command that changes the phone was being sent: it may or may not have
    /// arrived. Reported as "?" (unknown effect), never as a plain failure, so nothing is redone blindly.</summary>
    public sealed class LinkLost(string message, Exception inner) : IOException(message, inner);
    public static readonly AsyncLocal<string?> Session = new();
    public static readonly AsyncLocal<CancellationToken> Cancellation = new();
    /// <summary>The other phone the current call targets (device argument), as "name (serial)"; null for the registered
    /// phone. Part of every confirmed action, so an accord given for one phone never acts on another.</summary>
    public static readonly AsyncLocal<string?> Device = new();
    private static readonly ConcurrentDictionary<string, (string Session, string Action, DateTimeOffset Until)> Accords = new();
    private static readonly byte[] SealKey = RandomNumberGenerator.GetBytes(32);
    public static void ForgetSession(string session) { foreach (var item in Accords.Where(p => p.Value.Session == session)) Accords.TryRemove(item.Key, out _); }
    public static string Seal(string text) => Convert.ToHexString(HMACSHA256.HashData(SealKey, Encoding.UTF8.GetBytes(text)))[..20];
    private static readonly JsonObject Policy = LoadPolicy();
    private static JsonObject LoadPolicy()
    {
        using var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("garde-fous.json")!);
        return JsonNode.Parse(reader.ReadToEnd())!.AsObject();
    }
    public static string Comparable(string value) => Regex.Replace(string.Concat(value.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.Format))).ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ").Trim();
    private static readonly Dictionary<char, char> UpperMap = new Dictionary<char, char> { ['А'] = 'A', ['В'] = 'B', ['Е'] = 'E', ['К'] = 'K', ['М'] = 'M', ['Н'] = 'H', ['О'] = 'O', ['Р'] = 'P', ['С'] = 'C', ['Т'] = 'T', ['У'] = 'Y', ['Х'] = 'X', ['І'] = 'I', ['Ј'] = 'J', ['Ѕ'] = 'S', ['Α'] = 'A', ['Β'] = 'B', ['Ε'] = 'E', ['Ζ'] = 'Z', ['Η'] = 'H', ['Ι'] = 'I', ['Κ'] = 'K', ['Μ'] = 'M', ['Ν'] = 'N', ['Ο'] = 'O', ['Ρ'] = 'P', ['Τ'] = 'T', ['Υ'] = 'Y', ['Χ'] = 'X' };
    private static readonly Dictionary<char, char> LowerMap = new Dictionary<char, char> { ['а'] = 'a', ['в'] = 'b', ['е'] = 'e', ['к'] = 'k', ['м'] = 'm', ['н'] = 'h', ['о'] = 'o', ['р'] = 'p', ['с'] = 'c', ['т'] = 't', ['у'] = 'y', ['х'] = 'x', ['і'] = 'i', ['ј'] = 'j', ['ѕ'] = 's', ['ԁ'] = 'd', ['ԛ'] = 'q', ['ԝ'] = 'w', ['һ'] = 'h', ['ӏ'] = 'l', ['α'] = 'a', ['β'] = 'b', ['ε'] = 'e', ['η'] = 'n', ['ι'] = 'i', ['κ'] = 'k', ['ν'] = 'v', ['ο'] = 'o', ['ρ'] = 'p', ['τ'] = 't', ['υ'] = 'u', ['χ'] = 'x', ['ω'] = 'w' };
    public static string Normalize(string value)
    {
        var visible = string.Concat(value.Normalize(NormalizationForm.FormKD).Replace("€", " eur ").Replace("$", " usd ").Replace("£", " gbp ").Replace("¥", " jpy ").Where(c => CharUnicodeInfo.GetUnicodeCategory(c) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format)).Select(c => UpperMap.GetValueOrDefault(c, c))).ToLowerInvariant();
        var mapped = string.Concat(visible.Select(c => LowerMap.GetValueOrDefault(c, c)));
        return Regex.Replace(mapped, @"[^a-z0-9]+", " ").Trim();
    }
    // One compiled alternation per policy list, built once: the ~70 patterns were rebuilt and the text re-normalized for
    // each of them on every guarded gesture (the static regex cache holds only 15). Same meaning: any pattern matches.
    private static readonly ConcurrentDictionary<string, Regex?> Compiled = new();
    private static bool Matches(string section, string key, string text)
    {
        var regex = Compiled.GetOrAdd(section + "\0" + key, _ =>
        {
            var patterns = Policy[section]?[key]?.AsArray().Select(p => "(?:" + p!.GetValue<string>() + ")").ToArray();
            return patterns is null || patterns.Length == 0 ? null : new Regex(@"\b(?:" + string.Join('|', patterns) + @")\b", RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(500));
        });
        return regex is not null && regex.IsMatch(Normalize(text));
    }
    public static bool Risky(string label) => Matches("confirmation", "motifs", label);
    public static bool Outward(string label) => Risky(label) && !Matches("accord", "motifs_locaux", label);
    public static bool ContextRisk(string label, string context) => Policy["confirmation"]?["contextes"]?.AsArray().OfType<JsonObject>().Any(c => Regex.IsMatch(Normalize(context), @"\b(?:" + c["titre"] + @")\b") && Regex.IsMatch(Normalize(label), @"\b(?:" + c["verbes"] + @")\b")) == true;
    public static void Require(JsonObject args, string exactAction, bool outward = false)
    {
        if (Device.Value is { Length: > 0 } device)
            exactAction = "on phone " + device + ": " + exactAction;
        if (!outward && args["confirm"]?.GetValue<bool>() != true)
            throw new GuardRefusal($"Confirmation required for this exact action: {Mask(exactAction)}. Set confirm=true only on the user's explicit order.");
        if (!outward)
            return;
        var supplied = args["accord"]?.GetValue<string>();
        if (args["confirm"]?.GetValue<bool>() == true && supplied is not null && Accords.TryGetValue(supplied, out var known) && known.Session == (Session.Value ?? "stdio") && Accords.TryRemove(supplied, out var saved) && saved.Until >= DateTimeOffset.UtcNow && saved.Action == exactAction)
            return;
        foreach (var stale in Accords.Where(x => x.Value.Until < DateTimeOffset.UtcNow))
            Accords.TryRemove(stale.Key, out _);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        Accords[token] = (Session.Value ?? "stdio", exactAction, DateTimeOffset.UtcNow.AddMinutes(10));
        throw new GuardRefusal($"Exact action requiring the user's agreement: {Mask(exactAction)}\nSingle-use accord={token}. Show this exact summary to the user, then retry only after their explicit yes. Any changed action invalidates it.");
    }
    public static JsonNode? MaskJson(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            var result = new JsonObject();
            foreach (var pair in obj)
            {
                result[pair.Key] = Regex.IsMatch(pair.Key, @"(?i)^(?:(?:access|refresh|id|auth|session|csrf|api|client)?[_-]?(?:token|secret|password|passwd|pwd|cookie|authorization|api[_-]?key|session[_-]?id|sid))$") ? JsonValue.Create("[masked]") : MaskJson(pair.Value);
            }

            return result;
        }
        if (node is JsonArray array)
            return new JsonArray(array.Select(MaskJson).ToArray());
        if (node is JsonValue value && value.TryGetValue<string>(out var text))
            return JsonValue.Create(Mask(text));
        return node?.DeepClone();
    }
    public static void StopGuard()
    {
        Cancellation.Value.ThrowIfCancellationRequested();
        var stop = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nexus", "stop");
        if (File.Exists(stop) && DateTime.UtcNow - File.GetLastWriteTimeUtc(stop) < TimeSpan.FromSeconds(120))
            throw new EmergencyStop("Emergency stop requested by the user: no action for 120 seconds; do not bypass.");
    }
    private static readonly Regex CodeWords = new(@"code|\b(?:codigo|codice|clave\b|contrasena|kennwort|passwort|bestatig|token\b|otp\b|pin\b|passcode|mot de passe|password|2fa\b|log[- ]?in\b|login|sign[- ]?in\b|connexion|securit|verif|valid|confirm|authentif|authentic|identifiant|usage unique|one[- ]?time)", RegexOptions.IgnoreCase);
    /// <summary>Each character without its accents (one plain character, else unchanged); typographic apostrophes as '.</summary>
    private static string CodePlain(string text) => string.Concat(text.Select(c =>
    {
        if (char.IsSurrogate(c))
            return c.ToString();
        if (c is '’' or '‘' or 'ʼ')
            return "'";
        var plain = new string(c.ToString().Normalize(NormalizationForm.FormKD)
            .Where(x => CharUnicodeInfo.GetUnicodeCategory(x) != UnicodeCategory.NonSpacingMark).ToArray());
        return plain.Length == 1 ? plain : c.ToString();
    }));
    public static bool HasCodeKeyword(params string[] values) => values.Any(t => CodeWords.IsMatch(CodePlain(t)));
    private static bool OwnAccord(string token) => Accords.TryGetValue(token, out var accord) && accord.Session == (Session.Value ?? "stdio") && accord.Until >= DateTimeOffset.UtcNow;
    // Agreement tokens have a fixed format: never infer their sensitivity from entropy or nearby code words.
    // In particular, the generic scan sees `accord=<token>` as one word, which is not itself hexadecimal.
    private static string MaskForeignAccords(string text) => Regex.Replace(text, @"\b[a-fA-F0-9]{48}\b", m => OwnAccord(m.Value) ? m.Value : "[masked]");
    public static string MaskCodes(string text, bool context = false)
    {
        text = MaskForeignAccords(text);
        var protectedTokens = new Dictionary<string, string>();
        text = Regex.Replace(text, @"\b[a-f0-9]{48}\b", m =>
        {
            if (!OwnAccord(m.Value))
                return m.Value;
            var placeholder = char.ConvertFromUtf32(0xF0000 + protectedTokens.Count);
            protectedTokens[placeholder] = m.Value;
            return placeholder;
        });
        var words = CodeWords.Matches(CodePlain(text));
        if (!context && words.Count == 0)
        {
            foreach (var token in protectedTokens)
            {
                text = text.Replace(token.Key, token.Value, StringComparison.Ordinal);
            }

            return text;
        }
        text = Regex.Replace(text, @"(?<![\w-])(?=[A-Za-z0-9]*\d)(?=[A-Za-z0-9]*[A-Za-z])[A-Za-z0-9]{4,10}(?![\w-])", m => context || words.Any(k => m.Index - 60 <= k.Index + k.Length && k.Index <= m.Index + m.Length + 60) ? "[masked code]" : m.Value);
        text = Regex.Replace(text, @"(?<![\d,./$€£+-])(?<!\d[ -])(?!\d{1,2}-\d{1,2}-\d{2,4}(?!\d)|\d{4}-\d{1,2}-\d{1,2}(?!\d))(?:[A-Z]-)?\d(?:[ -]?\d){3,8}(?![ -]?\d|[.,/]\d|\s?(?:€|\$|£|eur\b|EUR\b|%))", "[masked code]");
        foreach (var token in protectedTokens)
        {
            text = text.Replace(token.Key, token.Value, StringComparison.Ordinal);
        }
        return text;
    }
    // Bank cards (Luhn key) and IBANs (country length, mod 97 key): masked everywhere, with no keyword. Candidate scan:
    // every start is tried and the union of the valid windows is masked. Card: its real groupings only (4-4-4-4 followed
    // or not by 1 to 3 digits, 4-6-5, 4-6-4, 4-4-5, 4-3-3-3, or one block of 15 to 19 digits: 13 and 14 glued digits are
    // EAN-13 and SIRET) and a card's first digit (2 to 6), or a calendar, a draw or a table of numbers would pass for a
    // card one time in ten. Between groups: one or two of space, no-break spaces, dash, dot, line break.
    private const string AccountSeparators = "   .\r\n-";
    private static readonly Regex DigitRun = new(@"(?<![0-9])[0-9]+(?:[   .\r\n-]{1,2}[0-9]+)*", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex DigitGroup = new("[0-9]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex IbanStart = new(@"(?<![A-Za-z0-9])[A-Za-z]{2}[0-9]{2}", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly HashSet<string> CardGroups = ["4,4,4,4", "4,4,4,4,1", "4,4,4,4,2", "4,4,4,4,3", "4,6,5", "4,6,4", "4,4,5", "4,3,3,3"];
    // IBAN length of each country (SWIFT IBAN registry): a start has only one possible end.
    private static readonly Dictionary<string, int> IbanLengths = (
        "AD24 AE23 AL28 AT20 AZ28 BA20 BE16 BG22 BH22 BI27 BR29 BY28 CH21 CR22 CY28 CZ24 DE22 DJ27 DK18 DO28 EE20 EG29 ES24 FI18 FK18 FO18 FR27 GB22 GE22 GI23 GL18 GR27 GT28 HN28 HR21 HU28 IE22 IL23 IQ23 IS26 IT27 JO30 KW30 KZ20 " +
        "LB28 LC32 LI21 LT20 LU20 LV21 LY25 MC27 MD24 ME22 MK19 MN20 MR27 MT31 MU30 NI28 NL18 NO15 OM23 PK24 PL28 PS29 PT25 QA29 RO24 RS22 RU33 SA24 SC31 SD18 SE24 SI19 SK24 SM27 SO23 ST25 SV28 TL23 TN24 TR26 UA29 VA22 VG24 XK20 YE30")
        .Split(' ').ToDictionary(entry => entry[..2], entry => int.Parse(entry[2..], CultureInfo.InvariantCulture));
    private static bool Luhn(string digits)
    {
        var total = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var n = (digits[digits.Length - 1 - i] - '0') * ((i & 1) == 1 ? 2 : 1);
            total += n > 9 ? n - 9 : n;
        }
        return total % 10 == 0;
    }
    /// <summary>Every group start is tried, each with its longest valid window (card grouping, Luhn); a letter glued in
    /// front is allowed ("n°4111…"), not one glued behind.</summary>
    private static IEnumerable<(int Start, int End)> CardSpans(string text)
    {
        foreach (Match run in DigitRun.Matches(text))
        {
            var groups = DigitGroup.Matches(run.Value).Select(g => (Start: run.Index + g.Index, End: run.Index + g.Index + g.Length)).ToList();
            for (var i = 0; i < groups.Count; i++)
            {
                var best = -1;
                var digits = "";
                for (var j = i; j < groups.Count; j++)
                {
                    digits += text[groups[j].Start..groups[j].End];
                    if (digits.Length > 19)
                        break;
                    var grouped = j == i ? digits.Length is >= 15 and <= 19 : CardGroups.Contains(string.Join(',', groups.Skip(i).Take(j - i + 1).Select(g => g.End - g.Start)));
                    var end = groups[j].End;
                    var glued = end < text.Length && (char.IsLetter(text[end]) || text[end] == '_');
                    if (grouped && digits[0] is >= '2' and <= '6' && digits.Distinct().Count() > 1 && Luhn(digits) && !glued)
                        best = j;
                }
                if (best >= 0)
                    yield return (groups[i].Start, groups[best].End);
            }
        }
    }
    private static bool IbanChar(char c) => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9';
    /// <summary>Each possible start (registry country code and 2 digits at the start of a word, any case) has one end:
    /// its country's length, separators (one or two) not counted, an end glued to a word allowed ("…189EUR"); masked
    /// when the mod 97 key is right.</summary>
    private static IEnumerable<(int Start, int End)> IbanSpans(string text)
    {
        foreach (Match found in IbanStart.Matches(text))
        {
            if (!IbanLengths.TryGetValue(found.Value[..2].ToUpperInvariant(), out var length))
                continue;
            var k = found.Index;
            var raw = new StringBuilder(length);
            while (k < text.Length && raw.Length < length)
            {
                if (AccountSeparators.Contains(text[k]) && k > found.Index)
                {
                    var gap = k;
                    while (gap < text.Length && gap - k < 2 && AccountSeparators.Contains(text[gap]))
                        gap++;
                    if (gap < text.Length && IbanChar(text[gap]))
                    {
                        k = gap; // one or two separators between two groups
                        continue;
                    }
                    break;
                }
                if (!IbanChar(text[k]))
                    break;
                raw.Append(char.ToUpperInvariant(text[k++]));
            }
            if (raw.Length != length)
                continue;
            var remainder = 0;
            foreach (var c in raw.ToString(4, length - 4) + raw.ToString(0, 4))
            {
                var value = c <= '9' ? c - '0' : c - 'A' + 10;
                remainder = (value > 9 ? remainder * 100 + value : remainder * 10 + value) % 97;
            }
            if (remainder == 1)
                yield return (found.Index, k);
        }
    }
    /// <summary>IBANs and cards looked for on the ORIGINAL text, spans merged then replaced at once: an IBAN followed by
    /// a card (or the reverse) lets nothing through. A span that holds an IBAN is called an IBAN.</summary>
    internal static string MaskAccounts(string text)
    {
        if (!text.Any(char.IsAsciiDigit))
            return text;
        var ibans = IbanSpans(text).ToList();
        var spans = ibans.Concat(CardSpans(text)).OrderBy(s => s.Start).ThenBy(s => s.End).ToList();
        if (spans.Count == 0)
            return text;
        var merged = new List<(int Start, int End)>();
        foreach (var span in spans)
        {
            if (merged.Count > 0 && span.Start <= merged[^1].End)
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, span.End));
            else
                merged.Add(span);
        }
        var output = new StringBuilder(text.Length);
        var last = 0;
        foreach (var (start, end) in merged)
        {
            output.Append(text, last, start - last).Append(ibans.Any(i => i.Start >= start && i.Start < end) ? "[masked IBAN]" : "[masked card]");
            last = end;
        }
        return output.Append(text, last, text.Length - last).ToString();
    }
    public static string Mask(string text, bool personal = false, bool codes = true)
    {
        text = MaskForeignAccords(text);
        text = Regex.Replace(text, @"(?i)\b(bearer\s+|(?:api[_ -]?key|access[_ -]?token|refresh[_ -]?token|password|secret|authorization)\s*[=:]\s*)[^\s,;\r\n]+", "$1[masked]");
        text = Regex.Replace(text, "(?i)\\b((?:access|refresh|id|auth|session|csrf|api|client)?[_-]?(?:token|secret|password|passwd|pwd|cookie|authorization|api[_-]?key|session[_-]?id|sid))([\\\"']?\\s*[:=]\\s*[\\\"']?)([^\\s\\\"',;&}\\]]{4,})", "$1$2[masked]");
        text = Regex.Replace(text, @"(?:sk-|sk_(?:live|test)_|rk_(?:live|test)_|gh[pousr]_|github_pat_|glpat-|AKIA|ASIA|xox[abposr]-|AIza|hf_|npm_|pypi-|SG\.|shpat_|ya29\.)[A-Za-z0-9._\-]{12,}|eyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]*", "[masked]");
        text = Regex.Replace(text, @"[A-Za-z0-9+/_=.~-]{20,}", m =>
        {
            var word = m.Value.TrimEnd('.');
            if (OwnAccord(word))
                return m.Value;
            var entropy = -word.GroupBy(c => c).Sum(g =>
            {
                var p = (double)g.Count() / word.Length;
                return p * Math.Log2(p);
            });
            var hex = word.Length >= 32 && Regex.IsMatch(word, @"\A[0-9a-fA-F]+\z") && entropy >= 3;
            var b64 = word.Length >= 32 && Regex.IsMatch(word, @"\A[A-Za-z0-9+/_=-]+\z") && word.Any(char.IsLower) && word.Any(char.IsUpper) && word.Any(char.IsDigit) && word.Count(c => c is '-' or '_') * 10 <= word.Length && entropy >= 3.5;
            return hex || b64 ? "[masked]" : m.Value;
        });
        text = MaskAccounts(text);
        if (codes)
            text = MaskCodes(text);
        if (personal)
        {
            text = Regex.Replace(text, @"[\w.+-]+@[\w.-]+\.[a-zA-Z]{2,}", "[email masked]");
            text = Regex.Replace(text, @"(?<!\w)(?:\+\d{1,3}[ .-]?)?(?:\d[ .-]?){9,12}(?!\w)", "[number masked]");
        }
        return text;
    }
    public static string Quote(string arg) => "'" + arg.Replace("'", "'\\''") + "'";
    public static string Package(string pkg)
    {
        if (!Regex.IsMatch(pkg, @"^[A-Za-z][\w]*(?:\.[A-Za-z][\w]*)+$"))
            throw new ArgumentException("Invalid Android package name");
        return pkg;
    }
    private static readonly string[] UserFolders = ["Downloads", "Documents", "Desktop", "Pictures", "Videos"];
    [System.Runtime.InteropServices.LibraryImport("kernel32.dll", EntryPoint = "GetLongPathNameW", StringMarshalling = System.Runtime.InteropServices.StringMarshalling.Utf16)]
    private static unsafe partial uint GetLongPathName(string path, char* buffer, uint size);
    /// <summary>An existing path with every 8.3 alias replaced by the name its folder lists; null when Windows cannot say.</summary>
    private static unsafe string? LongName(string path)
    {
        var buffer = new char[32768];
        fixed (char* start = buffer)
        {
            var length = GetLongPathName(path, start, (uint)buffer.Length);
            return length > 0 && length < buffer.Length ? new string(start, 0, (int)length) : null;
        }
    }
    public static string PcPath(string path, bool confirm)
    {
        if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal))
        {
            path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path[1..];
        }
        var real = Path.GetFullPath(path);
        // Resolve every existing link before testing boundaries (also covers links in a parent directory).
        var current = Path.GetPathRoot(real)!;
        // A colon after the drive names an NTFS stream (".env::$DATA", ".ssh::$INDEX_ALLOCATION"): the same file or
        // folder under a name the checks below would not recognize.
        if (real.AsSpan(current.Length).Contains(':'))
            throw new InvalidOperationException("Sensitive path refused (NTFS stream names are not accepted)");
        var parts = Path.GetRelativePath(current, real).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            current = Path.Join(current, part);
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (!info.Exists)
                continue;
            // The name as the folder lists it: a short 8.3 alias (NEXUSS~1 for NexusSecure, SSH~1 for .ssh) names the
            // same entry and would pass the name checks below.
            if (part.Contains('~') && LongName(current) is { } listed && !listed.Equals(current, StringComparison.OrdinalIgnoreCase))
            {
                current = listed;
                info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            }
            if (info.LinkTarget != null)
                current = info.ResolveLinkTarget(true)!.FullName;
        }
        real = current;
        var lower = real.ToLowerInvariant();
        if (Regex.IsMatch(lower, @"(^|[\\/])(?:nexussecure|administratif|\.ssh|\.gnupg|\.aws|\.azure|\.nexus|\.codex|\.claude|\.gemini|\.env(?:\.[^\\/]+)?)([\\/]|$)") || lower.Contains("\\start menu\\programs\\startup"))
            throw new InvalidOperationException("Sensitive path refused (secrets, identity, agent configuration or Windows startup)");
        var roots = new[] { Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetEnvironmentVariable("OneDrive") }.Where(p => !string.IsNullOrEmpty(p));
        if (!confirm && !roots.Any(r => UserFolders.Any(d => real.StartsWith(Path.Join(r!, d) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || real.Equals(Path.Join(r!, d), StringComparison.OrdinalIgnoreCase))))
            throw new InvalidOperationException("Path outside usual folders: confirm=true required");
        return real;
    }
    public static string PhonePath(string? path)
    {
        var value = (path ?? "/sdcard/Download").Replace('\\', '/').Replace("/storage/emulated/0", "/sdcard");
        if (!value.StartsWith('/'))
            value = "/sdcard/" + value;
        var clean = new List<string>();
        foreach (var part in value.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "..")
            {
                if (clean.Count > 0)
                    clean.RemoveAt(clean.Count - 1);
            }
            else if (part != ".")
                clean.Add(part);
        }
        var result = "/" + string.Join('/', clean);
        if (result != "/sdcard" && !result.StartsWith("/sdcard/", StringComparison.Ordinal))
            throw new InvalidOperationException("Only shared storage /sdcard is accessible");
        return result;
    }
}
