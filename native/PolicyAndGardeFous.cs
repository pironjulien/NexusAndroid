using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace NexusAndroid;

public static class AndroidPolicy
{
    private static readonly HashSet<string> ProtectedPackages = new(StringComparer.OrdinalIgnoreCase)
    {
        "com.fullsix.android.labanquepostale.accountaccess",
        "fr.creditagricole.androidapp",
        "net.bnpparibas.mescomptes",
        "mobi.societegenerale.mobile.lappli",
        "com.caisseepargne.android.mobilebanking",
        "fr.banquepopulaire.cyberplus",
        "com.cm_prod.bad",
        "com.cic_prod.bad",
        "fr.lcl.android.customerarea",
        "com.boursorama.android.clients",
        "com.fortuneo.android",
        "fr.bnpp.digitalbanking",
        "eu.qonto.qonto",
        "com.shine.app",
        "de.number26.android",
        "com.revolut.revolut",
        "com.transferwise.android",
        "com.lydia.app",
        "com.lydia",
        "com.paypal.android.p2pmobile",
        "eu.epicompany.wero.wallet",
        "com.google.android.apps.walletnfcrel",
        "com.samsung.android.spay",
        "com.samsung.android.samsungpass",
        "com.samsung.android.samsungpassautofill",
        "com.binance.dev",
        "com.coinbase.android",
        "com.kraken.invest.app",
        "com.kraken.trade",
        "com.ledger.live",
        "io.metamask",
        "com.wallet.crypto.trustapp",
        "fr.fdj.apps.fdj",
        "fr.gouv.franceidentite",
        "fr.laposte.idn",
        "fr.gouv.finances.smartphone.android",
        "fr.cnamts.it.activity",
        "com.google.android.apps.authenticator2",
        "com.azure.authenticator",
        "com.authy.authy",
        "com.x8bit.bitwarden",
        "com.onepassword.android",
        "keepass2android.keepass2android",
        // Brokers, foreign banks, payment and password apps whose name says nothing of it.
        "com.traderepublic.app",
        "com.robinhood.android",
        "com.etoro.openbook",
        "com.schwab.mobile",
        "com.fidelity.android",
        "com.etrade.mobilepro.activity",
        "atws.app",
        "com.chase.sig.android",
        "com.infonow.bofa",
        "com.wf.wellsfargomobile",
        "com.citi.citimobile",
        "com.konylabs.capitalone",
        "co.uk.getmondo",
        "com.venmo",
        "com.squareup.cash",
        "com.klarna.android",
        "com.zellepay.zelle",
        "com.westernunion.android.mtapp",
        "com.satispay.customer",
        "com.google.android.apps.nbu.paisa.user",
        "com.phonepe.app",
        "net.one97.paytm",
        "piuk.blockchain.android",
        "com.okinc.okex.gp",
        "com.bybit.app",
        "com.agilebits.onepassword",
        "com.lastpass.lpandroid",
        "com.dashlane",
        "proton.android.pass",
        "com.nordpass.android.app.password.manager",
        "com.callpod.android_apps.keeper",
        "com.siber.roboform",
        "io.enpass.app",
    };

