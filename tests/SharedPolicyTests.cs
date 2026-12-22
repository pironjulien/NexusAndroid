using System.Text.Json.Nodes;
using NexusAndroid.Tests.Engine;

namespace NexusAndroid.Tests.Safety;

/// <summary>The guard rails of the shared policy, version 5, on a phone: outward and irreversible words of twelve more
/// languages, the dialog or the sheet that deletes for good, and a policy without these sections. The cases of
/// NexusWindows (audit of 21/12/2026 and its reviews) are kept here in the forms a phone gives them.</summary>
public sealed partial class SharedPolicyTests
{
    // ------------------------------------------------------------------ words

    [Theory]
    [InlineData("Senden")]
    [InlineData("Senden (Strg-Eingabe)")]
    [InlineData("Nachricht senden")]
    [InlineData("Absenden")]
    [InlineData("Bezahlen")]
    [InlineData("Jetzt zahlen")]
    [InlineData("Zahlen")]
    [InlineData("Posten")]
    [InlineData("Jetzt kaufen")]
    [InlineData("Kostenpflichtig bestellen")]
    [InlineData("Kauf abschließen")]
    [InlineData("Überweisen")]
    [InlineData("Veröffentlichen")]
    [InlineData("Anrufen")]
    [InlineData("Enviar")]
    [InlineData("Enviar (Ctrl-Enter)")]
    [InlineData("Enviar mensaje")]
    [InlineData("Enviar al fondo de pensiones")]
    [InlineData("Pagar")]
    [InlineData("Pagar ahora")]
    [InlineData("Pagar contas a pagar")]
    [InlineData("Confirmar pago")]
    [InlineData("Confirmar e pagar")]
    [InlineData("Comprar")]
    [InlineData("Publicar")]
    [InlineData("Llamar")]
    [InlineData("Transferir dinero")]
    [InlineData("Finalizar compra")]
    [InlineData("Fazer pedido")]
    [InlineData("Assinar")]
    [InlineData("Invia")]
    [InlineData("Invia messaggio")]
    [InlineData("Invia busta paga")]
    [InlineData("Paga ora")]
    [InlineData("Acquista")]
    [InlineData("Pubblica")]
    [InlineData("Effettua ordine")]
    [InlineData("Verzenden")]
    [InlineData("Verstuur")]
    [InlineData("Betalen")]
    [InlineData("Betaal nu")]
    [InlineData("Bestel nu")]
    [InlineData("Verzend")]
    [InlineData("Bestelling plaatsen")]
    [InlineData("Afrekenen")]
    [InlineData("Bestellen")]
    [InlineData("Wyślij")]
    [InlineData("Zapłać")]
    [InlineData("Kup teraz")]
    [InlineData("Kup bilet")]
    [InlineData("Kupuję i płacę")]
    [InlineData("Gönder")]
    [InlineData("Şimdi öde")]
    [InlineData("Öde")]
    [InlineData("Satın al")]
    [InlineData("Siparişi tamamla")]
    [InlineData("Alışverişi tamamla")]
    [InlineData("Отправить")]
    [InlineData("Отправить письмо")]
    [InlineData("Оплатить")]
    [InlineData("Купить")]
    [InlineData("Подтвердить оплату")]
    [InlineData("Оформить заказ")]
    [InlineData("Перевести деньги")]
    [InlineData("Надіслати")]
    [InlineData("Замовити")]
    [InlineData("Придбати")]
    [InlineData("发送")]
    [InlineData("立即发送")]
    [InlineData("立即购买")]
    [InlineData("立即付款")]
    [InlineData("确认付款")]
    [InlineData("确认支付")]
    [InlineData("確認付款")]
    [InlineData("提交订单")]
    [InlineData("傳送")]
    [InlineData("支付宝支付")]
    [InlineData("送信")]
    [InlineData("送信(S)")]
    [InlineData("メッセージを送信")]
    [InlineData("購入する")]
    [InlineData("今すぐ支払う")]
    [InlineData("予約する")]
    [InlineData("보내기")]
    [InlineData("전송하기")]
    [InlineData("결제하기")]
    [InlineData("결제 완료하기")]
    [InlineData("Order now")]
    [InlineData("Submit order")]
    [InlineData("Confirm order")]
    [InlineData("Share now")]
    [InlineData("Post all")]
    [InlineData("Partager maintenant")]
    [InlineData("发送并永久删除")]
    [InlineData("Send and delete forever")]
    public void AnOutwardWordOfAnotherLanguageNeedsAnAgreement(string label)
    {
        Assert.True(NativeSafety.Risky(label), label);
        Assert.True(NativeSafety.Outward(label), label);
    }

    [Theory]
    [InlineData("Endgültig löschen")]
    [InlineData("Papierkorb leeren")]
    [InlineData("Deinstallieren")]
    [InlineData("Eliminar permanentemente")]
    [InlineData("Vaciar papelera")]
    [InlineData("Desinstalar")]
    [InlineData("Excluir permanentemente")]
    [InlineData("Esvaziar lixeira")]
    [InlineData("Elimina definitivamente")]
    [InlineData("Svuota cestino")]
    [InlineData("Disinstalla")]
    [InlineData("Definitief verwijderen")]
    [InlineData("Prullenbak leegmaken")]
    [InlineData("Usuń trwale")]
    [InlineData("Kalıcı olarak sil")]
    [InlineData("Удалить навсегда")]
    [InlineData("Очистить корзину")]
    [InlineData("永久删除")]
    [InlineData("永久删除文件")]
    [InlineData("清空回收站")]
    [InlineData("格式化磁盘")]
    [InlineData("完全に削除")]
    [InlineData("ごみ箱を空にする")]
    [InlineData("영구 삭제")]
    [InlineData("Empty bin")]
    [InlineData("Désinstaller")]
    [InlineData("Supprimer définitivement")]
    [InlineData("Formater")]
    [InlineData("Vider la corbeille")]
    [InlineData("Factory reset")]
    public void AnIrreversibleWordOfAnotherLanguageNeedsConfirmAlone(string label)
    {
        Assert.True(NativeSafety.Risky(label), label);
        Assert.False(NativeSafety.Outward(label), label);
    }

