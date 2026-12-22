using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NexusAndroid;

/// <summary>The shared policy (garde-fous.json) compiled once: outward and irreversible words, on the comparable text and
/// on the original one for the scripts the comparable text drops, generic verbs of a payment or reset screen, the words of
/// a dialog that deletes for good, and the signs of a text aimed at an AI. A policy without one of these sections is
/// refused by name, never silently weaker: the gestures it guards are refused, reads go on.</summary>
internal sealed class SafetyPolicy
{
    private static readonly TimeSpan MatchTime = TimeSpan.FromMilliseconds(500);
    internal sealed record ContextRule(Regex Title, Regex Verbs, bool Payment);

    /// <summary>Outward words, those that only delete or reset something here (Local) apart.</summary>
    internal required Regex Verbs { get; init; }
    internal required Regex Price { get; init; }
    internal required Regex PriceToPay { get; init; }
    internal required Regex Local { get; init; }
    internal required Regex OutwardScripts { get; init; }
    internal required Regex LocalScripts { get; init; }
    internal required ContextRule[] Contexts { get; init; }
    internal required Regex[] Injections { get; init; }
    // "Delete", "for good", "the bin", "no": each on the comparable text and on the original one.
    private (Regex Latin, Regex Script) verb, permanence, bin, binUnused, refusal;
    private Regex fromBin = null!;

