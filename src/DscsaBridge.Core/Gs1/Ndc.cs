namespace DscsaBridge.Gs1;

/// <summary>
/// National Drug Code helpers.
/// </summary>
/// <remarks>
/// An NDC is 10 digits in one of three layouts: 4-4-2, 5-3-2 or 5-4-1. Billing systems and X12 use an
/// 11-digit 5-4-2 form made by padding one segment with a zero. A US drug GTIN carries the 10-digit NDC
/// without hyphens, so going from a GTIN to the 11-digit form needs to know which segment was padded.
/// <see cref="Ndc11Candidates"/> returns all three possibilities so a caller can match against known NDCs.
/// </remarks>
public static class Ndc
{
    /// <summary>Strips hyphens and spaces, e.g. 99999-0101-01 becomes 99999010101.</summary>
    public static string DigitsOnly(string ndc) => new(ndc.Where(char.IsAsciiDigit).ToArray());

    /// <summary>
    /// Returns the 10-digit NDC inside a US drug GTIN-14, or null when the GTIN is not NDC-based.
    /// The layout is: indicator digit, "03", the 10-digit NDC, check digit.
    /// </summary>
    public static string? Ndc10FromGtin(string gtin14)
    {
        if (gtin14.Length != 14 || !gtin14.All(char.IsAsciiDigit) || gtin14[1] != '0' || gtin14[2] != '3')
        {
            return null;
        }

        return gtin14.Substring(3, 10);
    }

    /// <summary>The three 11-digit forms a 10-digit NDC could correspond to (from 4-4-2, 5-3-2 and 5-4-1).</summary>
    public static IReadOnlyList<string> Ndc11Candidates(string ndc10)
    {
        if (ndc10.Length != 10 || !ndc10.All(char.IsAsciiDigit))
        {
            throw new FormatException($"'{ndc10}' is not a 10-digit NDC.");
        }

        return
        [
            "0" + ndc10,                        // 4-4-2: pad the labeler
            ndc10[..5] + "0" + ndc10[5..],      // 5-3-2: pad the product code
            ndc10[..9] + "0" + ndc10[9..],      // 5-4-1: pad the package code
        ];
    }

    /// <summary>Formats an 11-digit NDC as 5-4-2 with hyphens; other values are returned unchanged.</summary>
    public static string Format(string ndc11) =>
        ndc11.Length == 11 && ndc11.All(char.IsAsciiDigit)
            ? $"{ndc11[..5]}-{ndc11[5..9]}-{ndc11[9..]}"
            : ndc11;
}