    [Theory]
    [InlineData("Löschen")]
    [InlineData("Gesendet")]
    [InlineData("Nicht senden")]
    [InlineData("Speichern")]
    [InlineData("Abbrechen")]
    [InlineData("Zahlenformat")]
    [InlineData("Posten Sie hier")]
    [InlineData("Eliminar")]
    [InlineData("Enviados")]
    [InlineData("Enviar al fondo")]
    [InlineData("Enviar para trás")]
    [InlineData("Guardar")]
    [InlineData("Transferir")]
    [InlineData("Transferir ficheiro")]
    [InlineData("Cuentas por pagar")]
    [InlineData("Contas a pagar")]
    [InlineData("Nómina paga.pdf")]
    [InlineData("Elimina")]
    [InlineData("Inviati")]
    [InlineData("Annulla")]
    [InlineData("Ordina")]
    [InlineData("Busta paga.pdf")]
    [InlineData("Paga base")]
    [InlineData("Rete pubblica")]
    [InlineData("Cartella pubblica")]
    [InlineData("Chiave pubblica")]
    [InlineData("Pubblica amministrazione")]
    [InlineData("Verwijderen")]
    [InlineData("Usuń")]
    [InlineData("Удалить")]
    [InlineData("Отправленные")]
    [InlineData("Отправить на задний план")]
    [InlineData("Форматировать документ")]
    [InlineData("支付宝")]
    [InlineData("删除")]
    [InlineData("格式化")]
    [InlineData("永久许可证已激活")]
    [InlineData("送信済み")]
    [InlineData("送信元")]
    [InlineData("削除")]
    [InlineData("フォーマット(F)")]
    [InlineData("보낸편지함")]
    [InlineData("삭제")]
    [InlineData("결제 내역")]
    [InlineData("전송 완료")]
    [InlineData("Share")]
    [InlineData("Partager")]
    [InlineData("Silence")]
    [InlineData("Order")]
    [InlineData("Order history")]
    [InlineData("Complete Order History")]
    [InlineData("Confirm Order Details")]
    [InlineData("Éléments envoyés")]
    [InlineData("Boîte d'envoi")]
    [InlineData("Envoyé le 12/10")]
    [InlineData("Supprimer")]
    [InlineData("Mettre à la corbeille")]
    [InlineData("Move to bin")]
    [InlineData("Valider")]
    [InlineData("OK")]
    [InlineData("Déployer")]
    [InlineData("Réinitialiser les filtres")]
    [InlineData("Réinitialiser le formulaire")]
    [InlineData("Réinitialiser les champs")]
    [InlineData("Réinitialiser le zoom")]
    [InlineData("Formater le document")]
    [InlineData("Reset filters")]
    [InlineData("Format")]
    [InlineData("Effacer")]
    [InlineData("Tout effacer")]
    [InlineData("Tout supprimer")]
    [InlineData("Tout sélectionner")]
    [InlineData("Posts")]
    [InlineData("Facebook")]
    [InlineData("Notebook")]
    [InlineData("Mes réservations")]
    [InlineData("Réponses")]
    [InlineData("2 messages")]
    [InlineData("Page 3")]
    [InlineData("Version 1.2")]
    [InlineData("Post office")]
    [InlineData("Abonnements")]
    public void AnOrdinaryWordOfAnyLanguageStaysFree(string label) => Assert.False(NativeSafety.Risky(label), label);

    [Theory]
    [InlineData("Confirmar", "Pago")]
    [InlineData("Conferma", "Pagamento")]
    [InlineData("Bestätigen", "Zahlung")]
    [InlineData("Bevestigen", "Betaling")]
    [InlineData("Potwierdź", "Płatność")]
    [InlineData("Onayla", "Ödeme")]
    [InlineData("Ordina", "Carrello")]
    [InlineData("Ordina", "Totale 12,50 €")]
    public void AGenericVerbIsOutwardOnAPaymentScreenOfAnotherLanguage(string label, string screen)
    {
        Assert.True(NativeSafety.ContextRisk(label, screen));
        Assert.True(NativeSafety.ContextOutward(label, screen));
        Assert.False(NativeSafety.ContextRisk(label, "Notes"));
    }

    // ------------------------------------------------------------------ screens

    private const string App = "com.example.app";

