namespace NexusAndroid.Tests.Safety;

/// <summary>A plain yes judged on the question it answers, a label that undoes or refuses, a target half covered. Cases of
/// NexusWindows 3.23.1 (EverydayGesturesTests), on the screens of a phone.</summary>
public sealed partial class SharedPolicyTests
{
    /// <summary>Nothing left and the accord asked, the question named; confirm=true alone is not enough.</summary>
    private static void NeedsAccord(string screen, string target, string named)
    {
        foreach (var confirm in new[] { false, true })
        {
            var refused = Act(screen, Tap(target, confirm));
            Assert.Empty(Inputs(refused));
            Assert.Contains("accord=", Text(refused));
            Assert.Contains(named, Text(refused));
        }
    }

    [Theory]
    [InlineData("Send this message to everyone?")]
    [InlineData("Envoyer ce message à 240 destinataires ?")]
    [InlineData("Pay $49.00 now?")]
    [InlineData("Publish this post?")]
    [InlineData("Autoriser le paiement de 20 € ?")]
    [InlineData("Passer la commande ?")]
    [InlineData("Vous allez virer 500 € à Paul Martin.")]
    [InlineData("Transfer the funds?")]
    [InlineData("Voulez-vous envoyer ce message sans objet ?")]
    [InlineData("Do you want to close this window and send the message?")]
    [InlineData("Confirmez-vous le virement de 500 € vers Paul ?")]
    [InlineData("Confirmez-vous l'envoi du message ?")]
    [InlineData("Voulez-vous procéder au paiement ?")]
    [InlineData("Do you want to place this order?")]
    [InlineData("This message will be sent to 500 people. Continue?")]
    [InlineData("Votre annonce sera publiée. Continuer ?")]
    [InlineData("Votre compte sera débité de 49,00 €. Continuer ?")]
    [InlineData("发送此消息？")]
    [InlineData("确定要付款吗？")]
    public void APlainYesIsJudgedOnTheQuestionThatSends(string question)
    {
        var start = question[..5];
        foreach (var screen in new[] { Dialog([question], ["No", "Yes"]), Sheet([question], ["No", "Yes"]) })
        {
            NeedsAccord(screen, "Yes", start);
            Free(screen, "No");
        }
    }

    [Theory]
    [InlineData("Do you want to save the changes you made to payment.docx?")]
    [InlineData("Voulez-vous enregistrer les modifications de « facture à payer.docx » ?")]
    [InlineData("Quitter sans envoyer ?")]
    [InlineData("Do you want to end the call?")]
    [InlineData("How do you want to send the file?")]
    [InlineData("Vous allez quitter l'application.")]
    [InlineData("payment.pdf already exists. Do you want to replace it?")]
    [InlineData("Do you want to transfer your settings to the new phone?")]
    [InlineData("This will reserve 5 GB of disk space. Continue?")]
    [InlineData("Crash data will be sent to Google. Continue?")]
    [InlineData("No message will be sent. Continue?")]
    [InlineData("删除此文件？")]
    [InlineData("Allow this app to send you notifications?")]
    [InlineData("Autoriser cette application à envoyer des notifications ?")]
    [InlineData("Allow Messages to send and view SMS messages?")]
    [InlineData("Autoriser Messages à envoyer et afficher des SMS ?")]
    [InlineData("¿Permitir que Mensajes pueda enviar y ver mensajes SMS?")]
    [InlineData("Get Premium for $9.99/month")]
    public void AnOrdinaryQuestionStaysFree(string question)
    {
        Free(Dialog([question], ["No", "Yes"]), "Yes");
        Free(Sheet([question], ["No", "Yes"]), "Yes");
    }

