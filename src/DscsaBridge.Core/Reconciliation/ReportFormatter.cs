using System.Globalization;
using System.Text;
using DscsaBridge.Gs1;

namespace DscsaBridge.Reconciliation;

/// <summary>Renders a reconciliation report as plain text for a terminal or a log.</summary>
public static class ReportFormatter
{
    public static string ToText(ReconciliationReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var text = new StringBuilder();
        text.AppendLine($"Invoice {report.InvoiceNumber}  |  PO {report.PurchaseOrderNumber}  |  Ship notice {report.ShipmentId}");
        text.AppendLine();

        string[] header = ["NDC", "Description", "Billed", "Shipped", "Serialized", "Lots (ASN / EPCIS)", "Status"];
        var rows = report.Products.Select(p => new[]
        {
            Ndc.Format(p.Ndc11),
            Truncate(p.Description ?? "", 28),
            Qty(p.InvoicedQuantity),
            Qty(p.ShippedQuantity),
            p.SerializedCount.ToString(CultureInfo.InvariantCulture),
            $"{Lots(p.ShipNoticeLots)} / {Lots(p.EpcisLots)}",
            p.RequiresQuarantine ? "QUARANTINE" : report.Issues.Any(i => i.Ndc11 == p.Ndc11) ? "REVIEW" : "OK",
        }).ToList();

        var widths = header.Select((h, col) => Math.Max(h.Length, rows.Count == 0 ? 0 : rows.Max(r => r[col].Length))).ToArray();
        void Row(string[] cells) => text.AppendLine(string.Join("  ", cells.Select((c, col) => c.PadRight(widths[col]))).TrimEnd());

        Row(header);
        Row(widths.Select(w => new string('-', w)).ToArray());
        foreach (var row in rows)
        {
            Row(row);
        }

        text.AppendLine();
        if (report.IsClean)
        {
            text.AppendLine("All three documents agree. Stock can be received and the invoice approved.");
            return text.ToString();
        }

        text.AppendLine($"{report.Issues.Count} issue(s):");
        foreach (var issue in report.Issues)
        {
            text.AppendLine($"  [{issue.Severity.ToString().ToUpperInvariant()}] {issue.Type}: {issue.Message}");
        }

        return text.ToString();
    }

    private static string Lots(IReadOnlyList<string> lots) => lots.Count == 0 ? "-" : string.Join(",", lots);

    private static string Qty(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..(length - 1)] + "…";
}
