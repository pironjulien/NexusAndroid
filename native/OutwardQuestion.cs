using System.Text.RegularExpressions;

namespace NexusAndroid;

/// <summary>An outward word that is undone, refused or left: "Undo send", "Ne pas envoyer", "Continuer sans payer", "End
/// call". "Cancel and send" sends: a label that refuses something is judged clause by clause. Rules of NexusWindows
/// 3.23.1 (GardeFous.Undenied), so the same label asks the same thing on both.</summary>
internal static class Denials
{
    private static readonly TimeSpan MatchTime = TimeSpan.FromMilliseconds(500);
    private static Regex Words(string pattern, RegexOptions more = RegexOptions.None) => new(pattern, RegexOptions.CultureInvariant | more, MatchTime);
    private const string Denial = @"\b(do not|don t|dont|does not|doesn t|never|without|undo|cancel|leave|(?<!\b(week|back|front|high|low) )end|decline|pas|ne (plus|jamais)|sans|annul(er|ez)|quitt(er|ez)|sin|sem|senza|ohne|zonder|nicht|niet)\b";
    private static readonly Regex Denies = Words(Denial);
    private static readonly Regex DeniedVerb = Words(Denial + "( (the|this|that|my|your|a|any|le|la|l|les|ce|cet|cette|mon|ma|mes|votre|vos|un|une|de|d|du|zu|te|page|screen|s|me|m|vous))* $");
    // "You can't undo a payment": the refusal is itself refused.
    private static readonly Regex Negated = Words(@"\b(not|cannot|(can|won|don|couldn) t|never|unable|impossible|no (longer|way)|without|pas|plus|jamais|sans)( \w+){0,6} $");
    // Ending one is an outward action of its own.
    private static readonly Regex Subscribed = Words(@"\b(trial|essai|subscription|abonnement)\b");
    internal static readonly Regex Clauses = Words(@"[,;:.!?()&+/、。，–—\n\r]|\s-\s|\b(and|then|but|et|puis|mais|und|aber|y|e|ed|en|maar|ve|i)\b", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture);
    /// <summary>The word of the list that the text really says, else "".</summary>
    /// <param name="flat">The text, normalized.</param>
    internal static string Undenied(string label, string flat, Regex words)
    {
        var first = words.Match(flat).Value;
        if (first.Length == 0 || !Denies.IsMatch(flat))
            return first;
        foreach (var clause in Clauses.Split(label).Select(NativeSafety.Normalize))
        {
            for (var match = words.Match(clause); match.Success; match = match.NextMatch())
            {
                var before = clause[..match.Index];
                if (DeniedVerb.Match(before) is not { Success: true } denial || Negated.IsMatch(before[..denial.Index]) || Subscribed.IsMatch(match.Value))
                    return match.Value;
            }
        }
        return "";
    }
    private static readonly Regex Else = Words(@"^(ok|confirm(er|ez)?|valid(er|ez)|submit|soumettre)( (the|my|your|this|these|l|la|le|les|mon|ma|mes|votre|vos|cette|ce|ces))* " +
        "(choices?|choix|preferences?|feedback|cookies?( (choices|settings|preferences))?|(delivery |shipping |billing |e ?mail )?address(es)?|adresses?( (de|d) (livraison|facturation|expedition|e ?mail))?|" +
        @"(promo|coupon|voucher|discount) codes?|coupon|codes? (promo\w*|de reduction|avantage)|(delivery |time )+slots?|creneaux?( (de|d) (livraison|retrait))?|got it)$");
    /// <summary>"Confirm" or "OK" on a payment screen pays, except one of these objects: "Confirm my choices".</summary>
    internal static bool ConfirmsElse(string plain) => Else.IsMatch(plain);
}

