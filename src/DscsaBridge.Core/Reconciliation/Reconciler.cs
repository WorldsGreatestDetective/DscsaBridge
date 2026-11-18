using System.Globalization;
using DscsaBridge.Epcis;
using DscsaBridge.Gs1;
using DscsaBridge.X12;

namespace DscsaBridge.Reconciliation;

/// <summary>
/// Checks that the invoice (810), ship notice (856) and EPCIS data for one delivery agree, product by product.
/// This is the receiving check a pharmacy or health department does before stock goes on the shelf
/// and before the invoice is approved for payment.
/// </summary>
/// <remarks>
/// Quantities are compared in units of one serialized package (unit of measure EA), which is how
/// wholesalers bill and ship serialized prescription drugs.
/// </remarks>
public static class Reconciler
{
    public static ReconciliationReport Reconcile(Invoice invoice, ShipNotice shipNotice, EpcisShipment epcis)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(shipNotice);
        ArgumentNullException.ThrowIfNull(epcis);

        var issues = new List<ReconciliationIssue>();
        CheckPurchaseOrders(invoice, shipNotice, epcis, issues);
        CheckInvoiceTotal(invoice, issues);

        // Work out which NDC each serialized package is.
        var knownNdcs = invoice.Lines.Select(l => l.Ndc11)
            .Concat(shipNotice.Items.Select(i => i.Ndc11))
            .Where(n => n.Length > 0)
            .ToHashSet(StringComparer.Ordinal);

        var serializedByNdc = new Dictionary<string, List<EpcisItem>>(StringComparer.Ordinal);
        var unmatched = new List<EpcisItem>();
        foreach (var item in epcis.Items)
        {
            var ndc = ResolveNdc(item.Gtin, epcis, knownNdcs);
            if (ndc is null)
            {
                unmatched.Add(item);
                continue;
            }

            if (!serializedByNdc.TryGetValue(ndc, out var list))
            {
                list = [];
                serializedByNdc[ndc] = list;
            }

            list.Add(item);
        }

        foreach (var gtin in unmatched.Select(i => i.Gtin).Distinct(StringComparer.Ordinal))
        {
            var count = unmatched.Count(i => i.Gtin == gtin);
            issues.Add(new ReconciliationIssue(IssueType.UnknownSerializedProduct, IssueSeverity.Error, null,
                $"EPCIS lists {count} package(s) of GTIN {gtin}, which matches no NDC on the invoice or ship notice."));
        }

        // Every NDC seen anywhere, in the order a person would expect: invoice first.
        var ndcs = invoice.Lines.Select(l => l.Ndc11)
            .Concat(shipNotice.Items.Select(i => i.Ndc11))
            .Concat(serializedByNdc.Keys)
            .Where(n => n.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var products = new List<ProductReconciliation>();
        foreach (var ndc in ndcs)
        {
            var serialized = serializedByNdc.TryGetValue(ndc, out var found) ? found : new List<EpcisItem>();
            products.Add(ReconcileProduct(ndc, invoice, shipNotice, epcis, serialized, issues));
        }

        return new ReconciliationReport(
            invoice.InvoiceNumber,
            invoice.PurchaseOrderNumber,
            shipNotice.ShipmentId,
            products,
            unmatched,
            issues);
    }

