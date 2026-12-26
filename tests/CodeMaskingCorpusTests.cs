using System.Security;

namespace NexusAndroid.Tests;

/// <summary>Screens as phones show them, in English and in French: the secrets that version 1.2.4 hid and that must stay
/// hidden, and the few values whose own form says what they are.</summary>
public sealed class CodeMaskingCorpusTests
{
    private const string Text = "android.widget.TextView", Button = "android.widget.Button", Field = "android.widget.EditText", List = "androidx.recyclerview.widget.RecyclerView";
    private static string Node(string cls, string text, int top, int height = 60, string id = "", string desc = "", string extra = "", string inside = "", int left = 40, int right = 1040) =>
        $"<node class='{cls}' package='com.example.app' text='{SecurityElement.Escape(text)}' content-desc='{SecurityElement.Escape(desc)}' resource-id='{(id.Length > 0 ? "com.example.app:id/" + id : "")}' bounds='[{left},{top}][{right},{top + height}]' {extra}>{inside}</node>";
    private static string Screen(params string[] nodes) => "<hierarchy>" + Node("android.widget.FrameLayout", "", 0, 2400, inside: string.Concat(nodes)) + "</hierarchy>";
    private static string Scroll(string cls, IEnumerable<string> rows) => Node(cls, "", 300, 2000, extra: "scrollable='true'", inside: string.Concat(rows));

    /// <summary>A list of conversations: sender, snippet, day, as Google Messages, WhatsApp and mail apps draw it.</summary>
    private static string Conversations(string header, params (string Name, string Snippet)[] rows) => Screen(
        Node(Text, "Messages", 100), Node(Button, header, 100, extra: "clickable='true'", left: 800),
        Scroll(List, rows.Select((r, i) => Node("android.view.ViewGroup", "", 300 + i * 190, 190, "row", extra: "clickable='true'",
            inside: Node(Text, r.Name, 310 + i * 190, id: "conversation_name") + Node(Text, r.Snippet, 380 + i * 190, id: "conversation_snippet") + Node(Text, "Tue", 310 + i * 190, id: "conversation_timestamp", left: 950)))));
    /// <summary>One conversation: a bubble and its hour in each row.</summary>
    private static string Thread(params string[] bubbles) => Screen(
        Node(Text, "Alice", 100),
        Scroll(List, bubbles.Select((b, i) => Node("android.view.ViewGroup", "", 300 + i * 190, 190, "bubble", inside: Node(Text, b, 310 + i * 190, id: "message_text") + Node(Text, "12:0" + i, 400 + i * 190, id: "message_time")))));
    private static string Shown(string xml) => string.Join('\n', ScreenParser.ParseXml(xml).Select(e => e.Text + " | " + e.ContentDesc + " | " + e.State));