/// <summary>The question a plain yes answers: "Yes" under "Send this message to everyone?" sends. Rules of NexusWindows
/// 3.23.1 (GestureLabels.Question).</summary>
internal static class OutwardQuestion
{
    private static readonly TimeSpan MatchTime = TimeSpan.FromMilliseconds(500);
    private const int EndOfText = 2000, LongestSentence = 400;
    private static Regex Words(string pattern, RegexOptions more = RegexOptions.None) => new(pattern, RegexOptions.CultureInvariant | more, MatchTime);
    private static readonly Regex Approval = Words("^(y|yes|yep|ok|okay|sure|i m sure|i am sure|i agree|agree|accept|approve|allow|continue|proceed|confirm|submit|go ahead|do it|o|oui|d accord|je suis (sur|d accord)|continuer|confirmer|valider|poursuivre|accepter|j accepte|je confirme|autoriser|" +
        @"j|ja|fortfahren|weiter|bestatigen|akzeptieren|si|sim|aceptar|aceitar|confirmar|continuar|prosseguir|de acuerdo|conferma\w*|continua|procedi|accetta|bevestigen|doorgaan|akkoord|tak|potwierdz\w*|kontynuuj|evet|tamam|onayla|devam)\b");
    private static readonly Regex ApprovalScript = Words("^(да|так|ок|подтвер|підтвер|продолж|продовж|是|好|确定|確定|確認|确认|继续|繼續|同意|はい|続行|承認|実行|예|네|확인|계속|نعم|موافق|متابعة|تأكيد)");
    private static readonly Regex GoesElsewhere = Words(@"^(continue|continuer|poursuivre) (?!(and|et|to (pay|order|send|publish)|anyway|quand meme|now|maintenant)\b)");
    private static readonly Regex Spoken = Words(
        @"\b(commenter|partager|repondre|postuler|(to|and|then|now|please|you) (post|comment(?! out)|order|share|reply|forward(?! ports?\b)|bid|donate|refund|book|reserve(?! ((some|the|more|\d+) )*(disk|space|gb|go|mb|mo|tb)\b))|" +
        @"transfer(er|ez)? ((de|l|the|this|your|my|some|all|les|des|le|cet|cette|mon|votre) )*(money|funds?|argent|fonds|amount|somme|montant|solde|balance|call|appel|domain|domaine|ownership|propriete|\d+)|place (this|an|the|your|my) order|" +
        @"(confirm(er|ez)?|valid(er|ez)|finalis(er|ez)|proceed with|go ahead with|proceder (a|au)) (la |le |l |ce |cet |cette |votre |ma |mon |your |my |the |this )?(reservation|booking|transfert|transfer|achat|envoi|commande|order|purchase)|" +
        @"regl(er|ez) (la |le |l |votre |ma |cette )?(facture|commande|achat|reservation|montant|solde)|rembours(er|ez)|" +
        @"enviar|publicar|comprar|pagar|compartir|compartilhar|reenviar|encaminhar|donar|doar|llamar|(confirmar|realizar|finalizar) (el |la |o |a |su |tu |seu )?(envio|pedido|compra|pago|pagamento)|" +
        @"inviare|pubblicare|acquistare|comprare|pagare|condividere|inoltrare|chiamare|(ab|ver)?senden|abschicken|veroffentlichen|kaufen|bezahlen|bestellen|uberweisen|weiterleiten|spenden|anrufen|verzenden|versturen|publiceren|kopen|betalen|overmaken|bellen)\b|" +
        @"^(post|share|order|forward(?! ports?\b)|reply|refund|book|reserve(?! ((some|the|\d+) )*(disk|space|gb|go|mb|mo|tb)\b))( (this|the|your|my|it|these|to|all|now|a|an|\d+)\b|$)");
    private static readonly Regex Asides = Words(@"\b(not|never|t|no longer) be able to (?!undo|cancel)\w.*$|\b(no longer|cannot|can t) (?!undo|cancel|be )\w.*$|\bne pour\w+ (plus|pas) (?!annul|revenir)\w.*$|" +
        @"\b(send|envoyer|senden|enviar) (you |vous )?(des |de )?notifications?$|\b(send|call|text|e ?mail) you\b|(?<!\b\w+ez )\b(vous|te|t) (envoyer|appeler|ecrire|transmettre)\b|\bbefore( (you|we|i|it|they))? \w+|\bavant (de |d |que (vous |nous |je )?)\w+");
    private static readonly Regex AsksWhich = Words(@"^(((a|de|sur|dans|to|in|on) )?(where|who|whom|whose|which|what|ou|qui|que|quel(le)?s?)|how|why|when|comment|pourquoi|quand)\b");
    private static readonly Regex Announces = Words(@"^((vous allez|vous etes sur le point|tu vas|(you are|you re) about to|you will|(this|it) will|(ceci|cela|cette action) va|your (card|account) will)\b)( (also|now|then|immediately|immediatement|maintenant|be|have to|need to|de|d))* ?");
    // "This message will be sent to 500 people. Continue?", never "No message...", nor what the maker or the user receives.
    private static readonly Regex WillBe = Words(@"\b(will be|sera|seront) ((also|now|immediately|immediatement|ensuite) )?(sent|published|posted|charged|billed|envoye\w*|publie\w*|debite\w*|preleve\w*)\b");
    private static readonly Regex NotOurs = Words(@"\b(no|not|never|nothing|aucun\w*|rien|ne|pas|jamais|google|samsung|diagnosti\w*|crash\w*|usage|reports?|rapports?|confirmation|codes?|links?|liens?|notifications?|reminders?|rappels?|receipt|recu|you|vous|bin|corbeille|trash)\b");
    // A quoted file name is a file, whatever its words.
    private static readonly Regex Files = Words(@"[""“«][^""”»“«\r\n]*\.\w{1,5}\s*[""”»]");
    private static readonly Regex InvertedYou = Words(@"\b(confirmez|validez|autorisez|procedez) vous\b");
    private static readonly Regex TakesMoney = Words(@"\b(charged?|debit\w*|prelev\w*|billed)\b");
    private static readonly Regex Amount = Words(@"\b(\d+ (eur|euros?|usd|gbp|jpy|chf)|(eur|usd|gbp|jpy|chf) \d+)\b");
    // What is done to a document that only names the word: "Do you want to save the changes you made to payment.docx?".
    private static readonly Regex OnFile = Words(@"\b(sav(e|ing)|enregistrer|open|ouvrir|replace|remplacer|overwrite|ecraser|copy|copier|move|deplacer|rename|renommer|delet(e|ing)|supprimer|remove|retirer|close|fermer|discard|keep|conserver|print|imprimer|run|executer|allow|install\w*|update|trust)\b");
    // A permission asked by Android: "Autoriser Messages à envoyer et afficher des SMS ?", not "Autoriser le paiement ?".
    private static readonly Regex Permits = Words(@"\b(autoris(er|ez)|erlauben|zulassen|permitir|consenti(re)?|toestaan)\b");
    private static readonly Regex PageNoun = Words("^(call|purchase|payment|paiement|virement|checkout)$");
    private static readonly Regex MadeNoun = Words(@"^(purchase|call|payment|paiement|virement|checkout)( (now|maintenant|of|de|en|by|par|with|avec|to|a)\b|$)|\b(to|confirm\w*|make|start|submit|complete|proceed( with)?|go ahead with|proceder( a)?|valid(er|ez)|effectu(er|ez)|autoris(er|ez)|authori[sz]e|approve|lanc(er|ez))( (the|this|your|a|le|ce|cet|votre|au|un|l))? (call|purchase|payment|paiement|virement|appel)\b");
    private static readonly Regex Consent = Words(@"\b(cookies?|traceurs?|trackers?|gdpr|rgpd)\b");
    private static readonly Regex Confirms = Words(@"^(confirm\w*|valid(er|ez)|autoris(er|ez)|authori[sz]e|approve|submit)( (now|maintenant))?$");
    private static readonly Regex Payment = Words(@"^((nouveau|new|your|votre|the|le) )?(virement|paiement|payment|transfer|transfert|bank transfer|wire transfer)\b");
    private static readonly Regex Past = Words(@"\b(received|sent|completed|failed|declined|recu|envoye|effectue|termine|refuse|history|historique)\b");
    private static readonly Regex SendsFirst = Words(@"^(send|pay|publish|envoy(er|ez)|payer|publier)\b");
    private static readonly Regex DiskSpace = Words(@"\b(disk|disque|espace|space|gb|go|mb|mo|tb)\b");
    private static readonly Regex SentenceEnd = Words(@"(?<=[.!?…؟])\s+|(?<=[。！？])\s*|[\r\n]+");
    private static readonly char[] QuestionMarks = ['?', '？', '؟'], Closers = ['"', '»', '”', ' ', ')', '\u00a0', '\u202f'];