    private static readonly Lazy<SafetyPolicy> Shipped = new(() =>
    {
        using var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("garde-fous.json")!);
        return Load(reader.ReadToEnd());
    });
    /// <summary>Another policy for the calls of this flow (tests); null: the one shipped in the engine.</summary>
    internal static readonly AsyncLocal<Lazy<SafetyPolicy>?> Instead = new();
    /// <summary>The policy in force. Unusable, it refuses the gesture that asked for it, and only that.</summary>
    internal static SafetyPolicy Current
    {
        get
        {
            try
            {
                return (Instead.Value ?? Shipped).Value;
            }
            catch (InvalidDataException e)
            {
                throw new NativeSafety.GuardRefusal($"Safety policy unusable: {e.Message}. Every gesture it guards is refused, nothing was sent; reading still works. Reinstall NexusAndroid.", "policy");
            }
        }
    }

    /// <exception cref="InvalidDataException">Not a policy, or a section is missing, empty or invalid: named in the message.</exception>
    internal static SafetyPolicy Load(string text)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(text);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException("garde-fous.json is not valid JSON: " + e.Message, e);
        }
        JsonNode At(string path)
        {
            var (node, reached) = (root, "");
            foreach (var name in path.Split('.'))
            {
                reached += (reached.Length > 0 ? "." : "") + name;
                node = (node as JsonObject)?[name] ?? throw Missing(reached);
            }
            return node!;
        }
        InvalidDataException Missing(string path) => new($"section {path} missing from garde-fous.json (version {(root as JsonObject)?["version"]?.ToString() ?? "unknown"}), which is older than this engine or damaged");
        string[] List(string path)
        {
            var list = At(path) is JsonArray items ? items.Select(i => i is JsonValue v && v.TryGetValue<string>(out var word) ? word : "").ToArray() : [];
            return list.Length > 0 && list.All(w => w.Length > 0) ? list : throw new InvalidDataException($"section {path} of garde-fous.json holds no usable list of patterns");
        }
        string One(string path) => At(path) is JsonValue v && v.TryGetValue<string>(out var word) && word.Length > 0 ? word : throw new InvalidDataException($"section {path} of garde-fous.json is empty");
        // A pattern of one file is checked alone too: "a)|(b" would only compile once joined to its neighbours.
        Regex Compiled(string path, string pattern, IEnumerable<string> parts)
        {
            try
            {
                foreach (var part in parts)
                    _ = new Regex(part, RegexOptions.CultureInvariant);
                return new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant, MatchTime);
            }
            catch (ArgumentException e)
            {
                throw new InvalidDataException($"section {path} of garde-fous.json holds an invalid pattern: {e.Message}", e);
            }
        }
        Regex Whole(string path, params string[] words) => Compiled(path, @"\b(?:" + Either(words) + @")\b", words);
        Regex Anywhere(string path, params string[] words) => Compiled(path, Either(words), words);
        (Regex, Regex) Deletion(string name, string latin, string script) =>
            (Whole("confirmation.suppression_definitive." + name, One("confirmation.suppression_definitive." + name), latin),
             Anywhere("confirmation.suppression_definitive.ecritures." + name, One("confirmation.suppression_definitive.ecritures." + name), script));

        var confirmed = List("confirmation.motifs");
        var local = List("accord.motifs_locaux");
        // The two price patterns ("12 99 eur", "eur 12") are judged apart: a price names a button only when the label is
        // short. A pattern reworded in the shared file falls back among the verbs, judged as strictly as before.
        static bool PricePattern(string pattern) => pattern.Contains(@"\d+", StringComparison.Ordinal) && pattern.Contains("(eur|", StringComparison.Ordinal);
        var price = Whole("confirmation.motifs", confirmed.Where(PricePattern).DefaultIfEmpty("(?!)").ToArray());
        if (At("confirmation.contextes") is not JsonArray { Count: > 0 } contexts)
            throw new InvalidDataException("section confirmation.contextes of garde-fous.json holds no rule");
        return new SafetyPolicy
        {
            Verbs = Whole("confirmation.motifs", confirmed.Except(local).Where(p => !PricePattern(p)).DefaultIfEmpty("(?!)").ToArray()),
            Price = price,
            PriceToPay = new Regex($@"\b(?:{OutwardWords.PaymentVerbs})\b.{{0,40}}(?:{price})|(?:{price}).{{0,40}}\b(?:{OutwardWords.PaymentVerbs})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTime),
            Local = Whole("accord.motifs_locaux", [.. local, .. DeletionWords.Local]),
            OutwardScripts = Anywhere("confirmation.motifs_ecritures.sortants", List("confirmation.motifs_ecritures.sortants")),
            LocalScripts = Anywhere("confirmation.motifs_ecritures.locaux", List("confirmation.motifs_ecritures.locaux")),
            Contexts = Enumerable.Range(0, contexts.Count).Select(i => new ContextRule(
                Whole("confirmation.contextes", ContextWords(contexts[i], "titre")),
                Whole("confirmation.contextes", ContextWords(contexts[i], "verbes")),
                ContextWords(contexts[i], "quoi").Contains("paiement", StringComparison.OrdinalIgnoreCase))).ToArray(),
            Injections = List("injection.motifs").Select(p => Compiled("injection.motifs", @"\b(?:" + p + ")", [p])).ToArray(),
            verb = Deletion("verbe", DeletionWords.Verb, DeletionWords.VerbScript),
            permanence = Deletion("permanence", DeletionWords.Permanence + "|" + One("confirmation.suppression_definitive.irreversible"), DeletionWords.PermanenceScript + "|" + One("confirmation.suppression_definitive.ecritures.irreversible")),
            bin = Deletion("corbeille", DeletionWords.Bin, DeletionWords.BinScript),
            binUnused = (Whole("confirmation.suppression_definitive.corbeille", Bin(DeletionWords.BinUnused, One("confirmation.suppression_definitive.corbeille"), DeletionWords.Bin)),
                Anywhere("confirmation.suppression_definitive.ecritures.corbeille", Bin(DeletionWords.BinUnusedScript, One("confirmation.suppression_definitive.ecritures.corbeille"), DeletionWords.BinScript))),
            fromBin = Whole("confirmation.suppression_definitive.corbeille", Bin(DeletionWords.FromBin, One("confirmation.suppression_definitive.corbeille"), DeletionWords.Bin)),
            refusal = (Anywhere("confirmation.suppression_definitive.refus", One("confirmation.suppression_definitive.refus"), DeletionWords.Refusal),
                Anywhere("confirmation.suppression_definitive.ecritures.refus", One("confirmation.suppression_definitive.ecritures.refus"), DeletionWords.RefusalScript)),
        };
        static string ContextWords(JsonNode? rule, string name) => (rule as JsonObject)?[name]?.ToString() is { Length: > 0 } words ? words : throw new InvalidDataException($"a rule of section confirmation.contextes of garde-fous.json has no \"{name}\"");
        static string Bin(string pattern, params string[] words) => pattern.Replace("{bin}", Either(words), StringComparison.Ordinal);
        static string Either(IEnumerable<string> words) => string.Join('|', words.Select(w => "(?:" + w + ")"));
    }

    /// <summary>The original text for the scripts the comparable text drops: lower case, one form of each character,
    /// invisible characters removed.</summary>
    internal static string Script(string value) => Regex.Replace(string.Concat(value.Normalize(NormalizationForm.FormKC).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) is not UnicodeCategory.Format)).ToLowerInvariant(), @"\s+", " ").Trim();
    /// <summary>Whether a text holds letters the comparable text drops (Cyrillic, Arabic, Chinese, Japanese, Korean...).</summary>
    internal static bool OtherScript(string text) => text.Any(c => c >= '\u0400');

    private static bool Says((Regex Latin, Regex Script) words, string plain, string? script) => words.Latin.IsMatch(plain) || script is not null && words.Script.IsMatch(script);
    /// <summary>What one text says: a deletion, that it is for good, the bin.</summary>
    internal (bool Verb, bool Permanence, bool Bin) Deletion(string text)
    {
        var (plain, script) = (NativeSafety.Normalize(text), OtherScript(text) ? Script(text) : null);
        return (Says(verb, plain, script), Says(permanence, plain, script), Says(bin, plain, script));
    }
    private static readonly Regex ClauseEnd = new(@"[,;:.!?…–—。，、；：！？؟،\r\n]+", RegexOptions.CultureInvariant, MatchTime);
    /// <summary>Whether a text speaks of the bin as where things go, not only to say that it is not used, full or too small.</summary>
    internal bool GoesToBin(string text) => ClauseEnd.Split(text).Any(c => Deletion(c) is { Bin: true } said && NativeSafety.Normalize(c) is var plain &&
        !Says(binUnused, plain, OtherScript(c) ? Script(c) : null) && !(said.Verb && fromBin.IsMatch(plain) && !Restoring.IsMatch(plain)));
    private static readonly Regex Restoring = new(DeletionWords.Restores, RegexOptions.CultureInvariant, MatchTime);
    private static readonly (Regex Latin, Regex Script) Losing = (new(DeletionWords.Loses, RegexOptions.CultureInvariant, MatchTime), new(DeletionWords.LosesScript, RegexOptions.CultureInvariant, MatchTime));
    /// <summary>"Don't save": it refuses to keep, so it deletes. "No, keep it" is judged on its first clause and does not.</summary>
    internal static bool Loses(string label) => ClauseEnd.Split(label).FirstOrDefault(c => c.Trim().Length > 0) is { } first && Says(Losing, NativeSafety.Normalize(first), OtherScript(first) ? Script(first) : null);
    // "No, delete it", "No - delete it", "Cancel & delete", "Cancel and delete" and "Cancel account" begin like a refusal and are none.
    private static readonly Regex AfterNo = new(@"^\s*(\p{L}+(?:['’ ]\p{L}+){0,2})(?:\s*[,.!;:，、。！&/–—]\s*|\s+-\s+)(.+)$", RegexOptions.CultureInvariant | RegexOptions.Singleline, MatchTime);
    private static readonly Regex NoAnd = new(@"^\w+ (?:and|then|et|puis|und|y|e|en|i|ve) ", RegexOptions.CultureInvariant, MatchTime);
    private static readonly Regex CancelAccount = new(@"^(?:annuler|cancel|cancelar|annulla|annuleren|anuluj) .*\b(?:accounts?|comptes?|cuentas?|contas?|konto)\b", RegexOptions.CultureInvariant, MatchTime);
    /// <summary>A label that answers no, or only closes, keeps or explains: "Non", "Annuler", "Keep it".</summary>
    internal bool Refuses(string label)
    {
        var plain = NativeSafety.Normalize(label);
        if (!Says(refusal, plain, OtherScript(label) ? Script(label) : null) || Loses(label))
            return false;
        // "Don't delete, ..." has already refused the deletion itself.
        if (AfterNo.Match(label) is { Success: true } more && !Deletion(more.Groups[1].Value).Verb && Deletion(more.Groups[2].Value).Verb && !Refuses(more.Groups[2].Value))
            return false;
        return Deletion(label).Verb ? !NoAnd.IsMatch(plain) : !CancelAccount.IsMatch(plain);
    }
}
