using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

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

}

/// <summary>Outward labels the shared policy (garde-fous.json, the same copy in every tool) does not know: French gaps,
/// Spanish, German, Italian, Portuguese, and the usual buttons of other scripts. Only words that act: "Senden" is a send
/// button, "Sender" and "Gesendet" are not.</summary>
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
        // German ("Zahlen" is also "numbers"; the sharp s is a separator once normalized)
        "senden", "absenden", "versenden", "weiterleiten",
        "bezahlen", "^zahlen$", @"(jetzt|sicher|eur|\d) zahlen", "zahlen (mit|per)", "uberweisen",
        "kaufen", "kauf abschlie( en|ssen)", "bestellen", "bestellung (abschicken|aufgeben|bestatigen)",
        "anrufen", "videoanruf", "sprachanruf", "veroffentlichen", "^posten$",
        // Italian ("Ordina per" sorts a list, "pubblica" is also an adjective)
        "invia(re)?", "inoltra(re)?", "paga(re)?", "acquista(re)?", "comprare",
        "^ordina(re)?$", "ordina (ora|adesso|subito)", "(effettua|conferma|completa|concludi|invia) (l )?(ordine|acquisto)",
        "trasferisci (denaro|soldi)", "chiama(re)?", "telefona(re)?", "videochiamata", "chiamata vocale",
        "pubblicare", "^pubblica$", "pubblica (ora|adesso|post|storia|commento|recensione|foto|video)",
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
    /// <summary>Russian and Arabic: whole words.</summary>
    internal static readonly string[] Spaced =
    [
        "отправить", "послать", "переслать", "оплатить", "заплатить", "купить", "заказать", "оформить заказ", "перевести деньги", "позвонить", "видеозвонок", "опубликовать",
        "إرسال", "أرسل", "ارسل", "ادفع", "دفع", "شراء", "اشتر", "اشتري", "اطلب", "تأكيد الطلب", "إتمام الطلب", "اتصل", "مكالمة فيديو", "مكالمة صوتية", "نشر", "انشر", "تحويل الأموال",
    ];
    /// <summary>"اتصال" is also "connection", "вызов" also a challenge: only as the whole label.</summary>
    internal static readonly string[] SpacedWhole = ["اتصال", "вызов"];
}
