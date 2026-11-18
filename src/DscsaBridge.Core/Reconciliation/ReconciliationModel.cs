using System.Text.Json.Serialization;
using DscsaBridge.Epcis;

namespace DscsaBridge.Reconciliation;

public enum IssueSeverity
{
    Warning,
    Error,
}

public enum IssueType
{
    /// <summary>The invoice, ship notice and EPCIS file do not reference the same purchase order.</summary>
    PurchaseOrderMismatch,

    /// <summary>The invoice's stated total (TDS) is not the sum of its lines.</summary>
    InvoiceTotalMismatch,

    /// <summary>A product was billed but does not appear on the ship notice.</summary>
    NotShipped,

    /// <summary>A product was shipped but not billed on this invoice.</summary>
    NotInvoiced,

    /// <summary>The billed quantity differs from the shipped quantity.</summary>
    QuantityMismatch,

    /// <summary>Fewer packages have EPCIS serial data than were shipped. DSCSA: do not dispense the rest.</summary>
    MissingSerializedData,

    /// <summary>EPCIS lists more packages than were shipped.</summary>
    ExtraSerializedData,

    /// <summary>The lots in EPCIS do not match the lots on the ship notice.</summary>
    LotMismatch,

    /// <summary>The same lot has a different expiration date in EPCIS and on the ship notice.</summary>
    ExpirationMismatch,

    /// <summary>EPCIS lists a GTIN that cannot be matched to any NDC on the invoice or ship notice.</summary>
    UnknownSerializedProduct,
}

public static class IssueTypeExtensions
{
    /// <summary>
    /// True for problems with the product's traceability data. Units affected by these are held in
    /// quarantine until the supplier corrects the data. Billing problems do not quarantine stock.
    /// </summary>
    public static bool RequiresQuarantine(this IssueType type) => type
        is IssueType.MissingSerializedData
        or IssueType.ExtraSerializedData
        or IssueType.LotMismatch
        or IssueType.ExpirationMismatch
        or IssueType.UnknownSerializedProduct;
}

public sealed record ReconciliationIssue(IssueType Type, IssueSeverity Severity, string? Ndc11, string Message);

/// <summary>How one product (one NDC) lines up across the three documents.</summary>
public sealed record ProductReconciliation(
    string Ndc11,
    string? Gtin,
    string? Description,
    decimal InvoicedQuantity,
    decimal ShippedQuantity,
    int SerializedCount,
    IReadOnlyList<string> ShipNoticeLots,
    IReadOnlyList<string> EpcisLots,
    bool RequiresQuarantine,
    [property: JsonIgnore] IReadOnlyList<EpcisItem> SerializedItems);

public sealed record ReconciliationReport(
    string? InvoiceNumber,
    string? PurchaseOrderNumber,
    string? ShipmentId,
    IReadOnlyList<ProductReconciliation> Products,
    [property: JsonIgnore] IReadOnlyList<EpcisItem> UnmatchedSerializedItems,
    IReadOnlyList<ReconciliationIssue> Issues)
{
    public bool HasErrors => Issues.Any(i => i.Severity == IssueSeverity.Error);

    public bool IsClean => Issues.Count == 0;
}