    /// <summary>Every secret here was hidden by version 1.2.4.</summary>
    public static TheoryData<string, string> Codes
    {
        get
        {
            var data = new TheoryData<string, string>();
            void Add(string code, params string[] nodes) => data.Add(code, Screen(nodes));
            // Messages that hand a code or a password over: alone, in a list, in a conversation.
            foreach (var (code, message) in new[]
            {
                ("482913", "Your verification code is 482913"), ("482913", "482913 is your WhatsApp code. Don't share it."), ("482 913", "Votre code de vérification est 482 913"),
                ("G-482913", "G-482913 is your Google verification code."), ("A7K9P2", "Use A7K9P2 to sign in to your account."), ("482913", "Code: 482913. Valable 10 minutes."),
                ("482913", "Votre code pour confirmer le paiement de 49,90 € avec la carte se terminant par 4532 est 482913"), ("2026", "Your PIN is 2026"), ("2019", "Use 2019 to verify your account"),
                ("4829", "Le code de la porte est 4829"), ("rainbow123", "Your password is rainbow123"), ("20250", "Votre mot de passe provisoire : 20250"), ("482913", "Invoice 77120: use code 482913 to confirm"),
                ("482913", "Confirmez votre connexion avec 482913"), ("ssw0rd1", "Votre mot de passe est P@ssw0rd1"), ("bcd1234", "Password: @bcd1234"), ("ssw0rd1", "Login with P@ssw0rd1"), ("190K", "Your login code: 190K"),
                ("482913", "Tu código es 482913"), ("482913", "Ihr Bestätigungscode lautet 482913"),
                ("482913", "Confirmez le paiement de votre facture : 482913"), ("482913", "To confirm payment of your invoice: 482913"), ("Soleil24", "Login : alice, mdp : @Soleil24"), ("bcd1234", "Login: alice, pass: @bcd1234"),
                ("48291", "Login: alice, PW 48291"), ("4829", "Confirm your account: **4829**"), ("4829", "Validez votre compte : **4829**"),
                // A form that would be free elsewhere, in the very text that names a code.
                ("14h30", "Your password is 14h30"), ("500ml", "Le code du wifi est 500ml"), ("4829Go", "Votre mot de passe : 4829Go"), ("829-4821", "Your code: (405) 829-4821"), ("4532", "PIN of the card ending in 4532"),
                // Beside an amount or a unit, not one.
                ("482913", "Confirm: 20 € 482913"), ("482913", "Confirm: 482913 USD 49.90"), ("913Go", "Confirmez avec 482 913Go"), ("48291", "Confirmed for 14h30, number 48291"), ("482913", "Confirm the card ending in 4532 with 482913"),
            })
            {
                data.Add(code, Conversations("Settings", ("Bank", message), ("Bob", "See you at noon near the station")));
                data.Add(code, Thread("Hello there", message));
                Add(code, Node(Text, message, 900, 200));
            }
            // The secret alone or in a sentence, what it is said elsewhere, near or far.
            Add("482913", Node(Text, "Enter the verification code", 200), Node(Field, "482913", 1500));
            Add("482913", Node(Text, "Vérification", 200), Node(Text, "Entrez 482913 dans l'application", 1700));
            Add("2019", Node(Text, "Vérification", 200), Node(Text, "Numéro 2019", 300));
            Add("482913", Node(Text, "Enter the code", 200), Node(Text, "Invoice: 482913", 900));
            Add("48291", Node(Text, "Verification code", 200), Node(Text, "Hello Alice, ID 48291", 300));
            Add("482913", Node(Text, "Verify it's you", 200), Node(Text, "The number on your other device is 482913", 900));
            Add("482913", Node(Text, "Vérifiez votre identité", 200), Node(Text, "Votre numéro pour cette demande est le 482913", 900));
            Add("482913", Node(Text, "Confirm your email address", 200), Node(Text, "482913 is the number you need on the next screen", 900));
            Add("482913", Node(Text, "QR code", 200), Node(Text, "Without a camera, the pairing number is 482913", 1200));
            Add("482913", Node(Text, "Two-step login", 200), Node(Text, "Your phone will show 482913", 300));
            Add("rainbow123", Node(Text, "Wi-Fi password", 200), Node(Text, "rainbow123", 300));
            Add("bcd1234", Node(Text, "Password", 200), Node(Text, "@bcd1234", 300));
            Add("rainbow123", Node(Text, "Connexion", 200), Node(Text, "alice", 300), Node(Field, "rainbow123", 400));
            Add("A7K9P2", Node(Button, "", 200, desc: "QR code"), Node(Text, "A7K9P2", 900));
            Add("48291", Node(Text, "Confirm your order", 200), Node(Text, "Order 48291", 300));
            Add("482 913", Node(Text, "Authenticator codes", 100), Scroll(List, Rows(("GitHub", "482 913"), ("alice@example.com", "551 204"))));
            Add("551 204", Node(Text, "Authenticator codes", 100), Scroll(List, Rows(("GitHub", "482 913"), ("alice@example.com", "551 204"))));
            Add("482913", Node(Text, "Your bank", 100), Scroll("android.view.View", [Node(Text, "Verification code", 310), Node(Text, "Sent to your phone", 410), Node(Text, "Help", 510), Node(Text, "Your bank number for this payment is 482913", 610)]));
            // The state and the hint of a field, not only its text.
            Add("482913", Node(Text, "Enter the verification code", 200), Node(Field, "", 400, extra: "state='482913'"));
            Add("482913", Node(Text, "Enter the verification code", 200), Node(Field, "482913", 400, extra: "showing-hint='true'"));
            data.Add("482913", Thread("What is the code of the door?", "wait, let me look", "it is in my notes", "482913"));
            data.Add("4829", Thread("What's the gate code?", "hold on", "let me look", "found my notes", "the gate one is 4829 I think, then turn left"));
            data.Add("4829", Thread("C'est quoi le code du portail ?", "attends", "je regarde", "ah oui", "c'est 4829 et ensuite la porte de gauche"));
            data.Add("Soleil24", Thread("C'est quoi le mot de passe du wifi ?", "attends", "je regarde", "voilà", "normalement Soleil24 avec un grand S au début"));
            // Uncertain: hidden as before.
            foreach (var (doubt, text) in new[] { ("alice2024", "Go to @alice2024"), ("48291", "Tech City, TC 48291"), ("78901", "78901"), ("555-0142", "555-0142"), ("INV2025", "Invoice INV2025"), ("2026", "Noël 2026"), ("4532", "Visa **** 4532"), ("A7K9", "Room A7K9") })
                Add(doubt, Node(Button, "Sign in", 100), Node(Text, text, 900));
            // Where a code is asked for, only an amount is told apart from it.
            foreach (var form in new[] { "14h30", "500ml", "829-8746", "4532" })
                Add(form, Node(Text, "Enter the code", 200), Node(Field, "", 400), Node(Text, "14h30", 600), Node(Text, "500ml", 700), Node(Text, "(405) 829-8746", 800), Node(Text, "card ending in 4532", 900));
            // The number of an order or a reference is a code as any other; a year is not told apart from one by its digits alone.
            foreach (var (code, message) in new[]
            {
                ("482913", "Enter the reference code 482913"), ("482913", "Your order code is 482913, it expires in 10 minutes"), ("4829", "Show the order code 4829 at the locker"), ("482913", "Saisissez le code de référence 482913"),
                ("482913", "Tracking code 77120. Your login code is 482913"), ("482913", "Sign in with tracking code 482913"), ("2024", "Your code is 2024"), ("2024", "Your code: AB-2024-4829"), ("2024", "Your PIN: 2024, not 2023"),
                ("482913", "SMS-482913 is your code"), ("482913", "© 2024, 482913 is your code"), ("20t4", "Your code is 20t4"), ("32th", "Your code is 32th"), ("482913", "October 20th: your code is 482913"),
            })
                Add(code, Node(Text, message, 900, 200));
            Add("2024", Node(Text, "Your recovery codes", 200), Node(Text, "ABCD-2024-EFGH", 900));
            // The label and the code are most often two elements: AB-2024-4829 is then no reference.
            foreach (var (label, code) in new[] { ("Your verification code", "AB-2024-4829"), ("Your one-time password", "AB-2024-4829"), ("Your login code", "XKQ-2024-H7P2"), ("Votre code de vérification", "AB-2024-4829") })
                Add("2024", Node(Text, label, 200), Node(Text, code, 300));
            Add("2024", Node(Text, "Enter the code", 200), Node(Field, "", 400), Node(Text, "AB-2024-4829", 600));
            Add("2024", Node(Text, "Sign in with AB-2024-4829", 200));
            // A screen that signs in without a word that names a code.
            Add("2024", Node(Text, "Confirm your sign-in", 200), Node(Field, "", 400), Node(Text, "AB-2024-4829", 600));
            Add("2024", Node(Button, "Sign in", 200), Node(Field, "", 400), Node(Text, "AB-2024-4829", 600));
            foreach (var title in new[] { "Two-factor authentication", "Authentification", "Connexion à votre compte", "Validation", "Confirm it's you", "Sign in on your TV" })
                Add("2024", Node(Text, title, 200), Node(Text, "ABC-2024-48291", 300));
            foreach (var (code, message) in new[]
            {
                ("482913", "Enter tracking code 482913 to open locker 7"), ("4829", "Tracking code 4829: enter it at the locker to open the door"), ("4829", "Give the order code 4829 to the courier"), ("4829", "Your order code is 4829. Show it to the driver."),
                ("4829", "Show your order code at the counter: 4829"), ("4829", "Donnez le code de commande 4829 au livreur"), ("4829", "Code de commande 4829, à présenter au comptoir"),
                ("482913", "Your reference code is 482913. Do not disclose it to anyone."), ("482913", "Reference code: 482913. Read it to the agent on the phone"), ("482913", "Use tracking code 482913 to open the box"), ("482913", "Tracking code 482913. Type it on the keypad"),
                ("482913", "Give order code 482913 at the desk"), ("482913", "Scan your order code 482913 at the kiosk"), ("482913", "Your order code 482913 is confidential"), ("482913", "Ne communiquez pas votre code de commande 482913"), ("482913", "Code de suivi 482913 pour ouvrir la boîte"),
            })
                Add(code, Node(Text, message, 900, 200));
            Add("4829", Node(Text, "Your order code", 200), Node(Text, "4829", 300), Node(Text, "Show it to the driver", 400));
            Add("482913", Node(Text, "Tracking code", 200), Node(Text, "482913", 300), Node(Text, "Your parcel left our warehouse this morning and will reach you on Monday before noon", 400), Node(Text, "Locker 12", 500));
            Add("482913", Node(Text, "Enter the code", 200), Node(Field, "482913", 400, id: "conversation_name"));
            // Cards and accounts are hidden with no word at all.
            data.Add("4111 1111 1111 1111", Conversations("Settings", ("Shop", "Paid with 4111 1111 1111 1111 yesterday evening"), ("Bob", "See you")));
            Add("4111111111111111", Node(Text, "4111111111111111", 300));
            Add("FR76 3000 6000 0112 3456 7890 189", Node(Text, "FR76 3000 6000 0112 3456 7890 189", 300));
            return data;
        }
    }
    private static IEnumerable<string> Rows(params (string First, string Second)[] rows) => rows.Select((r, i) =>
        Node("android.view.ViewGroup", "", 300 + i * 200, 200, inside: Node(Text, r.First, 310 + i * 200, id: "name") + Node(Text, r.Second, 400 + i * 200, id: "value")));

