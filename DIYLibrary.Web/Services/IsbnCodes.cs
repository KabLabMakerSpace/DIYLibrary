namespace DIYLibrary.Web.Services;

/// <summary>
/// ISBN-10 and ISBN-13 comparison. Hyphens and spaces are ignored, and an ISBN-10
/// check digit of X matches in either case. A valid ISBN-10 and its ISBN-13
/// (978 prefix) are the same book.
/// </summary>
public static class IsbnCodes
{
    public static string Compact(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return "";
        }

        return new string(code
            .Where(character => character != '-' && !char.IsWhiteSpace(character))
            .Select(char.ToUpperInvariant)
            .ToArray());
    }

    public static bool IsValidIsbn10(string compact) =>
        compact.Length == 10
        && compact.Take(9).All(char.IsAsciiDigit)
        && (char.IsAsciiDigit(compact[9]) || compact[9] == 'X')
        && CheckDigit10(compact.AsSpan(0, 9)) == compact[9];

    public static bool IsValidIsbn13(string compact) =>
        compact.Length == 13
        && (compact.StartsWith("978", StringComparison.Ordinal) || compact.StartsWith("979", StringComparison.Ordinal))
        && compact.All(char.IsAsciiDigit)
        && CheckDigit13(compact.AsSpan(0, 12)) == compact[12];

    /// <summary>
    /// The compacted scan, plus the other ISBN form when the check digit is valid.
    /// An ordinary barcode is returned unchanged and is not treated as an ISBN.
    /// </summary>
    public static IReadOnlyList<string> EquivalentIsbns(string? code)
    {
        var compact = Compact(code);
        if (IsValidIsbn10(compact))
        {
            return [compact, ToIsbn13(compact)];
        }

        if (IsValidIsbn13(compact))
        {
            return compact.StartsWith("978", StringComparison.Ordinal) && TryToIsbn10(compact, out var isbn10)
                ? [compact, isbn10]
                : [compact];
        }

        return [];
    }

    public static string ToIsbn13(string isbn10)
    {
        var body = "978" + isbn10[..9];
        return body + CheckDigit13(body);
    }

    public static bool TryToIsbn10(string isbn13, out string isbn10)
    {
        isbn10 = "";
        if (!IsValidIsbn13(isbn13) || !isbn13.StartsWith("978", StringComparison.Ordinal))
        {
            return false;
        }

        var body = isbn13.Substring(3, 9);
        isbn10 = body + CheckDigit10(body);
        return true;
    }

    private static char CheckDigit10(ReadOnlySpan<char> nineDigits)
    {
        var sum = 0;
        for (var i = 0; i < 9; i++)
        {
            sum += (nineDigits[i] - '0') * (10 - i);
        }

        var check = (11 - (sum % 11)) % 11;
        return check == 10 ? 'X' : (char)('0' + check);
    }

    private static char CheckDigit13(ReadOnlySpan<char> twelveDigits)
    {
        var sum = 0;
        for (var i = 0; i < 12; i++)
        {
            sum += (twelveDigits[i] - '0') * (i % 2 == 0 ? 1 : 3);
        }

        var check = (10 - (sum % 10)) % 10;
        return (char)('0' + check);
    }
}
