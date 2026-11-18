using System.Globalization;
using DscsaBridge.Gs1;

namespace DscsaBridge.X12;

/// <summary>Converters for X12 data element types.</summary>
public static class X12Values
{
    /// <summary>Parses a DT element (CCYYMMDD or YYMMDD); returns null when empty or invalid.</summary>
    public static DateOnly? ParseDate(string value)
    {
        if (value.Length == 8
            && DateOnly.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var longDate))
        {
            return longDate;
        }

        if (value.Length == 6
            && DateOnly.TryParseExact(value, "yyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var shortDate))
        {
            return shortDate;
        }

        return null;
    }

    /// <summary>Parses an R (decimal) element. Empty means zero.</summary>
    public static decimal ParseDecimal(string value, string elementName)
    {
        if (value.Length == 0)
        {
            return 0m;
        }

        return decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var result)
            ? result
            : throw new X12FormatException($"{elementName} value '{value}' is not a number.");
    }

    /// <summary>
    /// Parses an Nn element, which has an implied decimal point: TDS01 "26250" with two implied decimals is 262.50.
    /// If the sender included an explicit decimal point anyway, it is honored.
    /// </summary>
    public static decimal ParseImpliedDecimal(string value, int impliedDecimals, string elementName)
    {
        var number = ParseDecimal(value, elementName);
        return value.Contains('.') ? number : number / (decimal)Math.Pow(10, impliedDecimals);
    }

    /// <summary>
    /// Finds a product ID in a segment that lists qualifier/value pairs, such as IT1 (pairs from IT106)
    /// or LIN (pairs from LIN02). Returns the value after the first matching qualifier.
    /// </summary>
    public static string? ProductId(X12Segment segment, int firstQualifierPosition, params string[] qualifiers)
    {
        for (var position = firstQualifierPosition; position < segment.ElementCount; position += 2)
        {
            if (qualifiers.Contains(segment[position]) && segment[position + 1].Length > 0)
            {
                return segment[position + 1];
            }
        }

        return null;
    }

    /// <summary>Finds an NDC (qualifier N4 or ND) and returns it as digits only.</summary>
    public static string? Ndc(X12Segment segment, int firstQualifierPosition) =>
        ProductId(segment, firstQualifierPosition, "N4", "ND") is { } ndc ? Gs1.Ndc.DigitsOnly(ndc) : null;

    internal static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;
}
