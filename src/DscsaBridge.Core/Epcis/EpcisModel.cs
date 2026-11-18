namespace DscsaBridge.Epcis;

/// <summary>Thrown when an XML document cannot be read as an EPCIS shipment.</summary>
public sealed class EpcisFormatException(string message) : Exception(message);

/// <summary>One serialized package in a shipment.</summary>
/// <param name="Epc">The SGTIN EPC URI.</param>
/// <param name="Gtin">The 14-digit GTIN derived from the SGTIN.</param>
/// <param name="SerialNumber">The package serial number.</param>
/// <param name="LotNumber">The lot from the commissioning event's ILMD, if present.</param>
/// <param name="ExpirationDate">The expiration from the commissioning event's ILMD, if present.</param>
public sealed record EpcisItem(string Epc, string Gtin, string SerialNumber, string? LotNumber, DateOnly? ExpirationDate);

/// <summary>Product master data from the EPCIS header, keyed by GTIN.</summary>
/// <param name="Ndc">The NDC from additionalTradeItemIdentification, digits only.</param>
public sealed record EpcisProduct(
    string Gtin,
    string? Ndc,
    string? Name,
    string? Strength,
    string? DosageForm,
    string? NetContent,
    string? Manufacturer);

/// <summary>What an EPCIS shipping event says was shipped, with every case or tote expanded to its packages.</summary>
public sealed record EpcisShipment(
    DateTimeOffset? ShippedAt,
    IReadOnlyList<string> PurchaseOrderNumbers,
    IReadOnlyList<string> ShipmentNumbers,
    string? SourceGln,
    string? DestinationGln,
    IReadOnlyList<EpcisItem> Items,
    IReadOnlyDictionary<string, EpcisProduct> Products,
    IReadOnlyList<string> Warnings);