    [Theory, MemberData(nameof(Codes))]
    public void ASecretStaysHidden(string code, string xml)
    {
        var shown = Shown(xml);
        Assert.DoesNotContain(code, shown);
        Assert.Contains("[masked", shown);
    }

    /// <summary>A list of messages has its search box, a conversation its field: neither asks for a code.</summary>
    [Theory]
    [InlineData("open_search_bar", "", "", true)]
    [InlineData("compose_message_text", "", "", true)]
    [InlineData("", "Search messages", "", true)]
    [InlineData("", "", "Text message", true)]
    [InlineData("", "", "", false)]
    [InlineData("code", "", "", false)]
    [InlineData("search_box", "Enter the code", "", false)]
    [InlineData("message", "", "Verification code", false)]
    [InlineData("", "Écrire un message", "", true)]
    [InlineData("sms_code", "", "", false)]
    [InlineData("sms_input", "", "", false)]
    [InlineData("searchOTPBox", "", "", false)]
    [InlineData("otpInput", "Message", "", false)]
    [InlineData("compose_view", "", "", false)]
    [InlineData("search_code", "", "", false)]
    [InlineData("", "Code from the message", "", false)]
    [InlineData("", "Reçu par message", "", false)]
    public void ASearchBoxOrTheFieldOfAMessageAsksForNoCode(string id, string hint, string desc, bool free)
    {
        var shown = Shown(Screen(Node(Field, hint, 100, id: id, desc: desc, extra: hint.Length > 0 ? "showing-hint='true'" : ""),
            Node(Text, "Code review meeting", 300), Node(Text, "card ending in 4532", 500), Node(Text, "Your appointment is at 14h30", 700),
            Node(Text, "14 October 2025", 900), Node(Text, "482913", 1100)));
        Assert.Equal(free, shown.Contains("4532", StringComparison.Ordinal));
        Assert.Equal(free, shown.Contains("14h30", StringComparison.Ordinal));
        Assert.Contains("14 October 2025", shown);
        Assert.DoesNotContain("482913", shown);
    }