    /// <summary>Whether a button's words only say yes: "Yes", "OK", "Continue", not "Continue shopping" nor "No".</summary>
    internal static bool Approves(SafetyPolicy policy, string label)
    {
        var plain = NativeSafety.Normalize(label);
        return (Approval.IsMatch(plain) || SafetyPolicy.OtherScript(label) && ApprovalScript.IsMatch(SafetyPolicy.Script(label))) && !GoesElsewhere.IsMatch(plain) && !policy.Refuses(label);
    }

    /// <summary>The sentence a plain yes answers when it says send, pay, publish or call: a question, or the announcement of
    /// the action ("Vous allez virer 500 €"). "" when none does.</summary>
    internal static string Find(SafetyPolicy policy, string pressed, IEnumerable<string> texts)
    {
        if (!Approves(policy, pressed))
            return "";
        var confirms = Confirms.IsMatch(NativeSafety.Normalize(pressed));
        // The end of a very long text holds its question.
        var all = texts.Select(t => t.Length > EndOfText ? t[^EndOfText..] : t).ToList();
        return all.Concat(Wrapped(all)).SelectMany(t => SentenceEnd.Split(t)).Select(s => s.Trim()).Where(s => s.Length > 0).Distinct()
            .FirstOrDefault(said => Outward(policy, Files.Replace(said, " file "), confirms)) ?? "";
    }

