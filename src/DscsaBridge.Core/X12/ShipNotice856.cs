namespace DscsaBridge.X12;

/// <summary>An advance ship notice read from an X12 856 transaction set.</summary>
public sealed record ShipNotice(
    string ShipmentId,
    DateOnly? ShipDate,
    IReadOnlyList<string> PurchaseOrderNumbers,
    Party? ShipFrom,
    Party? ShipTo,
    IReadOnlyList<ShipNoticeItem> Items,
    string ControlNumber);

/// <summary>One item level of the ship notice: a product, its lot and how many units shipped.</summary>
public sealed record ShipNoticeItem(
    string PurchaseOrderNumber,
    string Ndc11,
    string? LotNumber,
    DateOnly? ExpirationDate,
    decimal Quantity,
    string UnitOfMeasure,
    string? Description,
    IReadOnlyList<string> SerialNumbers);

/// <summary>
/// Reads ship notices from 856 transaction sets.
/// </summary>
/// <remarks>
/// The 856 is a hierarchy of HL levels: S (shipment), O (order), P (pack) and I (item).
/// Segments used: BSN (shipment ID and date), DTM 011 (ship date) and 036 (expiration), N1 (parties),
/// PRF (PO number), LIN (NDC with N4/ND and lot with LT), SN1 (quantity), REF LT (lot) and SE (serial number), PID.
/// </remarks>
public static class ShipNotice856Reader
{
    public static IReadOnlyList<ShipNotice> Read(X12Interchange interchange) =>
        interchange.Transactions.Where(t => t.TransactionSetId == "856").Select(t => Read(t)).ToList();

    public static ShipNotice Read(X12Transaction transaction)
    {
        if (transaction.TransactionSetId != "856")
        {
            throw new ArgumentException($"Expected an 856 transaction set but got {transaction.TransactionSetId}.", nameof(transaction));
        }

        var shipmentId = string.Empty;
        DateOnly? shipDate = null;
        Party? shipFrom = null;
        Party? shipTo = null;
        var purchaseOrders = new List<string>();
        var items = new List<ShipNoticeItem>();
        var currentPurchaseOrder = string.Empty;
        ItemBuilder? item = null;

        void Flush()
        {
            if (item is not null)
            {
                items.Add(item.Build());
                item = null;
            }
        }

        foreach (var segment in transaction.Segments)
        {
            switch (segment.Id)
            {
                case "BSN":
                    shipmentId = segment[2];
                    shipDate ??= X12Values.ParseDate(segment[3]);
                    break;

                case "HL":
                    Flush();
                    break;

                case "PRF":
                    currentPurchaseOrder = segment[1];
                    if (currentPurchaseOrder.Length > 0 && !purchaseOrders.Contains(currentPurchaseOrder))
                    {
                        purchaseOrders.Add(currentPurchaseOrder);
                    }

                    break;

                case "N1":
                    var party = new Party(segment[1], segment[2], X12Values.NullIfEmpty(segment[3]), X12Values.NullIfEmpty(segment[4]));
                    if (segment[1] == "ST")
                    {
                        shipTo = party;
                    }
                    else if (segment[1] == "SF")
                    {
                        shipFrom = party;
                    }

                    break;

                case "LIN":
                    Flush(); // each LIN starts a new item, even if one HL holds several
                    item = new ItemBuilder
                    {
                        PurchaseOrderNumber = currentPurchaseOrder,
                        Ndc11 = X12Values.Ndc(segment, 2) ?? string.Empty,
                        LotNumber = X12Values.ProductId(segment, 2, "LT"),
                    };
                    break;

                case "SN1" when item is not null:
                    item.Quantity = X12Values.ParseDecimal(segment[2], "SN102");
                    item.UnitOfMeasure = segment[3];
                    break;

                case "DTM":
                    var date = X12Values.ParseDate(segment[2]);
                    if (segment[1] == "036" && item is not null)
                    {
                        item.ExpirationDate = date;
                    }
                    else if (segment[1] == "011")
                    {
                        shipDate = date;
                    }

                    break;

                case "REF" when item is not null:
                    if (segment[1] == "LT")
                    {
                        item.LotNumber ??= X12Values.NullIfEmpty(segment[2]);
                    }
                    else if (segment[1] == "SE" && segment[2].Length > 0)
                    {
                        item.SerialNumbers.Add(segment[2]);
                    }

                    break;

                case "PID" when item is not null:
                    item.Description ??= X12Values.NullIfEmpty(segment[5]);
                    break;
            }
        }

        Flush();
        return new ShipNotice(shipmentId, shipDate, purchaseOrders, shipFrom, shipTo, items, transaction.ControlNumber);
    }

    private sealed class ItemBuilder
    {
        public string PurchaseOrderNumber { get; init; } = string.Empty;

        public string Ndc11 { get; init; } = string.Empty;

        public string? LotNumber { get; set; }

        public DateOnly? ExpirationDate { get; set; }

        public decimal Quantity { get; set; }

        public string UnitOfMeasure { get; set; } = string.Empty;

        public string? Description { get; set; }

        public List<string> SerialNumbers { get; } = [];

        public ShipNoticeItem Build() =>
            new(PurchaseOrderNumber, Ndc11, LotNumber, ExpirationDate, Quantity, UnitOfMeasure, Description, SerialNumbers);
    }
}