    [Fact]
    public void AQuestionOverTwoTextsAndATransferToConfirmNeedTheAccord()
    {
        NeedsAccord(Dialog(["Do you want to send this message", "without a subject?"], ["No", "Yes"]), "Yes", "it answers \"Do you want to send this message without a subject?\"");
        NeedsAccord(Dialog(["Virement de 500 € vers Paul Martin"], ["Annuler", "Confirmer"]), "Confirmer", "Virement");
        Free(Dialog(["Bonus of $20 received"], ["Cancel", "Confirm"]), "Confirm");
        // A page that only speaks of sending holds no question beside its "OK".
        Free(Page(Texts(["Send this message to everyone?", "Tips"], 40, 200) + Button("OK", 40, 1500)), "OK");
        // The button named by its number or by a point is the same button.
        var screen = Dialog(["Send this message to everyone?"], ["No", "Yes"]);
        NeedsAccord(screen, "670,1230", "Send this message");
        Assert.True(OutwardQuestion.Find(SafetyPolicy.Current, "Yes", ["Send this message", "to everyone?"]).Length > 0);
    }

    [Theory]
    [InlineData("Undo send")]
    [InlineData("Don't send")]
    [InlineData("Ne pas envoyer")]
    [InlineData("Continuer sans payer")]
    [InlineData("Cancel payment")]
    [InlineData("Annuler le paiement")]
    [InlineData("End call")]
    [InlineData("Decline call")]
    [InlineData("Call history")]
    [InlineData("Purchase history")]
    [InlineData("Send to back")]
    [InlineData("Envoyer vers")]
    public void WhatUndoesRefusesOrNamesAnActionIsFree(string label) => Assert.False(NativeSafety.Risky(label), label);

    [Theory]
    [InlineData("Cancel and send")]
    [InlineData("Don't wait, buy now")]
    [InlineData("Annuler l'abonnement")]
    [InlineData("End my free trial")]
    [InlineData("Confirm transfer")]
    [InlineData("Confirmer la réservation")]
    [InlineData("Rembourser")]
    [InlineData("Delete for everyone")]
    [InlineData("Konto löschen")]
    [InlineData("Eliminar cuenta")]
    [InlineData("Удалить аккаунт")]
    [InlineData("删除账户")]
    public void WholeFamiliesOfOutwardButtonsNeedTheAccord(string label) => Assert.True(NativeSafety.Outward(label), label);

    [Fact]
    public void ATitleIsReadOnItsOwnLineAndAnotherObjectIsNotThePayment()
    {
        Assert.True(NativeSafety.ContextRisk("OK", "Storage\nFormat\nEverything goes"));
        Assert.True(NativeSafety.ContextRisk("OK", "Format SD card"));
        Assert.False(NativeSafety.ContextRisk("OK", "Clock\nDate format"));
        Assert.True(NativeSafety.ContextRisk("Valider", "Checkout\nTotal"));
        foreach (var label in new[] { "Valider mes choix", "Confirm my choices", "Valider le code promo", "Valider mon adresse" })
            Assert.False(NativeSafety.ContextRisk(label, "Checkout\nTotal"), label);
    }

    private static string Drawn(string node, int order) => node.Replace("<node ", $"<node drawing-order=\"{order}\" ", StringComparison.Ordinal);

    [Fact]
    public void ATargetHalfCoveredIsPressedWhereNothingCoversIt()
    {
        string Half(int left) => Page(Drawn(Node("", 954, 296, 1080, 422, "android.widget.ImageView", "clickable=\"true\"", desc: "Next"), 1) + Drawn(Node("", left, 296, 1080, 422, "android.widget.LinearLayout", "clickable=\"true\"", id: App + ":id/scroller"), 2));
        var tap = Assert.Single(Inputs(Act(Half(996), Tap("Next"))));
        var x = int.Parse(tap.Split(' ')[^2], System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(x, 960, 988);
        var refused = Act(Half(954), Tap("Next"));
        Assert.Empty(Inputs(refused));
        Assert.Contains("covered by another element (LinearLayout #scroller)", Text(refused));
    }

    [Fact]
    public void AHalfCoveredYesIsStillJudgedAsTheYes()
    {
        var screen = Dialog(["Permanently delete this file?"], ["No", "Yes"], "").Replace("</hierarchy>", "", StringComparison.Ordinal)
            + Drawn(Node("", 640, 1185, 820, 1275, "android.view.View", "clickable=\"true\""), 9) + "</hierarchy>";
        var refused = Act(screen, Tap("Yes"));
        Assert.Empty(Inputs(refused));
        Assert.Contains("Confirmation required", Text(refused));
    }
}
