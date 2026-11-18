using System.Diagnostics.CodeAnalysis;

namespace DscsaBridge.Gs1;

/// <summary>
/// A serialized GTIN in EPC URI form, e.g. <c>urn:epc:id:sgtin:0399999.010101.A10001</c>.
/// This is how EPCIS identifies each individual package of a drug.
/// </summary>
/// <param name="CompanyPrefix">The GS1 company prefix part of the URI.</param>
/// <param name="IndicatorAndItemReference">The indicator digit followed by the item reference.</param>
/// <param name="SerialNumber">The package serial number.</param>
public sealed record Sgtin(string CompanyPrefix, string IndicatorAndItemReference, string SerialNumber)
{
    public const string UriPrefix = "urn:epc:id:sgtin:";

    /// <summary>The 14-digit GTIN, including its check digit.</summary>
    public string Gtin
    {
        get
        {
            var body = IndicatorAndItemReference[0] + CompanyPrefix + IndicatorAndItemReference[1..];
            return body + Gs1Codes.CheckDigit(body);
        }
    }

    public string ToUri() => $"{UriPrefix}{CompanyPrefix}.{IndicatorAndItemReference}.{Uri.EscapeDataString(SerialNumber)}";

    public override string ToString() => ToUri();

    public static bool TryParse(string? uri, [NotNullWhen(true)] out Sgtin? sgtin)
    {
        sgtin = null;
        if (uri is null || !uri.StartsWith(UriPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var parts = uri[UriPrefix.Length..].Split('.', 3);
        if (parts.Length != 3)
        {
            return false;
        }

        var (prefix, itemReference, serial) = (parts[0], parts[1], parts[2]);
        if (itemReference.Length == 0
            || serial.Length == 0
            || prefix.Length + itemReference.Length != 13
            || !(prefix + itemReference).All(char.IsAsciiDigit))
        {
            return false;
        }

        sgtin = new Sgtin(prefix, itemReference, Uri.UnescapeDataString(serial));
        return true;
    }

    public static Sgtin Parse(string uri) =>
        TryParse(uri, out var sgtin) ? sgtin : throw new FormatException($"'{uri}' is not an SGTIN EPC URI.");
}
