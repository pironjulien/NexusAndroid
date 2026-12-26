using System.Runtime.InteropServices;

namespace NexusAndroid.Tests.Engine;

/// <summary>Bank cards and IBANs as the README promises them (candidate scan, Luhn and mod 97 keys, country lengths, the
/// listed separators), lost when the engine went native: lowercase or dashed IBANs and dotted cards came out in full,
/// while a postcode or a calendar row was masked. Public test numbers only.</summary>
public sealed class AccountMaskingTests
{
    private const string Card = "[masked card]", Iban = "[masked IBAN]";

    [Theory]
    [InlineData("refund to FR76 3000 6000 0112 3456 7890 189 done", "refund to " + Iban + " done")]
    [InlineData("iban GB82WEST12345698765432", "iban " + Iban)]
    [InlineData("fr76 3000 6000 0112 3456 7890 189", Iban)]
    [InlineData("FR76-3000-6000-0112-3456-7890-189", Iban)]
    [InlineData("FR76 3000 6000 0112 3456 7890 189", Iban)]
    [InlineData("FR76 3000 6000 0112\n3456 7890 189", Iban)]
    [InlineData("IBAN FR7630006000011234567890189, merci", "IBAN " + Iban + ", merci")]
    [InlineData("DE89 3704 0044 0532 0130 00 TEST", Iban + " TEST")]
    [InlineData("FR76 3000 6000 0112 3456 7890 189 ET GB82 WEST 1234 5698 7654 32", Iban + " ET " + Iban)]
    [InlineData("Carte 4111 1111 1111 1111.", "Carte " + Card + ".")]
    [InlineData("Carte 4111-1111-1111-1111.", "Carte " + Card + ".")]
    [InlineData("Carte 4111.1111.1111.1111", "Carte " + Card)]
    [InlineData("Carte 4111 1111 1111 1111 10/26", "Carte " + Card + " 10/26")]
    [InlineData("Carte 4111 1111 1111 1111 123", "Carte " + Card + " 123")]
    [InlineData("n°4111111111111111", "n°" + Card)]
    [InlineData("Amex 3782 822463 10005", "Amex " + Card)]
    // Each issuer at its lengths: American Express, first JCB, Visa of 13, 16 and 19, both Mastercard ranges, Mir, JCB,
    // Diners, Discover, UnionPay, Maestro of 13, 16, 18 and 19. The keys are computed, no number is anybody's.
    [InlineData("378282246310005", Card)]
    [InlineData("343434343434343", Card)]
    [InlineData("213100000000001", Card)]
    [InlineData("180000000000002", Card)]
    [InlineData("4222 222 222 222", Card)]
    [InlineData("4000 0000 0000 0000 006", Card)]
    [InlineData("4000000000000000006", Card)]
    [InlineData("5555555555554444", Card)]
    [InlineData("2223003122003222", Card)]
    [InlineData("2200000000000004", Card)]
    [InlineData("3530111333300000", Card)]
    [InlineData("3056 930902 5904", Card)]
    [InlineData("6011111111111117", Card)]
    [InlineData("6200000000000005", Card)]
    [InlineData("6759649826438453", Card)]
    [InlineData("6304000000000000000", Card)]
    [InlineData("order 4111111111111111", "order " + Card)]
    [InlineData("5555 5555 5555 4444 puis FR76 3000 6000 0112 3456 7890 189", Card + " puis " + Iban)]
    public void CardsAndIbansAreMaskedInEveryWritingTheReadmeLists(string text, string expected) =>
        Assert.Equal(expected, NativeSafety.Mask(text, codes: false));

    [Theory]
    [InlineData("Livraison SW19 5AE WIMBLEDON LONDON demain")]  // a postcode is not an IBAN
    [InlineData("Vol AF12 PARIS NEW YORK CDG JFK 0830")]
    [InlineData("FR76 3000 6000 0112 3456 7890 188")]  // wrong mod 97 key
    [InlineData("20 21 22 23 24 25 26 27")]  // a calendar row
    [InlineData("SIRET 73282932000074")]
    [InlineData("EAN 4006381333931")]
    [InlineData("version 4111.1111111111111")]
    [InlineData("4111 1111 1111 1112")]  // wrong Luhn key
    [InlineData("1111 1111 1111 1111")]
    // A right Luhn key, but no card has this prefix at this length.
    [InlineData("订单编号：639281475036294")]
    [InlineData("Order 639281475036294 shipped")]
    [InlineData("Order 400000000000006")]
    [InlineData("Order 2900000000000007")]
    [InlineData("Order 41111111111111113")]
    [InlineData("ordinary text without any digit")]
    public void WhatOnlyLooksLikeAnAccountStaysReadable(string text) =>
        Assert.Equal(text, NativeSafety.Mask(text, codes: false));

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetShortPathNameW(string path, char[] buffer, uint size);

    /// <summary>The PC-side secret check reads names: the same folder under its 8.3 alias, or the same file under an NTFS
    /// stream name, must be refused as well.</summary>
    [Fact]
    public void ASecretFolderIsRefusedUnderItsShortNameToo()
    {
        var folder = Path.Join(TestPaths.Transfers, "alias-" + Guid.NewGuid().ToString("N"), "NexusSecure");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Join(folder, "key.txt"), "fixture");
        var buffer = new char[1024];
        var length = GetShortPathNameW(folder, buffer, (uint)buffer.Length);
        var alias = new string(buffer, 0, (int)length);
        Assert.Throws<InvalidOperationException>(() => NativeSafety.PcPath(Path.Join(folder, "key.txt"), true));
        if (length == 0 || !Path.GetFileName(alias).Contains('~'))
            Assert.Skip("This volume keeps no 8.3 names: nothing to alias.");
        var refused = Assert.Throws<InvalidOperationException>(() => NativeSafety.PcPath(Path.Join(alias, "key.txt"), true));
        Assert.Contains("Sensitive path refused", refused.Message);
    }

    [Theory]
    [InlineData(@"notes\.env::$DATA")]
    [InlineData(@".ssh::$INDEX_ALLOCATION\id_rsa")]
    [InlineData(@"report.pdf:hidden")]
    public void AnNtfsStreamNameIsRefused(string relative)
    {
        var path = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents", relative);
        var refused = Assert.Throws<InvalidOperationException>(() => NativeSafety.PcPath(path, true));
        Assert.Contains("Sensitive path refused", refused.Message);
    }
}
