namespace Freight.Api.Shared;

/// <summary>Normalises Ethiopian mobile numbers (Ethio telecom 9xxxxxxxx, Safaricom 7xxxxxxxx) to E.164.</summary>
public static class PhoneNumber
{
    public static bool TryNormalize(string? input, out string e164)
    {
        e164 = "";
        if (string.IsNullOrWhiteSpace(input)) return false;

        var s = new string(input.Where(c => !char.IsWhiteSpace(c) && c is not '-' and not '(' and not ')' and not '.').ToArray());
        if (s.StartsWith("+251")) s = s[4..];
        else if (s.StartsWith("+")) return false;
        else if (s.StartsWith("251") && s.Length == 12) s = s[3..];
        else if (s.StartsWith('0')) s = s[1..];

        if (s.Length != 9 || !s.All(char.IsAsciiDigit) || (s[0] != '9' && s[0] != '7')) return false;
        e164 = "+251" + s;
        return true;
    }

    public static string NormalizeOrThrow(string? input) =>
        TryNormalize(input, out var e164)
            ? e164
            : throw new DomainException("phone_invalid", "Enter an Ethiopian mobile number, e.g. 0911 234 567.", StatusCodes.Status422UnprocessableEntity);
}