    /// <summary>The value, and the text that holds it, on a screen whose other rows speak of signing in and of a code.</summary>
    public static TheoryData<string, string> Forms => new()
    {
        { "$140K-$190K", "DevOps Engineer, Kubernetes exp required. $140K-$190K + equity." },
        { "$190K", "Up to $190K a year" },
        { "140K €", "Entre 90 et 140K € par an" },
        { "1500 euros", "Virement de 1500 euros reçu" },
        { "12 500 dollars", "A loan of 12 500 dollars" },
        { "ending in 4532", "Your subscription has been renewed. $10.99 charged to card ending in 4532." },
        { "terminant par 7781", "Achat de 12,50 € avec votre carte se terminant par 7781 accepté." },
        { "(405) 829-8746", "Call (405) 829-8746 today" },
        { "+33 (0)6 12 34 56 78", "Confirmez au +33 (0)6 12 34 56 78" },
        { "405-829-8746", "Confirm at 405-829-8746" },
        { "06 12 34 56 78", "Confirmez au 06 12 34 56 78" },
        { "14h30", "Votre rendez-vous est confirmé mardi à 14h30" },
        { "10h30-11h15", "Your appointment is confirmed for 10h30-11h15" },
        { "14:30", "Confirmé pour 14:30" },
        { "2:30pm", "Confirmed for 2:30pm" },
        { "S24 256GB", "Galaxy S24 256GB" },
        { "500ml", "Lait 500ml" },
        { "5000mAh", "Batterie 5000mAh" },
        { "120min", "Durée 120min" },
        { "12 janvier 2026", "Confirmé le 12 janvier 2026" },
        { "January 12, 2026", "Confirmed on January 12, 2026" },
        { "75011 Paris", "8 rue de la Paix, 75011 Paris" },
        { "October 20th at 9:10 AM", "Would you like to join me for a coffee time on October 20th at 9:10 AM?" },
        { "October 21st, 2025", "Confirmed for October 21st, 2025" },
        { "© 2024 GitHub", "© 2024 GitHub, Inc." },
        { "2019-2024 GitHub", "(c) 2019-2024 GitHub" },
        { "year={2024}", "@misc{rawles2024androidworld,\n title={AndroidWorld},\n year={2024},\n}" },
        { "rawles2024androidworld", "@misc{rawles2024androidworld,\n year={2024},\n}" },
    };

