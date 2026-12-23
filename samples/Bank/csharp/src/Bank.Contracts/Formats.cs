using System.Text.RegularExpressions;

namespace Bank.Contracts;

/// <summary>The text formats clients may send, checked before a request reaches the application.</summary>
public static partial class Formats
{
    /// <summary>An invoice reference such as "INV-2026-000123".</summary>
    public static bool IsInvoiceReference(string text) => InvoiceReference().IsMatch(text);

    /// <summary>Two capitals, two check digits and 11 to 30 capitals or digits; spaces are allowed between groups of four.</summary>
    public static bool LooksLikeIban(string text) => IbanShape().IsMatch(text.Replace(" ", "", StringComparison.Ordinal));

    /// <summary>Hides all but the last four digits of every long number in a text.</summary>
    public static string MaskNumbers(string text) => LongNumber().Replace(text, m => new string('*', m.Length - 4) + m.Value[^4..]);

    [GeneratedRegex(@"^INV-20\d{2}-\d{6}\z", RegexOptions.CultureInvariant)]
    private static partial Regex InvoiceReference();

    [GeneratedRegex(@"^[A-Z]{2}\d{2}[A-Z0-9]{11,30}\z", RegexOptions.CultureInvariant)]
    private static partial Regex IbanShape();

    [GeneratedRegex(@"\d{8,}", RegexOptions.CultureInvariant)]
    private static partial Regex LongNumber();
}