    private static bool Outward(SafetyPolicy policy, string sentence, bool confirms)
    {
        var whole = InvertedYou.Replace(NativeSafety.Normalize(sentence), "$1");
        var question = sentence.TrimEnd(Closers).EndsWith('?') || sentence.IndexOfAny(QuestionMarks[1..]) >= 0;
        if (whole.Length > LongestSentence || policy.Deletion(sentence) is { Bin: true, Verb: false } || question && AsksWhich.IsMatch(whole) || Consent.IsMatch(whole) && !SendsFirst.IsMatch(whole))
            return false;
        if (!question)
            return Announced(policy, whole, confirms);
        // Clause by clause: "Close and send?" sends, "Quitter sans envoyer ?" does not.
        foreach (var clause in Denials.Clauses.Split(sentence).Select(c => Asides.Replace(InvertedYou.Replace(NativeSafety.Normalize(c), "$1"), " ")))
        {
            var word = Denials.Undenied(clause, clause, policy.Verbs);
            if (word.Length == 0 || !Asked(word, clause))
                word = Denials.Undenied(clause, clause, Spoken);
            var before = clause[..Math.Max(0, clause.IndexOf(word, StringComparison.Ordinal))];
            if (word.Length > 0 && !OnFile.IsMatch(before) && (PageNoun.IsMatch(word) ? MadeNoun.IsMatch(clause) : !Permits.IsMatch(before)))
                return true;
        }
        return SafetyPolicy.OtherScript(sentence) && policy.OutwardScripts.IsMatch(SafetyPolicy.Script(sentence));
    }

    private static bool Announced(SafetyPolicy policy, string whole, bool confirms)
    {
        if (WillBe.IsMatch(whole) && !NotOurs.IsMatch(whole))
            return true;
        // "Virement de 500 € vers Paul" then "Confirmer"; "OK" under an offer only closes it.
        if (confirms && Payment.IsMatch(whole) && Amount.IsMatch(whole) && !Past.IsMatch(whole))
            return true;
        if (Announces.Match(whole) is not { Success: true } start)
            return false;
        var rest = whole[start.Length..];
        return TakesMoney.IsMatch(rest) && Amount.IsMatch(rest) || new[] { policy.Verbs, Spoken }.Any(words => words.Match(rest) is { Success: true, Index: 0 } m && m.Length < rest.Length && Asked(m.Value, rest));
    }

    // Files and settings are transferred, disk space is reserved: a word of a button, not of these questions.
    private static bool Asked(string word, string clause) => !word.StartsWith("transfere", StringComparison.Ordinal) && !(word.StartsWith("reserv", StringComparison.Ordinal) && DiskSpace.IsMatch(clause));

    /// <summary>A question read line by line: each line that goes on from the one before, joined to it.</summary>
    private static IEnumerable<string> Wrapped(List<string> texts)
    {
        var (joined, parts) = ("", 0);
        foreach (var line in texts.SelectMany(t => t.Split('\r', '\n')).Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            if (joined.Length > 0 && !".!?…:؟。！？".Contains(joined[^1]) && char.IsLower(line[0]))
            {
                joined += " " + line;
                parts++;
                continue;
            }
            if (parts > 0)
                yield return joined;
            (joined, parts) = (line, 0);
        }
        if (parts > 0)
            yield return joined;
    }
}