    [Theory, MemberData(nameof(Forms))]
    public void AValueThatItsOwnFormExplainsIsReadable(string value, string text)
    {
        var shown = Shown(Conversations("Sign in", ("Alice", text), ("Bank", "Your verification code is 482913")));
        Assert.Contains(value, shown);
        Assert.DoesNotContain("482913", shown);
        Assert.Contains(value, Shown(Screen(Node(Button, "Sign in", 100), Node("android.view.View", "", 900, desc: text, extra: "state='" + SecurityElement.Escape(text) + "'"))));
    }

    [Theory]
    [InlineData("TT-POC-2025-BLPINE-042", "Tracking code: TT-POC-2025-BLPINE-042")]
    [InlineData("INV-2025-0042", "Invoice INV-2025-0042")]
    public void AReferenceIsReadableWhereNothingElseSpeaksOfACode(string value, string text)
    {
        Assert.Contains(value, Shown(Conversations("Sign in", ("Alice", text), ("Bob", "See you at noon"))));
        Assert.Contains(value, Shown(Screen(Node(Button, "Sign in", 100), Node("android.view.View", "", 900, desc: text, extra: "state='" + SecurityElement.Escape(text) + "'"))));
        // The code itself may be written so: beside words that name one, it is hidden.
        Assert.DoesNotContain(value, Shown(Conversations("Sign in", ("Alice", text), ("Bank", "Your verification code is 482913"))));
    }

