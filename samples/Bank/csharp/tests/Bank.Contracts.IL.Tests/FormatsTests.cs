using Bank.Contracts;

namespace Bank.Contracts.IL.Tests;

/// <summary>The generated regexes, at the edges of what they accept.</summary>
public sealed class FormatsTests
{
    [Theory]
    [InlineData("INV-2026-000123", true)]
    [InlineData("INV-2099-999999", true)]
    [InlineData("INV-1999-000123", false)]
    [InlineData("INV-2026-00123", false)]
    [InlineData("INV-2026-0001234", false)]
    [InlineData("INV-202A-000123", false)]
    [InlineData("INV-2026-00012x", false)]
    [InlineData("INV_2026-000123", false)]
    [InlineData("INV-2026_000123", false)]
    [InlineData("xINV-2026-000123", false)]
    [InlineData("INV-2026-000123\n", false)]
    [InlineData("", false)]
    public void Invoice_references(string text, bool expected) => Assert.Equal(expected, Formats.IsInvoiceReference(text));

    [Theory]
    [InlineData("NL91 ABNA 0417 1643 00", true)]
    [InlineData("NL91ABNA0417164300", true)]
    [InlineData("AZ0912345678901", true)]
    [InlineData("AZ091234567890", false)]
    [InlineData("MT84MALT011000012345MTLCAST001SABC", true)]
    [InlineData("MT84MALT011000012345MTLCAST001SABCD", false)]
    [InlineData("nl91ABNA0417164300", false)]
    [InlineData("N191ABNA0417164300", false)]
    [InlineData("NLX1ABNA0417164300", false)]
    [InlineData("NL91abna0417164300", false)]
    [InlineData("NL91ABNA04171643-0", false)]
    [InlineData("", false)]
    public void Iban_shapes(string text, bool expected) => Assert.Equal(expected, Formats.LooksLikeIban(text));

    [Theory]
    [InlineData("card 12345678", "card ****5678")]
    [InlineData("1234567", "1234567")]
    [InlineData("1234567890 and 00000001x", "******7890 and ****0001x")]
    [InlineData("rent", "rent")]
    [InlineData("", "")]
    public void Long_numbers_are_masked(string text, string expected) => Assert.Equal(expected, Formats.MaskNumbers(text));
}