    // Names no ordinary app carries; short or common words (pass, cash, trade) stay out of it.
    private static readonly System.Text.RegularExpressions.Regex ProtectedNames = new(
        @"bank|banque|wallet|crypto|authenticator|binance|(?:^|[._])(?:pay|auth)" +
        @"|dashlane|lastpass|nordpass|onepassword|1password|proton\.android\.pass|protonpass|keepass|bitwarden|roboform|(?:^|[._])enpass|keepersecurity|password_?\.?manager" +
        @"|klarna|robinhood|traderepublic|degiro|boursedirect|bitpanda",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static bool IsProtectedPackage(string? packageName)
    {
        if (string.IsNullOrWhiteSpace(packageName))
            return false;
        return ProtectedPackages.Contains(packageName.Trim()) || ProtectedNames.IsMatch(packageName);
    }

    // A gesture is judged on every page the user opens: these rules name whole domains, labels or words, so "payot.fr",
    // "paysdelaloire.fr" or "cryptography.io" stay ordinary. Reading a page (web) keeps its broader pattern besides.
    private static readonly string[] ProtectedDomains =
    [
        // Banks, credit and online money whose name is short or common.
        "lcl.fr", "sg.fr", "bred.fr", "cic.fr", "ccf.fr", "ing.fr", "ing.com", "monabanq.com", "nickel.eu", "shine.fr", "milleis.fr",
        "credit-cooperatif.coop", "credit-du-nord.fr", "caissedesdepots.fr", "cofidis.fr", "cetelem.fr", "sofinco.fr", "oney.fr", "younited-credit.com",
        "wise.com", "cash.app", "monzo.com", "chase.com", "citi.com", "capitalone.com", "wellsfargo.com", "schwab.com", "fidelity.com", "etrade.com", "interactivebrokers.com",
        "lydia-app.com", "sumup.com", "adyen.com", "mollie.com", "payplug.com", "paybox.com", "systempay.fr", "paylib.fr", "payzen.eu", "monext.fr", "getalma.eu",
        "crypto.com", "kraken.com", "ledger.com", "blockchain.com", "bybit.com", "okx.com", "bitstamp.net",
        // Taxes, health, benefits, identity.
        "impots.gouv.fr", "ameli.fr", "franceconnect.gouv.fr", "caf.fr", "ants.gouv.fr", "france-identite.gouv.fr", "lidentitenumerique.laposte.fr",
        "service-public.fr", "service-public.gouv.fr", "urssaf.fr", "pole-emploi.fr", "francetravail.fr",
        "pass.proton.me", "enpass.io", "authy.com", "fdj.fr",
    ];
    // Names that are nothing but the protected service, whatever comes before or after ("paypal.com", "clients.boursorama.com").
    private static readonly HashSet<string> ProtectedBrands = new(StringComparer.Ordinal)
    {
        "bnpparibas", "societegenerale", "creditagricole", "credit-agricole", "creditmutuel", "credit-mutuel", "caisse-epargne", "caisseepargne",
        "boursorama", "boursobank", "fortuneo", "hellobank", "hsbc", "revolut", "n26", "qonto", "sumeria", "wero", "paypal", "stripe", "klarna", "venmo", "satispay",
        "paytm", "phonepe", "zellepay", "westernunion", "traderepublic", "robinhood", "etoro", "degiro", "boursedirect", "bitpanda", "binance", "coinbase", "metamask",
        "trustwallet", "bankofamerica", "franceconnect", "lastpass", "dashlane", "1password", "nordpass", "bitwarden", "keepersecurity", "roboform",
    };
    private static readonly HashSet<string> OrdinaryBanks = new(StringComparer.Ordinal)
    {
        "foodbank", "powerbank", "databank", "bloodbank", "seedbank", "soundbank", "wordbank", "jobbank", "milkbank", "spermbank", "burbank", "southbank", "westbank", "riverbank", "sandbank",
    };
    private static readonly System.Text.RegularExpressions.Regex AmazonHost = new(@"^(?:www\.)?amazon\.[a-z.]+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    private static readonly System.Text.RegularExpressions.Regex AmazonMoney = new(@"^/(?:ap|gp/buy|checkout)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    private static readonly System.Text.RegularExpressions.Regex Banque = new("banque(?!t|alimentaire)", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // Links that open a payment page or a money request, with the paths that do when the rest of the site does not.
    internal static readonly Dictionary<string, string[]> PaymentHosts = new(StringComparer.OrdinalIgnoreCase) { ["revolut.me"] = [], ["paypal.me"] = [], ["paypal.com"] = ["/paypalme", "/checkoutnow", "/donate"], ["cash.app"] = [], ["cash.me"] = [], ["lydia-app.com"] = [], ["lydia.me"] = [], ["buy.stripe.com"] = [], ["checkout.stripe.com"] = [], ["donate.stripe.com"] = [], ["venmo.com"] = [], ["wise.com"] = ["/pay"], ["pay.sumup.com"] = [], ["sumup.link"] = [], ["sumup.me"] = [], ["bunq.me"] = [], ["monzo.me"] = [] };
    /// <summary>A link that asks for a payment, on its host in ASCII form and its path.</summary>
    internal static bool IsPaymentLink(string host, string path)
    {
        host = host.TrimEnd('.');
        path = path.Split('?', '#')[0].ToLowerInvariant();
        return PaymentHosts.Any(p => (host.Equals(p.Key, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + p.Key, StringComparison.OrdinalIgnoreCase)) && (p.Value.Length == 0 || p.Value.Any(prefix => path == prefix || path.StartsWith(prefix + "/", StringComparison.Ordinal))));
    }

    /// <summary>A banking, payment, tax, identity or password site, on its host in ASCII form (IDN as xn--, never folded
    /// onto the name it imitates) and the path when it is known.</summary>
    internal static bool IsProtectedSite(string host, string path = "")
    {
        host = host.Trim().TrimEnd('.').ToLowerInvariant();
        if (ProtectedDomains.Any(d => host == d || host.EndsWith("." + d, StringComparison.Ordinal)) || AmazonHost.IsMatch(host) && AmazonMoney.IsMatch(path))
            return true;
        var labels = host.Split('.');
        if (labels.Length < 2)
            return false;
        // "auth.", "pay." and "wallet." name a part of a site, never the site itself ("wallet.fr" may sell wallets).
        return labels.Any(ProtectedLabel) || labels.SkipLast(2).Any(l => l is "pay" or "payment" or "payments" or "paiement" or "paiements" or "auth" or "wallet" or "authenticator");
    }
    private static bool ProtectedLabel(string label)
    {
        if (ProtectedBrands.Contains(label) || Banque.IsMatch(label))
            return true;
        if (OrdinaryBanks.Contains(label.Replace("-", "", StringComparison.Ordinal)))
            return false;
        return label.Split('-').Any(word => ProtectedBrands.Contains(word) || word.EndsWith("bank", StringComparison.Ordinal) && !OrdinaryBanks.Contains(word) || word.EndsWith("banking", StringComparison.Ordinal));
    }
}

/// <summary>What a mobile browser shows of the site it is on: the address in its address bar, and which elements of the
/// screen are the browser's own controls rather than the page. Custom Tabs are the browser's package too.</summary>
internal static class BrowserSites
{
    // Resource ids of the address bars, as the accessibility services that read them name them (Bitwarden, TalkBack,
    // ActivityWatch) and, for Chromium and Firefox, their own sources. Bare ids are Compose test tags.
    private static readonly string[] Chromium = ["url_bar"], Opera = ["url_field", "address_field"], OperaTouch = ["addressbarEdit"], Samsung = ["location_bar_edit_text", "custom_tab_toolbar_url_bar_text"], DuckDuckGo = ["omnibarTextInput"];
    private static readonly string[] Mozilla = ["mozac_browser_toolbar_url_view", "url_bar_title", "display_url", FirefoxOrigin, FirefoxMinimal];
    private const string FirefoxOrigin = "ADDRESSBAR_URL_BOX", FirefoxMinimal = "MINIMAL_ADDRESS_BAR";
    private static readonly Dictionary<string, string[]> AddressBars = new(StringComparer.Ordinal)
    {
        ["com.android.chrome"] = Chromium,
        ["com.chrome.beta"] = Chromium,
        ["com.chrome.dev"] = Chromium,
        ["com.chrome.canary"] = Chromium,
        ["org.chromium.chrome"] = Chromium,
        ["com.microsoft.emmx"] = Chromium,
        ["com.microsoft.emmx.beta"] = Chromium,
        ["com.microsoft.emmx.dev"] = Chromium,
        ["com.microsoft.emmx.canary"] = Chromium,
        ["com.brave.browser"] = Chromium,
        ["com.brave.browser_beta"] = Chromium,
        ["com.brave.browser_nightly"] = Chromium,
        ["com.vivaldi.browser"] = Chromium,
        ["com.vivaldi.browser.snapshot"] = Chromium,
        ["com.sec.android.app.sbrowser"] = Samsung,
        ["com.sec.android.app.sbrowser.beta"] = Samsung,
        ["org.mozilla.firefox"] = Mozilla,
        ["org.mozilla.firefox_beta"] = Mozilla,
        ["org.mozilla.fenix"] = Mozilla,
        ["org.mozilla.fennec_fdroid"] = Mozilla,
        ["org.mozilla.focus"] = Mozilla,
        ["org.mozilla.klar"] = Mozilla,
        ["com.opera.browser"] = Opera,
        ["com.opera.browser.beta"] = Opera,
        ["com.opera.mini.native"] = Opera,
        ["com.opera.mini.native.beta"] = Opera,
        ["com.opera.gx"] = OperaTouch,
        ["com.opera.touch"] = OperaTouch,
        ["com.duckduckgo.mobile.android"] = DuckDuckGo,
    };
    internal static bool Known(string? package) => package is not null && AddressBars.ContainsKey(package);
    /// <summary>The tree of a screen, null when it cannot be read.</summary>
    internal static XElement? Tree(string xml)
    {
        try
        {
            return XDocument.Parse(xml).Root;
        }
        catch (System.Xml.XmlException) { return null; }
    }
    private static string Attribute(XElement node, string name) => node.Attribute(name)?.Value ?? "";
    /// <summary>The id without its package; a bare one (Compose) as it is, another package's never.</summary>
    private static string LocalId(XElement node, string package)
    {
        var id = Attribute(node, "resource-id");
        return id.StartsWith(package + ":id/", StringComparison.Ordinal) ? id[(package.Length + 4)..] : id.Contains(':') ? "" : id;
    }
    // Chromium and GeckoView both name the root of the page so; a page can give its elements any id, not another root.
    private static bool WebRoot(XElement node) => Attribute(node, "class") == "android.webkit.WebView";
    private static bool InPage(XElement node) => node.AncestorsAndSelf("node").Any(WebRoot);
    private static bool AddressBar(XElement node, string package)
    {
        var id = LocalId(node, package);
        // Firefox's tags alone carry no package: any other bare id is a page's or another app's.
        return AddressBars[package].Contains(id) && (Attribute(node, "resource-id") != id || id is FirefoxOrigin or FirefoxMinimal);
    }
    /// <summary>Whether the address this browser shows is a protected site; null when it shows none (bar scrolled away, or
    /// being edited: the text typed there is not an address yet).</summary>
    internal static bool? OnProtectedSite(XElement tree, string package)
    {
        bool? seen = null;
        foreach (var bar in tree.Descendants("node").Where(n => Attribute(n, "package") == package && AddressBar(n, package) && Attribute(n, "focused") != "true" && !InPage(n)))
            if (Attribute(bar, "showing-hint") == "true" ? false : ProtectedAddress(Shown(bar, package)) is { } verdict)
                // Two windows of one browser side by side: one protected site is enough.
                seen = seen == true || verdict;
        return seen;
    }
    private static IEnumerable<XElement> Bars(XElement tree, string package) => AddressBars.ContainsKey(package) ? tree.Descendants("node").Where(n => Attribute(n, "package") == package && AddressBar(n, package) && !InPage(n)) : [];
    /// <summary>The address shown, null while it is hidden or being edited.</summary>
    internal static string? Address(XElement tree, string package) => Bars(tree, package).Where(n => Attribute(n, "focused") != "true" && Attribute(n, "showing-hint") != "true").Select(n => Shown(n, package)).FirstOrDefault(t => t.Length > 0);
    /// <summary>The strip the address bar stands in, as wide as the page: browsers offer it at the top or at the bottom.</summary>
    internal static (int Top, int Bottom)? Toolbar(XElement tree, string package, int width) => Bars(tree, package).SelectMany(n => n.AncestorsAndSelf("node")).Select(n => ScreenParser.ParseBounds(Attribute(n, "bounds"))).Where(b => b.Right - b.Left >= width && b.Bottom - b.Top < width / 2 && b.Bottom > b.Top).OrderBy(b => b.Bottom - b.Top).Select(b => ((int, int)?)(b.Top, b.Bottom)).FirstOrDefault();
    private static string Shown(XElement bar, string package)
    {
        var text = Attribute(bar, "text");
        if (text.Length == 0)
            text = Attribute(bar, "content-desc");
        if (AddressBars[package] != Mozilla)
            return text;
        // Compose says "title address. hint" (a space first when there is no title); the minimal bar puts words around it.
        var id = LocalId(bar, package);
        if (id == FirefoxMinimal)
            return text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(w => w.Trim('.', ',', ':', '"', '«', '»')).LastOrDefault(w => w.Contains('.')) ?? text;
        var end = text.LastIndexOf(". ", StringComparison.Ordinal);
        if (end < 0)
            return text;
        text = text[..end];
        return id == FirefoxOrigin && !text.StartsWith(' ') ? text[(text.LastIndexOf(' ') + 1)..] : text;
    }
    private static readonly System.Text.RegularExpressions.Regex HostName = new(@"^(?:[\p{L}\p{M}\p{N}_-]+\.)+[\p{L}\p{M}\p{N}-]*\p{L}[\p{L}\p{M}\p{N}-]*$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    /// <summary>The verdict on a text an address bar shows: "bank.fr", "https://www.bank.fr/path"; search words and the
    /// browser's own pages are no site (false); null when nothing is written.</summary>
    internal static bool? ProtectedAddress(string shown) => Judge(shown, AndroidPolicy.IsProtectedSite);
    private static bool? Judge(string shown, Func<string, string, bool> rule)
    {
        // Direction marks, zero-width spaces and joiners surround or split what some browsers show.
        var address = string.Concat(shown.Where(c => char.GetUnicodeCategory(c) is not (UnicodeCategory.Format or UnicodeCategory.Control))).Trim().TrimStart('…');
        if (address.Length == 0)
            return null;
        if (address.Any(char.IsWhiteSpace))
            return false;
        address = System.Text.RegularExpressions.Regex.Replace(address, @"^(?:view-source:|blob:)?https?:/*", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        var end = address.IndexOfAny(['/', '\\', '?', '#']);
        var host = end < 0 ? address : address[..end];
        host = System.Text.RegularExpressions.Regex.Replace(host[(host.LastIndexOf('@') + 1)..], @":\d*$", "").TrimEnd('.');
        if (!HostName.IsMatch(host))
            return false;
        try
        {
            host = new IdnMapping().GetAscii(host);
        }
        catch (ArgumentException) {/* not a registrable name: judged as it is shown */}
        return rule(host, end < 0 ? "" : address[end..]);
    }
    private static XElement? NodeOf(XElement tree, UiElement element)
    {
        if (element.ZPath.Length == 0)
            return null;
        XElement? node = tree;
        foreach (var step in element.ZPath.Split('/'))
            node = node?.Elements("node").ElementAtOrDefault(int.Parse(step[(step.IndexOf(':') + 1)..], CultureInfo.InvariantCulture));
        return node;
    }
    /// <summary>In a web page, or somewhere the tree does not say.</summary>
    internal static bool OnAPage(XElement? tree, UiElement element) => tree is null || NodeOf(tree, element) is not { } node || InPage(node);
    /// <summary>The element is the address bar itself of a known browser, by its id: not another field of it, nor one of a page.
    /// Firefox edits its address in another element, which is not among these ids: Enter still asks there.</summary>
    internal static bool InAddressBar(XElement? tree, UiElement element) =>
        tree is not null && Known(element.PackageName) && NodeOf(tree, element) is { } node && Attribute(node, "package") == element.PackageName && AddressBar(node, element.PackageName) && !InPage(node);
    /// <summary>What is typed in an address bar opens an ordinary page: an address or words to search. Not a protected site, not a
    /// link that asks for a payment (open_url asks for the same ones), not a scheme that runs a script or opens another app, not
    /// a shortcut to an assistant, not a web address whose host cannot be read. ProtectedAddress reads what a browser shows, already cleaned; here the text is as it was typed, and the browser
    /// repairs it: spaces after the host, other full stops, percent signs, "http;//".</summary>
    internal static bool OpensPage(string typed)
    {
        const System.Text.RegularExpressions.RegexOptions Options = System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant;
        static string Plain(string text) => string.Concat(text.Normalize(System.Text.NormalizationForm.FormKC).Where(c => char.GetUnicodeCategory(c) is not (UnicodeCategory.Format or UnicodeCategory.Control))).Replace('\u3002', '.').Replace('\\', '/').Trim();
        string address, rest;
        bool web, spaced;
        List<string> hosts;
        try
        {
            address = System.Text.RegularExpressions.Regex.Replace(Plain(typed), @"^(https?)\s*[;:]", "$1:", Options);
            var body = System.Text.RegularExpressions.Regex.Replace(address, @"^(?:https?:\s*/*\s*)+", "", Options);
            web = body.Length < address.Length;
            var end = body.IndexOfAny(['/', '?', '#']);
            var site = (end < 0 ? body : body[..end]).Trim();
            rest = end < 0 ? "" : System.Text.RegularExpressions.Regex.Replace(Plain(Uri.UnescapeDataString(body[end..])), @"\s", "%20");
            // Every word before the first "/", "?" or "#": "bank.fr /x" and "a b@bank.fr" name the bank too.
            hosts = [.. site.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(w => Plain(Uri.UnescapeDataString(w[(w.LastIndexOf('@') + 1)..])).TrimStart('.'))];
            spaced = site.Any(char.IsWhiteSpace);
        }
        catch (ArgumentException) { return false; /* broken characters: nothing says where it leads */ }
        // A path the browser rewrites before opening it ("/x/../gp/buy", "//gp/buy") cannot be judged as written; "/x" is a local file.
        if (address.Length == 0 || address[0] is '@' or '/' || System.Text.RegularExpressions.Regex.IsMatch(rest, @"/\.{1,2}(?:[/?#]|$)|^[^?#]*//", Options) || hosts.Any(h => Judge(h + rest, (host, path) => AndroidPolicy.IsProtectedSite(host, path) || AndroidPolicy.IsPaymentLink(host, path)) == true))
            return false;
        if (web && (spaced || hosts is not [var host] || !ReadableHost(System.Text.RegularExpressions.Regex.Replace(host, @":\d*$", "").TrimEnd('.'))))
            return false;
        return !System.Text.RegularExpressions.Regex.IsMatch(address, @"^[a-z][a-z0-9+.-]*\s*:", Options)
            || System.Text.RegularExpressions.Regex.IsMatch(address, @"^(?:https?://\S|(?:localhost|[a-z0-9-]+(?:\.[a-z0-9-]+)+):\d{1,5}(?:[/?#]|$))", Options);
    }
    /// <summary>A name, or four plain numbers; any other writing of a host says nothing of the site it opens.</summary>
    private static bool ReadableHost(string host) => HostName.IsMatch(host) || System.Text.RegularExpressions.Regex.IsMatch(host, @"^(?:\p{L}[\p{L}\p{M}\p{N}_-]*|(?:(?:0|[1-9]\d{0,2})\.){3}(?:0|[1-9]\d{0,2}))$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    /// <summary>The browser's own control (toolbar, tabs, menu, address bar), as opposed to the page. In doubt, the page:
    /// a drawn text, a surface as large as the page, or the button that answers a dialog the page opened.</summary>
    internal static bool OwnControl(XElement? tree, UiElement element)
    {
        var package = element.PackageName;
        if (tree is null || NodeOf(tree, element) is not { } node || InPage(node))
            return false;
        if (node.AncestorsAndSelf("node").Any(n => AddressBar(n, package)))
            return true;
        if (System.Text.RegularExpressions.Regex.IsMatch(LocalId(node, package), "(?i)(?:positive|primary)_button|button_(?:positive|primary)"))
            return false;
        var nodes = tree.Descendants("node").Where(n => Attribute(n, "package") == package).ToList();
        var bounds = nodes.Select(n => ScreenParser.ParseBounds(Attribute(n, "bounds"))).ToList();
        var whole = (long)(bounds.Max(b => b.Right) - bounds.Min(b => b.Left)) * (bounds.Max(b => b.Bottom) - bounds.Min(b => b.Top));
        bool Small(XElement n) => ScreenParser.ParseBounds(Attribute(n, "bounds")) is var b && (long)(b.Right - b.Left) * (b.Bottom - b.Top) * 2 < whole;
        if (!Small(node))
            return false;
        // Controls without an id (Compose) are the browser's when the page is told apart in the same tree.
        return nodes.Any(WebRoot) || node.AncestorsAndSelf("node").Any(n => Small(n) && (Attribute(n, "resource-id").StartsWith(package + ":id/", StringComparison.Ordinal) || AddressBars[package] == Mozilla && Attribute(n, "resource-id").StartsWith("ADDRESSBAR_", StringComparison.Ordinal)));
    }
}

/// <summary>Outward labels the shared policy (garde-fous.json, the same copy in every tool) does not know, or knows only
/// as a whole label: French gaps, Arabic, and the verbs of the other languages wherever they stand in a phone's label
/// ("Jetzt sicher bezahlen mit Karte"). Only words that act: "Senden" is a send button, "Sender" and "Gesendet" are
/// not.</summary>
internal static class OutwardWords
{
    /// <summary>Regular expressions on NativeSafety.Normalize'd text, between word boundaries.</summary>
    internal static readonly string[] Latin =
    [
        // French
        "je (commande|paie|paye|regle)",
        @"regl(er|ez) (la |ma |votre |cette |une |les |le |mon |l |mes |vos )?(commande|factures?|addition|note|montant|solde|achats?|panier|paiement|course|total|somme|par (carte|cb|paypal|virement)|avec (paypal|google|samsung|ma carte)|en ligne|\d)",
        "rejoindre (l |un |cet |votre )?appel",
        "^commenter$",
        // Spanish and Portuguese
        "enviar", "reenviar", "envia", "envie agora", "encaminhar",
        "pagar", "pague (agora|com)", "comprar", "compra(?= (ahora|ya|agora|ora|adesso|subito)$)", "^compra$",
        "(finalizar|confirmar|completar|concluir) (la |a |el |o |tu |su |seu )?(compra|pedido)", "(realizar|hacer|tramitar|fazer|enviar) (el |o |un |um )?pedido",
        "^pedir$", "pedir (ahora|agora|ya)", "encomendar",
        "transferir (dinero|dinheiro)",
        "llamar", "llama (ahora|ya)", "videollamada", "llamada de (voz|video)", "chamar", "telefonar", "^ligar$", "ligar (agora|para|de volta)", "videochamada", "chamada de (voz|video)",
        "publicar", "postar",
        // German ("Zahlen" is also "numbers")
        "senden", "absenden", "versenden", "weiterleiten",
        "bezahlen", @"(jetzt|sicher|eur|\d) zahlen", "zahlen (mit|per)", "uberweisen",
        "kaufen", "kauf abschliessen", "bestellen", "bestellung (abschicken|aufgeben|bestatigen)",
        "anrufen", "videoanruf", "sprachanruf", "veroffentlichen",
        // Italian ("Ordina per" sorts a list and "Ordina" alone may too: see NativeSafety.Settle; "pubblica" is also an adjective)
        "invia(re)?", "inoltra(re)?", "paga(re)?", "acquista(re)?", "comprare",
        "^ordinare$", "ordina (ora|adesso|subito)", "(effettua|conferma|completa|concludi|invia) (l )?(ordine|acquisto)",
        "trasferisci (denaro|soldi)", "chiama(re)?", "telefona(re)?", "videochiamata", "chiamata vocale",
        "pubblicare", "^pubblica$", "pubblica (ora|adesso|post|storia|commento|recensione|foto|video)",
        // Dutch, Polish and Turkish forms the shared policy leaves out
        "^(bestel|koop|verzend)$", "(bestel|koop) nu", "^verzend(en)? (naar|bericht)", "^kup (za|bilet)", "siparis ver", "alisverisi tamamla",
    ];
    /// <summary>Verbs that make a price an order to pay even inside a long text.</summary>
    internal const string PaymentVerbs = "pay(er|ez|e)?|paie|regl(er|ez|e)|achet(er|ez|e)|buy|purchase|checkout|order|command(er|ez|e)|confirm(er|ez)?|valid(er|ez)|vir(er|ez)|transfer(er|ez)?|envoy(er|ez)|envoie|send|donate|donner|subscribe|abonn(er|ez)|bezahlen|zahlen|kaufen|bestellen|senden|uberweisen|pagar|comprar|enviar|paga(re)?|acquista(re)?|invia(re)?";
    /// <summary>Chinese, Japanese and Korean, written without word boundaries: found anywhere in the label.</summary>
    internal static readonly string[] Unspaced =
    [
        "发送", "發送", "傳送", "寄出", "支付", "付款", "付钱", "付錢", "购买", "購買", "下单", "下單", "提交订单", "提交訂單", "转账", "轉帳", "轉賬",
        "拨打", "撥打", "呼叫", "打电话", "打電話", "语音通话", "語音通話", "视频通话", "視訊通話", "发布", "發佈", "發布", "发表", "發表",
        "送信", "支払う", "支払い", "購入", "注文", "送金", "電話をかける", "電話する", "発信", "通話する", "音声通話", "ビデオ通話", "投稿",
        "보내기", "전송", "결제", "지불", "구매", "주문", "송금", "전화걸기", "전화하기", "통화하기", "음성통화", "영상통화", "게시하기",
    ];
    /// <summary>Same scripts, words too common to be judged inside a longer label.</summary>
    internal static readonly string[] UnspacedWhole = ["通话", "通話", "拨号", "撥號", "公開する", "통화", "게시", "발신"];
    /// <summary>What turns one of these verbs into a state, a person or a history: "已发送" (sent), "送信者" (sender).</summary>
    internal static readonly string[] UnspacedBefore = ["已"];
    internal static readonly string[] UnspacedAfter = ["者", "时间", "時間", "日時", "于", "於", "记录", "記錄", "历史", "歷史", "履歴", "済", "先", "내역", "됨", "완료"];
    /// <summary>Russian, Ukrainian and Arabic: whole words.</summary>
    internal static readonly string[] Spaced =
    [
        "отправить", "послать", "переслать", "оплатить", "заплатить", "купить", "заказать", "позвонить", "видеозвонок", "опубликовать",
        "надіслати", "придбати", "подзвонити",
        "إرسال", "أرسل", "ارسل", "ادفع", "دفع", "شراء", "اشتر", "اشتري", "اطلب", "تأكيد الطلب", "إتمام الطلب", "اتصل", "مكالمة فيديو", "مكالمة صوتية", "نشر", "انشر", "تحويل الأموال",
    ];
    /// <summary>Ordinary words that hold one of these verbs, taken out before the lists above are read: a pay slip and
    /// bills in a normalized text ("Paga busta paga" still pays), then whole labels ("Enviar al fondo" is "send to back").</summary>
    internal const string Ordinary = @"\b(?:contas a pagar|cuentas por pagar|(?:busta|nomina) paga|paga base)\b|^(?:(?:nicht senden|enviar (?:al fondo|para (?:atras|tras|o fundo|detras)|atras|detras|al final))(?: |$))+$";
    /// <summary>Korean states and histories beside a verb the shared policy takes for a button: "결제 내역" (payment
    /// history), "전송 완료" (sent). "결제 완료하기" completes the payment.</summary>
    internal const string OrdinaryKorean = @"(?:전송|결제|구매|게시|송금) ?(?:내역|완료|됨)(?!\p{L})";
    /// <summary>The same in the other scripts: Alipay (not "Alipay item"), the sender of a message, "send to back".</summary>
    internal const string OrdinaryUnspaced = "支付宝(?!贝)|送信元", OrdinarySpaced = "отправить на задний план";
    /// <summary>"اتصال" is also "connection", "вызов" also a challenge: only as the whole label.</summary>
    internal static readonly string[] SpacedWhole = ["اتصال", "вызов"];
}

/// <summary>What the shared policy misses in the words of a phone dialog that deletes for good, in the forms of
/// garde-fous.json (regular expressions, on NativeSafety.Normalize'd text or, "Script", on the original one).</summary>
internal static class DeletionWords
{
    /// <summary>Google's British English empties the "bin". Asks confirm=true alone, like "Empty trash".</summary>
    internal static readonly string[] Local = ["empty (the |your )?bin"];
    internal const string Verb = @"clear\w*|wip(?:e|es|ed|ing)|discard\w*|vid(?:er|ez)|excluid\w*|borrad\w*|silme|silecek\w*";
    internal const string VerbScript = "حذف|مسح|清空|清除|消去";
    /// <summary>What cannot be taken back: always with its negation, for "it can be restored" says the opposite.</summary>
    internal const string Permanence =
        @"(?:cannot|can t|\w+n t|not|never|no longer) (?:\w+ )?be (?:un ?done|recovered|restored|retrieved|reversed|brought back)|(?:won t|not|unable to|can t|cannot) (?:be able to )?(?:recover|restore|retrieve|undo|reverse|get (?:\w+ ){0,3}back)|(?:un|ir)recover\w*|no going back" +
        @"|(?:ne |n )?(?:peut|peuvent|pourra|pourront|pouvez|pourrez) (?:pas|plus) (?:\w+ ){0,2}(?:recuper\w*|restaur\w*|annul\w*|retabli\w*|revenir)|irrecuperab\w*|irrecuperave\w*|unwiederbringlich\w*" +
        @"|nicht (?:mehr |wieder )*(?:wiederhergestellt|wiederherstellen|ruckgangig)|no (?:se )?(?:puede|podra|pueden|podran|podras) (?:ser )?(?:recuperar|restaurar|deshacer)\w*|(?:para|por) siempre|para sempre|per sempre" +
        @"|nao (?:pode|podera|podem|poderao) ser (?:recuperad|restaurad|desfeit)\w*|non (?:puo|potra|possono|potranno) essere (?:recuperat|ripristinat|annullat)\w*|niet (?:meer )?(?:ongedaan|hersteld|herstellen)|voorgoed" +
        @"|nie (?:mozna|bedzie mozna|da sie) (?:\w+ )?(?:cofnac|przywrocic|odzyskac)|geri (?:alinamaz|getirilemez|yuklenemez)";
    internal const string PermanenceScript = "نهائي|للأبد|إلى الأبد|بشكل دائم|لا يمكن (?:التراجع|استعادت|استرداد)|无法(?:恢复|還原|还原|找回)|無法(?:復原|還原|恢復|救回)|不能(?:恢复|撤)|復元できま|元に戻りま|取り消せま|복구할 수 없|невозможно (?:отменить|восстановить)|нельзя (?:будет )?(?:отменить|восстановить)|необратим";
    /// <summary>"bin" alone is also a folder's name ("Delete 'bin'?"): the bin has its article, or things go to it.</summary>
    internal const string Bin = @"(?:the|your) bin(?! (?:folder|directory|file))|(?:empty|to|into) bin|(?:recycling|rubbish) bin|trash ?can|recently deleted|(?:supprimes|effaces) recemment|recemment supprimes|zuletzt geloscht|eliminad[oa]s recientemente|eliminati di recente";
    internal const string BinScript = "سلة المهملات|سلة المحذوفات|垃圾桶|废纸篓|垃圾箱|最近删除|最近刪除|недавно удал";
    /// <summary>A bin named only to say that it is not used, on one clause, "{bin}" standing for the words of the bin: "won't
    /// be moved to the trash", "too large for the bin", "la corbeille est pleine". A word that turns the clause ("not deleted
    /// but moved to the bin", "can't be undone once the bin is emptied") ends the reach of the negation.</summary>
    internal const string BinUnused =
        @"(?:not|never|cannot|\w*n t|without|skip\w*|bypass\w*|instead of|rather than|ne|pas|sans|jamais|au lieu|plutot que|nicht|kein\w*|ohne|statt|anstatt|no|sin|nunca|en (?:vez|lugar)|nao|sem|em vez|non|senza|invece|niet|geen|zonder|in plaats|nie|bez|zamiast" +
        @"|exceed\w*|depass\w*|(?:larger|bigger) than|(?:too|trop|demasiado|troppo) \w+|(?:zu|te|muito|zbyt) (?:gro\w+|grandes?|viele?|veel|duz\w+))" +
        @" (?:(?!(?:but|mais|sondern|sino|mas|ma|maar|ale|ama|once|after|when|until|unless|fois|apres|quand|lorsque|avant|nachdem|wenn|sobald|bis|cuando|quando|dopo|finche|hasta|wanneer|totdat)\b)\w+ ){0,6}(?:{bin})" +
        @"|(?:{bin}) (?:(?!(?:and|or|et|ou|und|oder|y|o|e|en|of|i|ve|where|which|that|qui|que|but|mais|sondern|sino|mas|ma|maar|ale)\b)\w+ ){0,3}(?:not|never|cannot|\w*n t|ne|pas|nicht|no|nao|non|niet|nie|full|off|disabled|unavailable|pleine|desactivee|indisponible|voll|deaktiviert|ausgeschaltet|llena|desactivada|cheia|desativada|pieno|disattivato|vol|uitgeschakeld|pelny|wylaczony|dolu|\w+(?:mayacak|meyecek|maz|mez|madan|meden))";
    /// <summary>What is deleted out of the bin is gone ("Delete 3 photos from the trash?"); what is restored from it is not.</summary>
    internal const string FromBin = @"(?:from|out of|depuis|de|aus|desde|da|dal|uit|z) (?:(?:the|your|la|votre|ta|dem|den|der|tu|il|de|je) )?(?:{bin})";
    internal const string Restores = @"\b(?:restor|restaur|recover|recuper|retriev|retabli|wiederherst|wiederhergest|ripristin|herstel|przywr|odzysk)\w*";
    internal const string BinUnusedScript =
        @"(?:不|无法|無法|没有|沒有|未).{0,8}(?:{bin})|(?:{bin}).{0,12}(?:不|无法|無法|未|已满|已滿|ません|ない|ずに|いっぱい|않|없이|가득)|(?<!\p{L})(?:не|без|минуя|لن|لا|بدون|دون) .{0,30}(?:{bin})|(?:{bin}).{0,12}(?:переполнен|заполнен|отключен|ممتلئ)";
    internal const string Refusal = @"^(?:deny|dismiss|not now|later|leave it|refuser|refuse|pas maintenant|plus tard|laisser|ablehnen|behalten|denegar|rechazar|mantener|recusar|manter|rifiuta|nega|mantieni|weigeren|behouden|odrzuc|zachowaj|reddet)\b(?! (?:delete|supprim|loschen|eliminar))|^(?:undo|tout garder)$";
    internal const string RefusalScript = @"^(?:لا|إلغاء|إغلاق|رفض|تراجع|вернуть|оставить|拒绝|拒絕|返回|暂不|拒否|戻る|しない|거부)(?!\p{L})";
    /// <summary>"Don't save", "Ne pas conserver": refuses to keep, so it is the answer that loses the content.</summary>
    internal const string Loses = @"^(?:(?:don t|do not) (?:save|keep)|ne pas (?:enregistrer|sauvegarder|conserver|garder)|nicht (?:speichern|sichern|behalten|aufbewahren)|no (?:guardar|conservar|mantener)|nao (?:salvar|guardar|conservar|manter)|non (?:salvare|conservare|mantenere)|niet (?:opslaan|bewaren|behouden)|nie (?:zapisuj|zachowuj))\b";
    internal const string LosesScript = "^(?:不|لا )(?:保存|保留|储存|儲存|تحفظ|تحتفظ)";
    /// <summary>A label that only leaves or moves the page, as every page has: it answers no question.</summary>
    internal const string Navigation = @"^(?:back|retour|zuruck|atras|volver|voltar|indietro|terug|wstecz|geri|navigate up|help|aide|hilfe|copy|copier|close|fermer|schliessen|cerrar|fechar|chiudi|sluiten|zamknij|kapat|minimize|reduire|maximize|agrandir|details|(?:more|fewer|show|hide) details|(?:plus|moins) de details)$";
    /// <summary>A deletion that comes later by itself, as a bin says of what it holds: "deleted for good after 30 days".</summary>
    internal const string Later = @"\b(?:after|in|within|for|au bout de|apres|dans|d ici|sous|pendant|nach|innerhalb von|despues de|tras|en|dentro de|durante|dopo|entro|per|depois de|apos|em|na|binnen|voor|po|za|przez) (?:\w+ ){0,2}\d{1,3} (?:days?|jours?|j|tagen?|dias?|giorni|dagen|dni|weeks?|semaines?|months?|mois|hours?|heures?)\b" +
        @"|\b\d{1,3} (?:days?|jours?|j|tage|dias?|giorni|dagen|dni|gun) (?:left|remaining|later|restants?|plus tard|restantes|rimanenti|sonra)\b" +
        // "Deleted automatically", not "your automatic backups will be deleted".
        $@"|\b{Automatically} {ForGood}(?:{Goes})\b|\b(?:{Goes}) {ForGood}{Automatically}\b";
    private const string Automatically = "(?:automatically|automatiquement|automatisch|automaticamente|automatycznie|otomatik olarak)";
    private const string ForGood = "(?:(?:and|et|und|y|e|en|i|for|good|forever|permanently|definitivement|endgultig|dauerhaft|permanentemente|definitivamente|permanent|definitief|trwale|kalici) )*";
    private const string Goes = @"delet\w*|remov\w*|eras\w*|empt\w*|clear\w*|purge\w*|supprim\w*|effac\w*|vid(?:ee?s?|ent)|geloscht|entfernt|geleert|elimin\w*|borra\w*|vacia\w*|exclui\w*|apagad\w*|esvazia\w*|cancella\w*|svuota\w*|verwijder\w*|geleegd|usu[wn]\w*|oproznia\w*|silin\w*|silecek\w*|bosalt\w*";
    internal const string LaterScript = @"\d{1,3} ?(?:天|日|日間|일)(?:后|後|内|內|以内|で| ?후| ?이후| ?뒤)|через \d{1,3} |بعد \d{1,3} |автоматически (?:\S+ ){0,2}(?:удал|очи[щс])|(?:удал|очи[щс])\S* (?:\S+ )?автоматически|(?:自动|自動)(?:的に|で|に|被|将|將|会|會|永久|完全|彻底|徹底)*(?:删除|刪除|削除|清除|清空|消去)|자동(?:으로)? ?(?:영구(?:적으로)? ?)?삭제";
    /// <summary>What a bin calls the things it holds: "items", never "your items", "these items" nor "3 items".</summary>
    internal const string Held = @"(?<!\b(?:your|these|those|this|selected|ces|cet|vos|votre|diese|ihre|estos|tus|sus|estes|seus|questi|tuoi|deze|uw|je|te|twoje|\d+) )\b(?:items?|elements?|elemente|objekte|elementos|itens|elementi|oggetti|onderdelen|elementy|ogeler)\b";
    internal const string HeldScript = "(?<![这這此的个個] ?)(?:项目|項目)|アイテム|항목|элементы|объекты|العناصر";
}