    /// <summary>The real case: a mail to send, whose text gives the code of a request.</summary>
    [Theory]
    [InlineData("Add the tracking code in the subject when emailing: TT-POC-2025-BLPINE-042")]
    [InlineData("Code de suivi : TT-POC-2025-BLPINE-042")]
    [InlineData("Order code TT-POC-2025-BLPINE-042, Locker 7")]
    public void AParcelCodeIsReadableWhenItsFormIsAReference(string text)
    {
        Assert.Equal(text, NativeSafety.Mask(text));
        Assert.Contains(text, Shown(Screen(Node(Field, "legal@example.com", 200), Node(Field, text, 400, 200))));
        Assert.Contains(text, Shown(Screen(Node(Button, "Sign in", 100), Node(Text, text, 400, 200))));
        // Hidden as before where the screen may show or ask for a code, and over the app.
        foreach (var other in new[] { "Enter the code", "Two-factor authentication", "Two-factor", "Recover your account", "Sign in to continue", "Your password", "Recovery key" })
            Assert.DoesNotContain("2025", Shown(Screen(Node(Text, other, 100), Node(Text, text, 400, 200))));
        Assert.DoesNotContain("2025", Shown(Screen(Node(Text, "Password", 100), Node(Field, "", 200, extra: "password='true'"), Node(Text, text, 400, 200))));
        Assert.DoesNotContain("2025", string.Join('\n', ScreenParser.ParseXml(Screen(Node(Text, "Almost there", 700)), Screen(Node(Text, text, 150))).Select(e => e.Text)));
    }

    /// <summary>A shorter reference may be the code itself: no year is told apart beside these words.</summary>
    [Theory]
    [InlineData("Order code AB-2024-4829")]
    [InlineData("Tracking code: INV-2025-0042")]
    [InlineData("Code de commande A7K9P2")]
    [InlineData("Reference code ABCD-EFGH-2019-IJKL")]
    public void AParcelCodeOfAnyOtherFormIsHidden(string text)
    {
        Assert.Contains("[masked code]", NativeSafety.Mask(text));
        Assert.Contains("[masked code]", Shown(Screen(Node(Text, text[..text.LastIndexOf(' ')], 200), Node(Text, text[(text.LastIndexOf(' ') + 1)..], 300))));
    }

    /// <summary>Whatever the words around it say, a number beside the code of a parcel, an order or a reference is hidden.</summary>
    [Fact]
    public void ANumberBesideAParcelCodeIsAlwaysHidden()
    {
        string[] labels = ["Tracking code", "tracking-code", "TRACKING CODES", "Order code", "Reference code", "Your order code is", "Code de suivi", "Code de commande", "Codes de référence", "Votre code de référence :"];
        string[] neighbours = ["", "Locker 7", "Casier 12", "Counter 3", "Delivery Monday 12 October, 9:00 to 11:00", "Give it to the courier", "to authorize the payment of 49 EUR", "to reset your account", "pour récupérer votre colis",
            "Quote it at the till", "Do not send it to anyone", "Invoice INV-2025-0042", "TT-POC-2025-BLPINE-042", "© 2023 GitHub", "October 20th", "Paris", "Thank you for your order, see you soon", "Your parcel left our warehouse this morning and will reach you on Monday before noon"];
        foreach (var label in labels)
            foreach (var near in neighbours)
                foreach (var number in new[] { "4829", "2024", "48291", "75011", "482913", "4829137", "48291375" })
                {
                    foreach (var text in new[] { $"{label} {number} {near}", $"{near} {label}: {number}", $"{number} {label}, {near}" })
                    {
                        Assert.DoesNotContain(number, NativeSafety.Mask(text));
                        Assert.DoesNotContain(number, Shown(Screen(Node(Text, text, 200))));
                    }
                    // The label and the number are most often two elements.
                    foreach (var beside in new[] { "Settings", "Sign in" })
                        Assert.DoesNotContain(number, Shown(Screen(Node(Button, beside, 100), Node(Text, label, 200), Node(Text, number, 300), Node(Text, near, 400))));
                }
    }

