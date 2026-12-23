using System.Numerics;
using System.Text;

namespace Bank.Domain;

/// <summary>Builds and checks account numbers in IBAN form.</summary>
public static class Iban
{
    public static string For(string country, string bank, long number)
    {
        string bban = bank.ToUpperInvariant() + number.ToString("D10", System.Globalization.CultureInfo.InvariantCulture);
        int check = 98 - Mod97(bban + country.ToUpperInvariant() + "00");
        return $"{country.ToUpperInvariant()}{check:D2}{bban}";
    }

    public static bool IsValid(string? iban)
    {
        if (string.IsNullOrWhiteSpace(iban))
        {
            return false;
        }

        string compact = iban.Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant();
        if (compact.Length < 15 || compact.Length > 34)
        {
            return false;
        }

        if (!compact.All(char.IsAsciiLetterOrDigit))
        {
            return false;
        }

        return Mod97(compact[4..] + compact[..4]) == 1;
    }

    private static int Mod97(string text)
    {
        var digits = new StringBuilder();
        foreach (char c in text)
        {
            digits.Append(char.IsLetter(c) ? (c - 'A' + 10).ToString(System.Globalization.CultureInfo.InvariantCulture) : c.ToString());
        }

        return (int)(BigInteger.Parse(digits.ToString(), System.Globalization.CultureInfo.InvariantCulture) % 97);
    }
}