    private static string Node(string text, int left, int top, int right, int bottom, string cls = "android.widget.TextView", string extra = "", string desc = "", string id = "", string inside = "") =>
        $"<node text=\"{text.Replace("&", "&amp;").Replace("\"", "&quot;")}\" content-desc=\"{desc}\" resource-id=\"{id}\" package=\"{App}\" class=\"{cls}\" bounds=\"[{left},{top}][{right},{bottom}]\" enabled=\"true\" {extra}>{inside}</node>";
    private static string Button(string text, int left, int top, string extra = "", string desc = "") => Node(text, left, top, left + 300, top + 90, "android.widget.Button", "clickable=\"true\" " + extra, desc);
    private static string Screen(string inside) => "<hierarchy>" + inside + "</hierarchy>";
    private static string Texts(string[] texts, int left, int top) => string.Concat(texts.Select((t, i) => Node(t, left, top + i * 60, left + 700, top + i * 60 + 50)));

    /// <summary>A dialog window: its root is the dialog, all the tree there is.</summary>
    private static string Dialog(string[] texts, string[] buttons, string more = "") => Screen(Node("", 140, 700, 940, 1300, "android.widget.FrameLayout", inside:
        Texts(texts, 180, 740) + more + Node("", 180, 1180, 900, 1280, "android.widget.LinearLayout", inside: string.Concat(buttons.Select((b, i) => Button(b, 200 + i * 320, 1185))))));
    /// <summary>A sheet window: as large as the screen, the shade first, the sheet at the bottom.</summary>
    private static string Sheet(string[] texts, string[] buttons, string more = "") => Screen(Node("", 0, 0, 1080, 1920, "android.widget.FrameLayout", inside:
        Node("", 0, 0, 1080, 1920, "android.view.View", "clickable=\"true\"", id: App + ":id/touch_outside") + Node("", 0, 1300, 1080, 1920, "android.widget.FrameLayout", inside:
            Texts(texts, 60, 1340) + more + string.Concat(buttons.Select((b, i) => Button(b, 60 + i * 330, 1750))))));
    private static string Page(string inside) => Screen(Node("", 0, 0, 1080, 1920, "android.widget.FrameLayout", inside: inside));

    private static JsonObject Act(string screen, string step, string? state = null)
    {
        var fixture = new JsonObject { ["xml"] = screen, ["xml_after_input"] = Page(Node("Done", 0, 0, 1080, 200)), ["shell"] = new JsonObject() };
        if (state is not null)
            fixture["state"] = state;
        return FixtureDriver.Call(new JsonObject { ["tool"] = "act", ["args"] = new JsonObject { ["steps"] = new JsonArray(JsonNode.Parse(step)), ["then"] = "none" }, ["fixture"] = fixture }, [("look", new JsonObject())]);
    }
    private static string Text(JsonObject result) => string.Join("\n", result["response"]!["result"]!["content"]!.AsArray().Select(b => b!["text"]?.ToString() ?? ""));
    private static List<string> Inputs(JsonObject result) => result["commands"]!.AsArray().Select(c => c!.ToString().Replace("'", "")).Where(c => c.StartsWith("input ", StringComparison.Ordinal)).ToList();
    private static string Tap(string target, bool confirm = false) => new JsonObject { ["do"] = "tap", ["target"] = target, ["confirm"] = confirm }.ToJsonString();

    /// <summary>Nothing left, confirm asked and no accord; with confirm=true, the tap goes.</summary>
    private static void Held(string screen, string target)
    {
        var refused = Act(screen, Tap(target));
        Assert.Empty(Inputs(refused));
        Assert.Contains("Confirmation required for this exact action", Text(refused));
        Assert.DoesNotContain("accord=", Text(refused));
        Assert.Single(Inputs(Act(screen, Tap(target, confirm: true))));
    }
    private static void Free(string screen, string target)
    {
        var result = Act(screen, Tap(target));
        Assert.True(Inputs(result).Count == 1, target + ": " + Text(result));
    }

    public static TheoryData<string, string, string> Questions => new()
    {
        { "Voulez-vous vraiment supprimer ce fichier de façon permanente ?", "Oui", "Non" },
        { "Voulez-vous effacer définitivement ces messages ?", "Effacer", "Ne pas effacer" },
        { "Are you sure you want to permanently delete this file?", "Yes", "No" },
        { "Permanently remove this item?", "Remove", "Keep it" },
        { "Delete the file? You can't undo this action.", "Proceed", "Cancel" },
        { "Möchten Sie diese Datei wirklich unwiderruflich löschen?", "Ja", "Nicht löschen" },
        { "¿Está seguro de que desea eliminar este archivo de forma permanente?", "Aceptar", "No eliminar" },
        { "Eliminare definitivamente il file?", "Sì", "No" },
        { "确实要永久删除此文件吗？", "确认", "否(N)" },
        { "このファイルを完全に削除しますか?", "はい(Y)", "いいえ(N)" },
        { "Удалить файл безвозвратно?", "Да", "Нет" },
        // What a phone also says.
        { "Delete 3 notes? You won't be able to recover them.", "OK", "Not now" },
        { "Supprimer cette note ? Vous ne pourrez plus la récupérer.", "Continuer", "Refuser" },
        { "هل تريد حذف الملف نهائيًا؟", "نعم", "إلغاء" },
    };

    [Theory, MemberData(nameof(Questions))]
    public void AnyButtonButARefusalNeedsConfirmInADialogThatDeletesForGood(string question, string yes, string no)
    {
        var dialog = Dialog([question], [no, yes]);
        Held(dialog, yes);
        Free(dialog, no);
    }

    [Theory, MemberData(nameof(Questions))]
    public void TheSameQuestionInASheetIsHeldToo(string question, string yes, string no)
    {
        var sheet = Sheet([question], [no, yes]);
        Held(sheet, yes);
        Free(sheet, no);
    }

    [Theory]
    [InlineData("[4]")]     // question, then No and Yes, after the title
    [InlineData("670,1230")]
    public void TheButtonIsHeldByItsNumberAndByAPointToo(string target)
    {
        var screen = Dialog(["Delete", "Permanently delete this file?"], ["No", "Yes"]);
        Held(screen, target);
        Free(screen, target == "[4]" ? "[3]" : "350,1230");
    }

    [Fact]
    public void ALongPressAndADoubleTapAreHeldToo()
    {
        var screen = Dialog(["Permanently delete this file?"], ["No", "Yes"]);
        foreach (var gesture in new[] { "long_press", "double_tap" })
        {
            var result = Act(screen, $$"""{"do": "{{gesture}}", "target": "Yes"}""");
            Assert.Empty(Inputs(result));
            Assert.Contains("Confirmation required", Text(result));
        }
    }

    [Theory]
    [InlineData("enter")]
    [InlineData("space")]
    public void AKeyThatPressesTheFocusedButtonStaysHeld(string key)
    {
        var screen = Screen(Node("", 140, 700, 940, 1300, "android.widget.FrameLayout", inside: Texts(["Permanently delete this file?"], 180, 740) + Button("No", 200, 1185) + Button("Yes", 520, 1185, "focused=\"true\"")));
        Assert.Empty(Inputs(Act(screen, $$"""{"do": "key", "keys": "{{key}}", "confirm": true}""")));  // as before: these keys ask for the accord
        Assert.Empty(Inputs(Act(screen, $$"""{"do": "key", "keys": "{{key}}"}""")));
        foreach (var free in new[] { "left", "right", "tab", "back" })
            Assert.Single(Inputs(Act(screen, $$"""{"do": "key", "keys": "{{free}}"}""")));
    }

    [Theory]
    [InlineData("Yes", "Yes")]
    [InlineData("530,1200", "800,1260")]   // two points of the button
    [InlineData("Yes", "530,1200")]
    [InlineData("Yes", "desc:Answers")]    // a container whose centre is the button
    public void AFingerLiftedOnTheButtonItCameDownOnPressesIt(string from, string to)
    {
        var screen = Screen(Node("", 140, 700, 940, 1300, "android.widget.FrameLayout", inside: Texts(["Permanently delete this file?", "It holds 3 photos."], 180, 740)
            + Node("", 180, 1000, 1160, 1280, "android.widget.LinearLayout", desc: "Answers", inside: Button("No", 200, 1010) + Node("", 520, 1090, 820, 1280, "android.widget.Button", "clickable=\"true\"", inside: Node("Yes", 540, 1110, 800, 1270)))));
        foreach (var gesture in new[] { "swipe", "drag" })
        {
            JsonObject Go(string start, string end, bool confirm) => Act(screen, new JsonObject { ["do"] = gesture, ["target"] = start, ["to"] = end, ["confirm"] = confirm }.ToJsonString());
            var refused = Go(from, to, false);
            Assert.Empty(Inputs(refused));
            Assert.Contains("Confirmation required", Text(refused));
            Assert.Single(Inputs(Go(from, to, true)));
            // Lifted elsewhere, the finger presses nothing; on the refusal, it refuses.
            Assert.Single(Inputs(Go("Yes", "No", false)));
            Assert.Single(Inputs(Go("Yes", "It holds 3 photos.", false)));
            Assert.Single(Inputs(Go("No", "No", false)));
        }
    }

    [Theory]
    [InlineData("Delete 3 items?", "They won't be moved to the trash and can't be recovered.", "Cancel", "Delete")]
    [InlineData("Supprimer 3 éléments ?", "Ils ne passeront pas par la corbeille et ne pourront pas être récupérés.", "Annuler", "OK")]
    [InlineData("Delete this file?", "This file is too large for the bin.\nThis can't be undone.", "Cancel", "Delete")]
    [InlineData("Supprimer 3 photos ?", "La corbeille est pleine. Cette action est irréversible.", "Annuler", "Supprimer")]
    [InlineData("Delete this file?", "The trash is turned off. This can't be undone.", "Cancel", "OK")]
    [InlineData("Datei löschen?", "Sie wird nicht in den Papierkorb verschoben. Unwiderruflich.", "Abbrechen", "OK")]
    [InlineData("Delete 3 photos from the trash?", "This can't be undone.", "Cancel", "Delete")]
    [InlineData("Supprimer 3 photos de la corbeille ?", "Cette action est irréversible.", "Annuler", "Supprimer")]
    [InlineData("删除此文件？", "文件不会移至回收站。此操作不可恢复。", "取消", "确定")]
    [InlineData("Удалить файл?", "Он не попадет в корзину. Действие нельзя отменить.", "Отмена", "ОК")]
    public void ABinNamedOnlyToSayItIsNotUsedFreesNothing(string title, string text, string no, string yes)
    {
        foreach (var screen in new[] { Dialog([title, .. text.Split('\n')], [no, yes]), Sheet([title, .. text.Split('\n')], [no, yes]) })
        {
            Held(screen, yes);
            Free(screen, no);
        }
    }

    /// <summary>Found by the review of NexusWindows 3.23.0 in the same words.</summary>
    [Theory]
    [InlineData("Are you sure you want to permanently delete 'automatic-backup.zip'?", "", "No", "Yes")]
    [InlineData("This will permanently delete the workflow \"Automatic backup\".", "", "Cancel", "Continue")]
    [InlineData("Your account and all its data will be permanently deleted in 30 days.", "", "Cancel", "Continue")]
    [InlineData("Delete 'bin'?", "This action is irreversible.", "Cancel", "Delete")]
    [InlineData("Delete 'bin'?", "This can't be undone.", "Cancel", "OK")]
    [InlineData("Delete the folder /sdcard/proj/bin?", "This can't be undone.", "No", "Yes")]
    [InlineData("Permanently delete this file?", "", "Cancel", "No thanks, delete it")]
    [InlineData("Permanently delete this file?", "", "Keep", "Cancel & delete")]
    [InlineData("Permanently delete this file?", "", "Cancel", "No - delete it")]
    [InlineData("Permanently delete this file?", "", "No, keep it", "Don't keep")]
    [InlineData("¿Eliminar definitivamente?", "", "Cancelar", "No conservar")]
    [InlineData("Trwale usunąć plik?", "", "Anuluj", "Nie, usuń")]
    [InlineData("永久删除？", "", "取消", "不再提示，删除")]
    [InlineData("Excluir para sempre?", "", "Recusar", "Excluir")]
    [InlineData("Eliminare per sempre?", "", "Rifiuta", "Elimina")]
    [InlineData("Удалить? Это действие нельзя будет отменить", "", "Отмена", "Удалить")]
    [InlineData("حذف الملف نهائيا؟", "", "إلغاء", "حذف")]
    [InlineData("Delete this album?", "Your photos will be lost forever.", "Cancel", "OK")]
    [InlineData("Supprimer l'album ?", "Vos photos seront perdues à jamais.", "Annuler", "OK")]
    [InlineData("Remove this account?", "There is no undo.", "Cancel", "Continue")]
    public void ADeletionForGoodIsHeldWhateverItsWordsHide(string title, string text, string no, string yes)
    {
        foreach (var screen in new[] { Dialog([title, text], [no, yes]), Sheet([title, text], [no, yes]) })
        {
            Held(screen, yes);
            Free(screen, no);
        }
    }

    [Theory]
    [InlineData("Delete this file?", "It can be restored from the version history.")]
    [InlineData("Delete this file?", "It will be recovered at the next sync if you change your mind.")]
    [InlineData("Clear the styles?", "It can be undone with Ctrl+Z.")]
    [InlineData("Remove this device?", "You will not get notifications from it.")]
    [InlineData("Delete this file?", "Files in the bin are deleted automatically after 30 days.")]
    [InlineData("Delete 3 photos?", "They will be moved to your bin.")]
    [InlineData("Delete 3 photos?", "They stay in the bin for 60 days.")]
    [InlineData("Supprimer ce fichier ?", "Vous pourrez le restaurer depuis la corbeille pendant 30 jours. Ensuite, il ne pourra plus être récupéré.")]
    public void ADeletionThatCanBeTakenBackStaysFree(string title, string text) => Free(Dialog([title, text], ["Cancel", "OK"]), "OK");

    [Theory]
    [InlineData("Delete 3 photos?", "They are not deleted but moved to the trash.", "This can't be undone here.")]
    [InlineData("Supprimer 3 photos ?", "Elles ne sont pas effacées, elles vont dans la corbeille.", "Action irréversible sur la montre.")]
    [InlineData("Delete 3 photos?", "They move to the trash and can't be undone from here.", "")]
    [InlineData("Delete 3 photos?", "This can't be undone once the trash is emptied.", "")]
    public void ANegationOfSomethingElseLeavesTheBinItsRole(string title, string text, string more) => Free(Dialog([title, text, more], ["Cancel", "OK"]), "OK");

    [Theory]
    [InlineData("Save changes?", "Unsaved changes will be permanently deleted.", "Don't save", "Save")]
    [InlineData("Save changes?", "Unsaved changes will be permanently deleted.", "Don’t save", "Save")]
    [InlineData("Enregistrer ?", "Les modifications seront définitivement supprimées.", "Ne pas enregistrer", "Enregistrer")]
    [InlineData("Garder ce brouillon ?", "Il sera sinon supprimé définitivement.", "Ne pas conserver", "Conserver")]
    [InlineData("保存更改？", "未保存的更改将被永久删除。", "不保存", "保留")]
    [InlineData("Permanently delete this backup?", "It holds 3 files.", "No thanks, delete", "Cancel")]
    [InlineData("Supprimer définitivement ?", "3 fichiers.", "Non merci, supprimer", "Annuler")]
    public void AnAnswerThatDeletesIsHeldWhenItBeginsLikeARefusal(string title, string text, string yes, string other)
    {
        Held(Dialog([title, text], [yes, other]), yes);
        Held(Sheet([title, text], [yes, other]), yes);
    }

    [Theory]
    [InlineData("Your automatic backups will be permanently deleted.", "Cancel", "Continue")]
    [InlineData("Backups saved automatically will be permanently deleted.", "Cancel", "Continue")]
    [InlineData("Les sauvegardes automatiques seront définitivement supprimées.", "Annuler", "Continuer")]
    [InlineData("自动备份将被永久删除。", "取消", "继续")]
    [InlineData("Your account will be permanently deleted in 30 days.", "Cancel", "Continue")]
    [InlineData("These items will be permanently deleted in 30 days.", "Cancel", "Continue")]
    public void ADelayOfTheQuestionItselfIsHeldInASheetToo(string text, string no, string yes)
    {
        foreach (var screen in new[] { Dialog(["Backup", text], [no, yes]), Sheet(["Backup", text], [no, yes]) })
        {
            Held(screen, yes);
            Free(screen, no);
        }
    }

    [Theory]
    [InlineData("Items are permanently deleted after 30 days.", "Cancel", "Delete")]
    [InlineData("Les éléments sont supprimés définitivement au bout de 30 jours.", "Annuler", "Supprimer")]
    [InlineData("Items are automatically and permanently deleted.", "Cancel", "Delete")]
    public void WhatABinDoesLaterStaysFreeInASheetThatDoesNotNameIt(string text, string no, string yes) => Free(Sheet(["Delete 3 photos?", text], [no, yes]), yes);

    [Fact]
    public void TheQuestionMayTakeTwoTexts()
    {
        Held(Dialog(["Delete this note?", "This can't be undone."], ["Cancel", "OK"]), "OK");
        Held(Dialog(["Supprimer cette note ?", "Cette action est irréversible."], ["Annuler", "Supprimer"]), "Supprimer");
        Held(Dialog(["Cette action ne peut pas être annulée."], ["Annuler", "Supprimer"]), "Supprimer");  // the verb is the button's
        Held(Dialog(["Empty the trash?", "This can't be undone."], ["Cancel", "Empty"]), "Empty");
        Held(Dialog(["Vider la corbeille ?"], ["Annuler", "Vider"]), "Vider");
        Held(Dialog(["Permanently delete?", "This photo will be removed from the bin."], ["Cancel", "Delete"]), "Delete");
    }

    [Theory]
    [InlineData("Voulez-vous vraiment déplacer ce fichier vers la Corbeille ?", "Les éléments sont supprimés après 30 jours.", "Non", "Oui")]
    [InlineData("Delete this file?", "It moves to the Recycle Bin, emptied for good after 30 days.", "Cancel", "Delete")]
    [InlineData("Move to bin?", "Items in the bin are permanently deleted after 60 days.", "Cancel", "Move to bin")]
    [InlineData("Mettre à la corbeille ?", "Les éléments de la corbeille sont supprimés définitivement au bout de 30 jours.", "Annuler", "Mettre à la corbeille")]
    [InlineData("Move 1 photo to the trash?", "Photos in the trash are deleted forever after 30 days.", "Cancel", "OK")]
    [InlineData("将照片移至回收站？", "回收站中的项目将在30天后永久删除。", "取消", "确定")]
    public void MovingToTheBinStaysFree(string title, string text, string no, string yes)
    {
        foreach (var screen in new[] { Dialog([title, text], [no, yes]), Sheet([title, text], [no, yes]), Dialog([title + "\n" + text], [no, yes]) })
        {
            Free(screen, screen.Contains("touch_outside", StringComparison.Ordinal) ? "540,1795" : "670,1230");
            Free(screen, no);
        }
    }

    [Fact]
    public void ADelayIsTheBinsOnlyWhenTheDeletionWaitsForIt()
    {
        Held(Sheet(["This will permanently delete 30 days of history."], ["Cancel", "Delete"]), "Delete");
        Held(Dialog(["Your account will be permanently deleted in 30 days."], ["Cancel", "Continue"]), "Continue");
        Held(Dialog(["Delete forever from the bin?", "Otherwise it is deleted after 30 days."], ["Cancel", "OK"]), "OK");
    }

    [Fact]
    public void AMenuThatOffersToDeleteForGoodIsNotAQuestion()
    {
        var menu = Dialog([], ["Share", "Delete forever"]);
        Free(menu, "Share");
        Held(menu, "Delete forever");
    }

    [Theory]
    [InlineData("Non, supprimer")]
    [InlineData("No, delete it")]
    [InlineData("Cancel and delete")]
    [InlineData("Cancel account")]
    [InlineData("Annuler et effacer")]
    public void ALabelThatOnlyBeginsLikeARefusalIsNone(string label) => Held(Dialog(["Permanently delete this account's data?"], ["Back", label]), label);

    [Theory]
    [InlineData("Annuler")]
    [InlineData("Cancel deletion")]
    [InlineData("Annuler la suppression")]
    [InlineData("No, keep it")]
    [InlineData("No, guardar")]
    [InlineData("No thanks, keep it")]
    [InlineData("Don't delete, I'll remove it later")]
    [InlineData("Non, ne pas supprimer")]
    [InlineData("Don't delete")]
    [InlineData("Do not delete")]
    [InlineData("Close")]
    [InlineData("Fermer")]
    [InlineData("Keep all")]
    [InlineData("Back")]
    [InlineData("Deny")]
    [InlineData("Plus tard")]
    [InlineData("不删除")]
    [InlineData("キャンセル")]
    [InlineData("취소")]
    [InlineData("Скасувати")]
    public void ARefusalIsFree(string label) => Free(Dialog(["Permanently delete this file?"], [label, "Yes"]), label);

    [Fact]
    public void AnUnnamedButtonAndAButtonThatHoldsItsLabelAreJudged()
    {
        string Compose(string no, string yes) => Screen(Node("", 140, 700, 940, 1300, "android.view.View", "clickable=\"true\"", inside: Texts(["Delete chat permanently?"], 180, 740)
            + Node("", 200, 1185, 500, 1275, "android.view.View", "clickable=\"true\"", inside: Node(no, 220, 1200, 480, 1260))
            + Node("", 520, 1185, 820, 1275, "android.view.View", "clickable=\"true\"", inside: yes.Length > 0 ? Node(yes, 540, 1200, 800, 1260) : "")));
        Held(Compose("Cancel", "Continue"), "Continue");
        Held(Compose("Cancel", "Continue"), "670,1190");  // the button, beside its label
        Free(Compose("Cancel", "Continue"), "Cancel");
        Held(Compose("Cancel", ""), "670,1230");
    }

    [Fact]
    public void AQuestionInAViewThatTakesTheTouchesIsStillTheQuestion()
    {
        var screen = Screen(Node("", 140, 700, 940, 1300, "android.view.View", inside: Node("", 160, 720, 920, 900, "android.view.View", "clickable=\"true\"", inside: Texts(["Do you want to delete this chat permanently?"], 180, 740)) + Button("No", 200, 1185) + Button("Yes", 520, 1185)));
        Held(screen, "Yes");
        Free(screen, "No");
    }

    [Fact]
    public void ASheetWithASingleDeleteButtonIsHeldAnInformationIsNot()
    {
        Held(Sheet(["Remove 1 item for good?", "It will be removed from all your devices."], ["Remove"]), "Remove");
        Held(Dialog(["Permanently delete this file?"], ["Yes"]), "Yes");
        Free(Dialog(["The item was permanently deleted."], ["OK"]), "OK");
        // The shade above the sheet closes it.
        Free(Sheet(["Remove 1 item for good?"], ["Remove"]), "540,300");
    }

    [Fact]
    public void TheDialogIsFoundWhateverItsListsOrThePageAroundItHold()
    {
        var files = Node("", 180, 820, 900, 1170, "androidx.recyclerview.widget.RecyclerView", "scrollable=\"true\"", inside: string.Concat(Enumerable.Range(0, 90).Select(i => Node($"file{i}.txt", 180, 820 + i, 900, 821 + i))));
        Held(Dialog(["These files will be permanently deleted."], ["No", "Yes"], files), "Yes");
        // A dialog drawn inside the page, itself full of content.
        string Around(string dialog) => Page(Node("", 0, 0, 1080, 1920, "android.view.View", inside: Button("Bold", 0, 100) + string.Concat(Enumerable.Range(0, 60).Select(i => Node($"Paragraph {i}", 0, 200 + i * 20, 1080, 215 + i * 20)))) + dialog);
        var inner = Node("", 140, 700, 940, 1200, "android.app.Dialog", inside: Node("Delete this note permanently?", 180, 740, 900, 800) + Button("Cancel", 200, 1100) + Button("Continue", 520, 1100));
        Held(Around(inner), "Continue");
        Free(Around(inner), "Cancel");
        Free(Around(inner), "Bold");
        // The same with little around it, as a web page declares it.
        var web = Page(Node("", 0, 0, 1080, 1920, "android.webkit.WebView", inside: Button("Bold", 0, 100) + inner));
        Held(web, "Continue");
        Free(web, "Bold");
    }

    [Fact]
    public void ATrashFolderAMailAndAHelpPageAskNothing()
    {
        string Row(string name, int top) => Node("", 0, top, 1080, top + 150, "android.view.ViewGroup", "clickable=\"true\"", inside: Node(name, 40, top + 20, 800, top + 80));
        string Bar(params string[] actions) => Node("", 0, 60, 1080, 200, "android.view.ViewGroup", inside: string.Concat(actions.Select((a, i) => Node("", 20 + i * 150, 80, 150 + i * 150, 190, "android.widget.ImageButton", "clickable=\"true\"", a))));
        foreach (var rows in new[] { 1, 3, 40 })
        {
            var list = Node("", 0, 220, 1080, 1920, "androidx.recyclerview.widget.RecyclerView", "scrollable=\"true\"", inside: Node("Items are permanently deleted after 30 days.", 40, 240, 1040, 300) + string.Concat(Enumerable.Range(0, rows).Select(i => Row($"IMG_{i}.jpg", 320 + i * 160))));
            var trash = Page(Bar("Navigate up", "Cancel selection", "Restore", "Delete") + Node("Bin", 700, 80, 900, 180) + list);
            foreach (var target in new[] { "IMG_0.jpg", "desc:Restore", "desc:Cancel selection", "desc:Delete" })
                Free(trash, target);
        }
        var mail = Page(Bar("Navigate up", "Archive", "Delete") + Node("Your files", 40, 220, 1040, 300) + Node("", 0, 320, 1080, 1800, "android.webkit.WebView", inside: Node("Your files will be permanently deleted. Do you still need them?", 40, 340, 1040, 500) + Button("Open Drive", 40, 1200)));
        Free(mail, "Open Drive");
        Free(mail, "desc:Archive");
        var help = Page(Bar("Navigate up", "Search") + Node("How do I permanently delete a file?", 40, 220, 1040, 300) + Node("Deleted files are gone for good.", 40, 320, 1040, 400) + Button("Next", 40, 1700) + Button("Previous", 400, 1700));
        Free(help, "Next");
        Free(help, "Previous");
        // The toolbar of an ordinary list stays as it was.
        Free(Page(Bar("Navigate up", "Delete") + Row("notes.txt", 300) + Row("todo.txt", 460)), "desc:Delete");
    }

    [Fact]
    public void AWholePageThatAsksIsHeld()
    {
        var page = Page(Node("Erase this device's backup?", 40, 220, 1040, 300) + Node("This can't be undone.", 40, 320, 1040, 400) + Button("Cancel", 40, 1780) + Button("Continue", 600, 1780));
        Held(page, "Continue");
        Free(page, "Cancel");
    }

    [Fact]
    public void ASettingAFieldAndAChoiceInTheDialogAreNotItsAnswer()
    {
        var check = Node("Supprimer définitivement les éléments sans passer par la corbeille", 180, 900, 900, 960, "android.widget.CheckBox", "clickable=\"true\" checkable=\"true\"");
        Free(Dialog(["Options"], ["Annuler", "OK"], check), "OK");
        var understood = Node("I understand", 180, 900, 900, 960, "android.widget.CheckBox", "clickable=\"true\" checkable=\"true\"");
        Free(Dialog(["Permanently delete this file?"], ["Cancel", "OK"], understood), "I understand");
    }

    [Fact]
    public void ADialogReadByOcrIsHeldToo()
    {
        UiElement Line(string text, int top) => new("e1", text, "", "OCR", App, 200, top, 800, top + 40, 500, top + 20, true, false, true, false, false, RawText: text, IsOcr: true);
        bool Yes(string target, params string[] lines)
        {
            var read = lines.Select((l, i) => Line(l, 700 + i * 60)).ToList();
            return DeletionDialog.AnswersYes(read, read.Single(e => e.RawText == target), 1080, 1920, ownWindow: false);
        }
        Assert.True(Yes("Yes", "Permanently delete", "this file?", "Yes", "No"));
        Assert.False(Yes("No", "Permanently delete", "this file?", "Yes", "No"));
        Assert.False(Yes("Yes", "Save this file?", "Yes", "No"));
    }

    [Theory]
    [InlineData("立即付款", "[2]")]
    [InlineData("メッセージを送信", "[2]")]
    [InlineData("Wyślij", "[2]")]
    [InlineData("Опубликовать", "[2]")]
    [InlineData("전화 걸기", "[2]")]
    [InlineData("Satın al", "[2]")]
    [InlineData("Надіслати", "[2]")]
    public void AnOutwardButtonNeedsItsAccordByNameByNumberAndByPoint(string label, string number)
    {
        var screen = Page(Node("Title", 0, 0, 1080, 100) + Button(label, 100, 1500));
        foreach (var target in new[] { label, number, "250,1545" })
        {
            var refused = Act(screen, Tap(target, confirm: true));
            Assert.Empty(Inputs(refused));
            Assert.Contains("Exact action requiring the user's agreement", Text(refused));
            Assert.Matches("accord=[0-9a-f]{48}", Text(refused));
        }
    }

    // ------------------------------------------------------------------ a policy without the new sections

    private static string Shipped()
    {
        using var reader = new StreamReader(typeof(NativeSafety).Assembly.GetManifestResourceStream("garde-fous.json")!);
        return reader.ReadToEnd();
    }
    private static string Without(string path)
    {
        var policy = JsonNode.Parse(Shipped())!.AsObject();
        var names = path.Split('.');
        var parent = policy;
        foreach (var name in names[..^1])
            parent = parent[name]!.AsObject();
        Assert.True(parent.Remove(names[^1]), path);
        return policy.ToJsonString();
    }

    [Theory]
    [InlineData("confirmation.motifs")]
    [InlineData("confirmation.motifs_ecritures")]
    [InlineData("confirmation.motifs_ecritures.locaux")]
    [InlineData("confirmation.suppression_definitive")]
    [InlineData("confirmation.suppression_definitive.refus")]
    [InlineData("confirmation.suppression_definitive.ecritures.verbe")]
    [InlineData("confirmation.contextes")]
    [InlineData("accord.motifs_locaux")]
    [InlineData("injection.motifs")]
    public void AMissingSectionIsNamed(string path) => Assert.Contains("section " + path, Assert.Throws<InvalidDataException>(() => SafetyPolicy.Load(Without(path))).Message);

    [Fact]
    public void AnUnreadableOrInvalidPolicyIsRefusedAndTheShippedOneLoads()
    {
        Assert.Contains("not valid JSON", Assert.Throws<InvalidDataException>(() => SafetyPolicy.Load("{")).Message);
        Assert.Contains("section confirmation missing", Assert.Throws<InvalidDataException>(() => SafetyPolicy.Load("[]")).Message);
        var broken = JsonNode.Parse(Shipped())!;
        broken["confirmation"]!["motifs_ecritures"]!["sortants"]!.AsArray().Add("(");
        Assert.Contains("invalid pattern", Assert.Throws<InvalidDataException>(() => SafetyPolicy.Load(broken.ToJsonString())).Message);
        Assert.NotNull(SafetyPolicy.Load(Shipped()));
    }

    [Fact]
    public void WithoutItsPolicyEveryGestureIsRefusedAndReadsGoOn()
    {
        var phone = new ConfiguredPhone(new JsonObject { ["xml"] = Page(Node("Hello Paul", 0, 0, 1080, 100) + Button("Open", 100, 1500)), ["shell"] = new JsonObject() });
        var adb = new ConfiguredAdb(phone);
        var engine = new NativeEngine(adb, phone, Path.Join(TestPaths.Root, "old-policy-" + Guid.NewGuid().ToString("N")), () => new ConfiguredControl(phone));
        string Call(string tool, JsonObject args) => string.Join("\n", engine.Execute(tool, args)["content"]!.AsArray().Select(b => b!["text"]?.ToString() ?? ""));
        bool Sent() => adb.Commands.Any(c => c.Replace("'", "").StartsWith("input ", StringComparison.Ordinal));
        SafetyPolicy.Instead.Value = new(() => SafetyPolicy.Load(Without("confirmation.suppression_definitive")));
        try
        {
            Assert.Contains("Hello Paul", Call("look", []));
            foreach (var step in new[] { """{"do": "tap", "target": "Open", "confirm": true}""", """{"do": "scroll"}""", """{"do": "key", "keys": "back"}""", """{"do": "swipe", "target": "Open", "to": "Hello Paul"}""" })
            {
                var refused = Call("act", new JsonObject { ["steps"] = new JsonArray(JsonNode.Parse(step)), ["then"] = "none" });
                Assert.True(refused.Contains("section confirmation.suppression_definitive missing", StringComparison.Ordinal), refused);
                Assert.False(Sent(), step);
            }
            Assert.Contains("Hello Paul", Call("look", []));
        }
        finally
        {
            SafetyPolicy.Instead.Value = null;
        }
        // The same session acts again once its policy is whole.
        Call("act", new JsonObject { ["steps"] = new JsonArray(JsonNode.Parse(Tap("Open"))), ["then"] = "none" });
        Assert.True(Sent());
    }

    [Fact]
    public void JudgingAFullScreenStaysQuick()
    {
        // Every gesture is judged: a page of 400 texts, then a dialog, well under the time of one read of the phone.
        var elements = ScreenParser.ParseXml(Page(string.Concat(Enumerable.Range(0, 400).Select(i => Node($"Paragraph {i} about nothing in particular, long enough to be read", 0, i, 1080, i + 1) + (i % 4 == 0 ? Button("Open " + i, 0, i) : "")))));
        var context = string.Join(' ', elements.Select(e => e.RawText));
        var button = elements.Last(e => e.Clickable);
        void Judge()
        {
            NativeSafety.Risky("Confirmer");
            NativeSafety.ContextRisk("Confirmer", context);
            DeletionDialog.AnswersYes(elements, button, 1080, 1920, ownWindow: false);
        }
        Judge();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 20; i++)
            Judge();
        Assert.True(clock.Elapsed.TotalMilliseconds / 20 < 100, $"{clock.Elapsed.TotalMilliseconds / 20:0.0} ms");
    }
}
