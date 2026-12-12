using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace Wema.Onboarding.Domain.Customers;

public static partial class NigerianPhoneNumber
{
    private const string CountryCode = "+234";

    /// <summary>
    /// Tries to convert <paramref name="input"/> to E.164. Accepts local (0XXXXXXXXXX),
    /// international (234XXXXXXXXXX) and E.164 (+234XXXXXXXXXX) formats; spaces, dashes,
    /// dots and brackets are ignored.
    /// </summary>
    public static bool TryNormalize(string? input, [NotNullWhen(true)] out string? e164)
    {
        e164 = null;
        if (string.IsNullOrWhiteSpace(input) || input.Length > 32)
        {
            return false;
        }

        Span<char> buffer = stackalloc char[input.Length];
        var length = 0;
        foreach (var c in input)
        {
            if (char.IsAsciiDigit(c) || (c == '+' && length == 0))
            {
                buffer[length++] = c;
            }
            else if (c is not (' ' or '-' or '.' or '(' or ')'))
            {
                return false;
            }
        }

        ReadOnlySpan<char> digits = buffer[..length];
        scoped ReadOnlySpan<char> subscriber;
        if (digits.StartsWith("+234", StringComparison.Ordinal))
        {
            subscriber = digits[4..];
        }
        else if (digits.StartsWith("234", StringComparison.Ordinal) && digits.Length == 13)
        {
            subscriber = digits[3..];
        }
        else if (digits.StartsWith("0", StringComparison.Ordinal) && digits.Length == 11)
        {
            subscriber = digits[1..];
        }
        else
        {
            return false;
        }

        if (!SubscriberNumber().IsMatch(subscriber))
        {
            return false;
        }

        e164 = string.Concat(CountryCode, subscriber);
        return true;
    }

    public static string Mask(string e164) =>
        e164.Length < 10 ? "****" : string.Concat(e164.AsSpan(0, 7), "****", e164.AsSpan(e164.Length - 3));

    // Ten-digit mobile numbers allocated by the NCC begin with 70, 80, 81, 90 or 91.
    [GeneratedRegex(@"^(?:70|[89][01])\d{8}$", RegexOptions.CultureInvariant)]
    private static partial Regex SubscriberNumber();
}