    private static ProductReconciliation ReconcileProduct(
        string ndc,
        Invoice invoice,
        ShipNotice shipNotice,
        EpcisShipment epcis,
        List<EpcisItem> serialized,
        List<ReconciliationIssue> issues)
    {
        var invoiceLines = invoice.Lines.Where(l => l.Ndc11 == ndc).ToList();
        var shipItems = shipNotice.Items.Where(i => i.Ndc11 == ndc).ToList();
        var invoiced = invoiceLines.Sum(l => l.Quantity);
        var shipped = shipItems.Sum(i => i.Quantity);
        var label = Ndc.Format(ndc);
        var issuesBefore = issues.Count;

        void Add(IssueType type, IssueSeverity severity, string message) =>
            issues.Add(new ReconciliationIssue(type, severity, ndc, message));

        if (invoiceLines.Count > 0 && shipItems.Count == 0)
        {
            Add(IssueType.NotShipped, IssueSeverity.Error, $"{label}: billed {Qty(invoiced)} but not on the ship notice.");
        }
        else if (invoiceLines.Count == 0 && shipItems.Count > 0)
        {
            Add(IssueType.NotInvoiced, IssueSeverity.Warning, $"{label}: shipped {Qty(shipped)} but not billed on this invoice.");
        }
        else if (invoiced != shipped)
        {
            Add(IssueType.QuantityMismatch, IssueSeverity.Error,
                $"{label}: billed {Qty(invoiced)} but the ship notice shows {Qty(shipped)} shipped.");
        }

        // Compare serialized packages against what physically shipped (or what was billed, if no ship notice line).
        var expected = shipItems.Count > 0 ? shipped : invoiced;
        if (serialized.Count < expected)
        {
            Add(IssueType.MissingSerializedData, IssueSeverity.Error,
                $"{label}: {Qty(expected)} shipped but only {serialized.Count} have EPCIS serial data. Hold the rest; they cannot be dispensed until the supplier sends the data.");
        }
        else if (serialized.Count > expected)
        {
            Add(IssueType.ExtraSerializedData, IssueSeverity.Warning,
                $"{label}: EPCIS lists {serialized.Count} packages but only {Qty(expected)} shipped.");
        }

        var shipLots = shipItems.Select(i => i.LotNumber).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var epcisLots = serialized.Select(i => i.LotNumber).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (shipLots.Count > 0 && epcisLots.Count > 0 && !shipLots.SequenceEqual(epcisLots, StringComparer.Ordinal))
        {
            Add(IssueType.LotMismatch, IssueSeverity.Error,
                $"{label}: ship notice lot(s) {string.Join(", ", shipLots)} but EPCIS lot(s) {string.Join(", ", epcisLots)}.");
        }

        foreach (var lot in shipLots.Intersect(epcisLots, StringComparer.Ordinal))
        {
            var shipExpiry = shipItems.FirstOrDefault(i => i.LotNumber == lot && i.ExpirationDate is not null)?.ExpirationDate;
            var epcisExpiry = serialized.FirstOrDefault(i => i.LotNumber == lot && i.ExpirationDate is not null)?.ExpirationDate;
            if (shipExpiry is not null && epcisExpiry is not null && shipExpiry != epcisExpiry)
            {
                Add(IssueType.ExpirationMismatch, IssueSeverity.Warning,
                    $"{label}: lot {lot} expires {shipExpiry:yyyy-MM-dd} on the ship notice but {epcisExpiry:yyyy-MM-dd} in EPCIS.");
            }
        }

        var gtin = serialized.FirstOrDefault()?.Gtin;
        var description = invoiceLines.Select(l => l.Description).FirstOrDefault(d => d is not null)
            ?? shipItems.Select(i => i.Description).FirstOrDefault(d => d is not null)
            ?? (gtin is not null && epcis.Products.TryGetValue(gtin, out var product) ? product.Name : null);
        var quarantine = issues.Skip(issuesBefore).Any(i => i.Type.RequiresQuarantine());

        return new ProductReconciliation(ndc, gtin, description, invoiced, shipped, serialized.Count, shipLots, epcisLots, quarantine, serialized);
    }

    /// <summary>
    /// Finds the 11-digit NDC for a GTIN: from EPCIS master data when it gives an 11-digit NDC,
    /// otherwise from the 10-digit NDC inside the GTIN, matched against the NDCs on the invoice and ship notice.
    /// </summary>
    public static string? ResolveNdc(string gtin, EpcisShipment epcis, IReadOnlySet<string> knownNdcs)
    {
        epcis.Products.TryGetValue(gtin, out var product);
        if (product?.Ndc is { Length: 11 } fromMasterData)
        {
            return fromMasterData;
        }

        var ndc10 = product?.Ndc is { Length: 10 } tenDigit ? tenDigit : Ndc.Ndc10FromGtin(gtin);
        if (ndc10 is null)
        {
            return null;
        }

        var matches = Ndc.Ndc11Candidates(ndc10).Where(knownNdcs.Contains).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    private static void CheckPurchaseOrders(Invoice invoice, ShipNotice shipNotice, EpcisShipment epcis, List<ReconciliationIssue> issues)
    {
        var po = invoice.PurchaseOrderNumber;
        if (po.Length == 0)
        {
            return;
        }

        if (shipNotice.PurchaseOrderNumbers.Count > 0 && !shipNotice.PurchaseOrderNumbers.Contains(po))
        {
            issues.Add(new ReconciliationIssue(IssueType.PurchaseOrderMismatch, IssueSeverity.Error, null,
                $"Invoice is for PO {po} but the ship notice references {string.Join(", ", shipNotice.PurchaseOrderNumbers)}."));
        }

        if (epcis.PurchaseOrderNumbers.Count > 0 && !epcis.PurchaseOrderNumbers.Contains(po))
        {
            issues.Add(new ReconciliationIssue(IssueType.PurchaseOrderMismatch, IssueSeverity.Error, null,
                $"Invoice is for PO {po} but the EPCIS shipping event references {string.Join(", ", epcis.PurchaseOrderNumbers)}."));
        }
    }

    private static void CheckInvoiceTotal(Invoice invoice, List<ReconciliationIssue> issues)
    {
        if (invoice.StatedTotal is { } stated && stated != invoice.LinesTotal)
        {
            issues.Add(new ReconciliationIssue(IssueType.InvoiceTotalMismatch, IssueSeverity.Error, null,
                $"Invoice {invoice.InvoiceNumber} states a total of {Money(stated)} but its lines add up to {Money(invoice.LinesTotal)}."));
        }
    }

    private static string Qty(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}
