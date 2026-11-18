namespace DscsaBridge.X12;

/// <summary>An invoice read from an X12 810 transaction set.</summary>
public sealed record Invoice(
    string InvoiceNumber,
    DateOnly? InvoiceDate,
    string PurchaseOrderNumber,
    Party? Seller,
    Party? ShipTo,
    IReadOnlyList<InvoiceLine> Lines,
    decimal? StatedTotal,
    string ControlNumber)
{
    /// <summary>The sum of quantity times unit price for every line.</summary>
    public decimal LinesTotal => Lines.Sum(line => line.ExtendedAmount);
}

/// <summary>One IT1 line of an 810 invoice.</summary>
/// <param name="Ndc11">The 11-digit NDC from the N4 (or ND) product ID, digits only.</param>
public sealed record InvoiceLine(
    string LineNumber,
    string Ndc11,
    decimal Quantity,
    string UnitOfMeasure,
    decimal UnitPrice,
    string? Description)
{
    public decimal ExtendedAmount => Math.Round(Quantity * UnitPrice, 2, MidpointRounding.AwayFromZero);
}

/// <summary>
/// Reads invoices from 810 transaction sets.
/// </summary>
/// <remarks>
/// Segments used: BIG (date, invoice number, PO number), N1 (parties), IT1 (lines), PID (descriptions)
/// and TDS (total, two implied decimals). Allowances and charges (SAC) are not modeled in this demo.
/// </remarks>
public static class Invoice810Reader
{
    private static readonly string[] SellerRoles = ["SE", "SU", "RE", "RI", "SF"];

    public static IReadOnlyList<Invoice> Read(X12Interchange interchange) =>
        interchange.Transactions.Where(t => t.TransactionSetId == "810").Select(t => Read(t)).ToList();

    public static Invoice Read(X12Transaction transaction)
    {
        if (transaction.TransactionSetId != "810")
        {
            throw new ArgumentException($"Expected an 810 transaction set but got {transaction.TransactionSetId}.", nameof(transaction));
        }

        var invoiceNumber = string.Empty;
        var purchaseOrder = string.Empty;
        DateOnly? invoiceDate = null;
        decimal? statedTotal = null;
        Party? seller = null;
        Party? shipTo = null;
        var lines = new List<InvoiceLine>();
        InvoiceLine? current = null;

        foreach (var segment in transaction.Segments)
        {
            switch (segment.Id)
            {
                case "BIG":
                    invoiceDate = X12Values.ParseDate(segment[1]);
                    invoiceNumber = segment[2];
                    purchaseOrder = segment[4];
                    break;

                case "N1":
                    var party = new Party(segment[1], segment[2], X12Values.NullIfEmpty(segment[3]), X12Values.NullIfEmpty(segment[4]));
                    if (segment[1] == "ST")
                    {
                        shipTo = party;
                    }
                    else if (SellerRoles.Contains(segment[1]))
                    {
                        seller ??= party;
                    }

                    break;

                case "IT1":
                    if (current is not null)
                    {
                        lines.Add(current);
                    }

                    current = new InvoiceLine(
                        LineNumber: segment[1],
                        Ndc11: X12Values.Ndc(segment, 6) ?? string.Empty,
                        Quantity: X12Values.ParseDecimal(segment[2], "IT102"),
                        UnitOfMeasure: segment[3],
                        UnitPrice: X12Values.ParseDecimal(segment[4], "IT104"),
                        Description: null);
                    break;

                case "PID":
                    if (current is not null && current.Description is null && segment[5].Length > 0)
                    {
                        current = current with { Description = segment[5] };
                    }

                    break;

                case "TDS":
                    statedTotal = X12Values.ParseImpliedDecimal(segment[1], 2, "TDS01");
                    break;
            }
        }

        if (current is not null)
        {
            lines.Add(current);
        }

        return new Invoice(invoiceNumber, invoiceDate, purchaseOrder, seller, shipTo, lines, statedTotal, transaction.ControlNumber);
    }
}
