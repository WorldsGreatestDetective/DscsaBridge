namespace DscsaBridge.Gs1;

/// <summary>Check-digit and identifier helpers for GS1 keys (GTIN, GLN, SSCC).</summary>
public static class Gs1Codes
{
    /// <summary>Computes the GS1 mod-10 check digit for a string of digits that excludes the check digit.</summary>
    public static int CheckDigit(string digitsWithoutCheck)
    {
        ArgumentNullException.ThrowIfNull(digitsWithoutCheck);
        if (digitsWithoutCheck.Length == 0 || !digitsWithoutCheck.All(char.IsAsciiDigit))
        {
            throw new FormatException($"'{digitsWithoutCheck}' is not a string of digits.");
        }

        var sum = 0;
        var weightThree = true; // the digit next to the check digit is weighted 3
        for (var i = digitsWithoutCheck.Length - 1; i >= 0; i--)
        {
            var digit = digitsWithoutCheck[i] - '0';
            sum += weightThree ? digit * 3 : digit;
            weightThree = !weightThree;
        }

        return (10 - sum % 10) % 10;
    }

    /// <summary>True when <paramref name="value"/> is all digits and its last digit is the correct check digit.</summary>
    public static bool HasValidCheckDigit(string value) =>
        value.Length >= 2
        && value.All(char.IsAsciiDigit)
        && CheckDigit(value[..^1]) == value[^1] - '0';

    /// <summary>Converts a 13-digit GLN to an SGLN EPC URI, e.g. urn:epc:id:sgln:0614141.00000.0.</summary>
    /// <param name="gln">The 13-digit GLN.</param>
    /// <param name="companyPrefixLength">Length of the GS1 company prefix inside the GLN (6 to 12).</param>
    public static string GlnToSgln(string gln, int companyPrefixLength = 7)
    {
        if (gln.Length != 13 || !HasValidCheckDigit(gln))
        {
            throw new FormatException($"'{gln}' is not a valid 13-digit GLN.");
        }

        if (companyPrefixLength is < 6 or > 12)
        {
            throw new ArgumentOutOfRangeException(nameof(companyPrefixLength), "A GS1 company prefix is 6 to 12 digits.");
        }

        return $"urn:epc:id:sgln:{gln[..companyPrefixLength]}.{gln[companyPrefixLength..12]}.0";
    }

    /// <summary>Converts an SGLN EPC URI back to a 13-digit GLN, or returns null if it is not an SGLN.</summary>
    public static string? SglnToGln(string? sgln)
    {
        const string prefix = "urn:epc:id:sgln:";
        if (sgln is null || !sgln.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var parts = sgln[prefix.Length..].Split('.');
        if (parts.Length < 2)
        {
            return null;
        }

        var body = parts[0] + parts[1];
        return body.Length == 12 && body.All(char.IsAsciiDigit) ? body + CheckDigit(body) : null;
    }
}
