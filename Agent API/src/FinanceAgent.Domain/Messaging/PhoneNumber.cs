namespace FinanceAgent.Domain.Messaging;

/// <summary>
/// Turns a WhatsApp user id into the user's phone number, the only key used to ask the financial DB API for data.
/// </summary>
public static class PhoneNumber
{
    // E.164 allows at most 15 digits; anything under 8 cannot be a real international number.
    // Same rule the WhatsApp gateway uses to validate numbers.
    private const int MinDigits = 8;
    private const int MaxDigits = 15;

    /// <summary>
    /// Returns the international phone number as digits only (country code + area code + number, e.g.
    /// "5547999999999"), or null when <paramref name="userId"/> is not a phone number.
    /// </summary>
    /// <remarks>
    /// Accepted: "5547999999999", "+55 (47) 99999-9999", "5547999999999@s.whatsapp.net",
    /// "5547999999999:12@s.whatsapp.net" (device suffix).
    /// Rejected on purpose: WhatsApp LIDs ("123…@lid"), groups ("…@g.us") and any other text. A LID is also a
    /// long number, and treating it as a phone could fetch the financial data of a different person.
    /// </remarks>
    public static string? TryNormalize(string? userId)
    {
        if (string.IsNullOrWhiteSpace(userId)) return null;
        var value = userId.Trim();

        var at = value.IndexOf('@');
        if (at >= 0)
        {
            var server = value[(at + 1)..];
            if (!server.Equals("s.whatsapp.net", StringComparison.OrdinalIgnoreCase) &&
                !server.Equals("c.us", StringComparison.OrdinalIgnoreCase))
                return null;

            value = value[..at];
            var device = value.IndexOf(':');
            if (device >= 0) value = value[..device];
        }

        if (value.Any(c => !char.IsAsciiDigit(c) && c is not ('+' or ' ' or '-' or '(' or ')' or '.')))
            return null;

        var digits = new string(value.Where(char.IsAsciiDigit).ToArray());
        return digits.Length is >= MinDigits and <= MaxDigits && digits[0] != '0' ? digits : null;
    }
}
