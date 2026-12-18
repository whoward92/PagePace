namespace LastPageBy.Core.Books;

/// <summary>Reads ISBNs however they are written, and checks their final digit.</summary>
public static class Isbn
{
    /// <summary>The 13-digit form, or null when this is not a valid ISBN. Accepts the older 10-digit form.</summary>
    public static string? ToIsbn13(string? text)
    {
        var digits = Strip(text);
        return digits.Length switch
        {
            13 when IsBookPrefix(digits) && IsAllDigits(digits) && CheckDigit13(digits) == digits[12] => digits,
            10 when IsValid10(digits) => "978" + digits[..9] + CheckDigit13("978" + digits[..9]),
            _ => null,
        };
    }

    /// <summary>True for something clearly meant as an ISBN, right or wrong, rather than a title like "1984".</summary>
    public static bool LooksLikeIsbn(string? text)
    {
        var digits = Strip(text);
        return (digits.Length == 13 && IsAllDigits(digits)) ||
               (digits.Length == 10 && IsAllDigits(digits[..9]) && (char.IsAsciiDigit(digits[9]) || digits[9] == 'X'));
    }

    private static string Strip(string? text) =>
        string.Concat((text ?? string.Empty).Where(c => c != '-' && !char.IsWhiteSpace(c))).ToUpperInvariant();

    private static bool IsAllDigits(string text) => text.All(char.IsAsciiDigit);

    // Shop barcodes have 13 digits too. Only these prefixes are books.
    private static bool IsBookPrefix(string digits) =>
        digits.StartsWith("978", StringComparison.Ordinal) || digits.StartsWith("979", StringComparison.Ordinal);

    private static bool IsValid10(string digits)
    {
        if (!LooksLikeIsbn(digits))
            return false;

        var sum = 0;
        for (var i = 0; i < 10; i++)
            sum += (10 - i) * (digits[i] == 'X' ? 10 : digits[i] - '0');
        return sum % 11 == 0;
    }

    private static char CheckDigit13(string digits)
    {
        var sum = 0;
        for (var i = 0; i < 12; i++)
            sum += (digits[i] - '0') * (i % 2 == 0 ? 1 : 3);
        return (char)('0' + (10 - sum % 10) % 10);
    }
}