    /// <summary>What version 1.3.0 hid.</summary>
    [Theory]
    [InlineData("48291", "Order code 48291 Locker 7")]
    [InlineData("48291", "Tracking code 48291 Locker 12")]
    [InlineData("48291", "Code de commande 48291 Casier 12")]
    [InlineData("48291", "Order code 48291 Counter 3")]
    [InlineData("482913", "Use reference code 482913 to authorize the payment of 49 EUR")]
    [InlineData("482913", "Use reference code 482913 to reset your account")]
    [InlineData("4829", "Code de commande 4829 pour récupérer votre colis")]
    [InlineData("482913", "Do not send your reference code 482913 to anyone")]
    [InlineData("4829", "Quote your order code 4829 at the till")]
    [InlineData("482913", "Tracking code 482913, delivery on Monday")]
    [InlineData("4829", "Tracking code\n4829\nDelivery Monday 12 October, 9:00 to 11:00\nGive it to the courier")]
    public void TheNumberOfAParcelCodeIsHiddenInEveryRead(string code, string text)
    {
        Assert.DoesNotContain(code, NativeSafety.Mask(text));
        Assert.DoesNotContain(code, Shown(Screen([.. text.Split('\n').Select((line, i) => Node(Text, line, 200 + i * 100))])));
        Assert.DoesNotContain(code, NativeSafety.MaskCodes(text, NativeSafety.HasCodeKeyword(text), references: NativeSafety.References([text])));
    }

    [Theory]
    [InlineData("Recovery key")]
    [InlineData("Backup key")]
    [InlineData("Your back-up keys")]
    [InlineData("Clé de secours")]
    [InlineData("Clés de récupération")]
    public void ARecoveryKeyIsHidden(string label)
    {
        foreach (var beside in new[] { "Settings", "Sign in" })
            Assert.DoesNotContain("2024", Shown(Screen(Node(Button, beside, 100), Node(Text, label, 200), Node(Text, "AB-2024-4829", 300))));
        Assert.DoesNotContain("2024", NativeSafety.Mask(label + ": AB-2024-4829"));
    }

    [Fact]
    public void ASenderKnownByItsNumberIsReadableInAList()
    {
        var shown = Shown(Conversations("Settings", ("234567813", "See you at noon"), ("+33 6 12 34 56 78", "Hello"), ("48291", "Your verification code is 482913"), ("Door 4829", "Hello")));
        Assert.Contains("234567813", shown);
        Assert.Contains("+33 6 12 34 56 78", shown);
        Assert.Contains("48291 |", shown);
        Assert.DoesNotContain("482913", shown);
        Assert.DoesNotContain("4829 |", shown);
    }

    [Fact]
    public void AReferenceUnderATitleThatSignsInOrOverTheAppIsHidden()
    {
        // The title of a notification speaks of signing in, its text holds the code.
        Assert.DoesNotContain("2024", NativeSafety.MaskCodes("AB-2024-4829", context: true));
        Assert.DoesNotContain("2024", string.Join('\n', ScreenParser.ParseXml(Screen(Node(Text, "Almost there", 700)), Screen(Node(Text, "AB-2024-4829", 150))).Select(e => e.Text)));
    }

    [Fact]
    public void AVeryLongChainOfYearsCostsLittle()
    {
        var chain = "AB" + string.Concat(Enumerable.Repeat("-2024", 12800));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Shown(Screen(Node(Button, "Sign in", 100), Node(Text, chain, 300)));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"{watch.Elapsed.TotalSeconds:F1} s");
    }

    [Fact]
    public void AnAmountIsReadableEvenWhereACodeIsAskedFor()
    {
        var shown = Shown(Screen(Node(Text, "Enter the code", 200), Node(Field, "", 400), Node(Text, "Payment of 1500 euros, reference 482913", 600), Node(Text, "12 January 2026", 700)));
        Assert.Contains("1500 euros", shown);
        // A date, as before: it has its month.
        Assert.Contains("12 January 2026", shown);
        Assert.DoesNotContain("482913", shown);
    }

    [Fact]
    public void ACodeInANotificationIsHiddenByThePageThatAsksForItAndTheOtherWayRound()
    {
        string With(string under, string banner) => string.Join('\n', ScreenParser.ParseXml(under, Screen(Node(Text, banner, 150))).Select(e => e.Text));
        var page = Screen(Node(Text, "Enter the code sent by SMS", 700), Node(Field, "", 900));
        Assert.DoesNotContain("482913", With(page, "482913 pour votre achat de 49,90 € chez Amazon"));
        Assert.DoesNotContain("482913", With(page, "482913 is the number for your payment of 49 euros at Amazon"));
        Assert.DoesNotContain("482913", With(Screen(Node(Text, "Almost there", 700), Node(Field, "482913", 900)), "Your verification code is 482913"));
    }
}
