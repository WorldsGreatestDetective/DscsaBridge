using System.Globalization;
using System.Reflection;
using DscsaBridge.Epcis;
using DscsaBridge.Reconciliation;
using DscsaBridge.X12;
using Microsoft.Data.Sqlite;

namespace DscsaBridge.Inventory;

/// <summary>Everything that arrived for one delivery, plus the result of reconciling it.</summary>
public sealed record ReceivedDelivery(
    Invoice Invoice,
    ShipNotice ShipNotice,
    EpcisShipment Epcis,
    ReconciliationReport Report,
    string Raw810,
    string Raw856,
    string RawEpcis,
    DateTimeOffset ReceivedAt);

/// <summary>What happened when a delivery was recorded.</summary>
public sealed record ReceiptResult(long ReceiptId, string Status, int AvailableUnits, int QuarantinedUnits, IReadOnlyList<string> DuplicateSerials);

/// <summary>One row of the on_hand view.</summary>
public sealed record OnHandRow(string? Ndc11, string? Description, string? LotNumber, string? ExpirationDate, string Status, long Units);

/// <summary>
/// A sample receiving and inventory store. It keeps the parsed documents, the reconciliation issues,
/// one row per serialized package (available or quarantined) and the raw documents for retention.
/// </summary>
public sealed class InventoryStore : IDisposable
{
    private readonly SqliteConnection _connection;

    public InventoryStore(string connectionString)
    {
        _connection = new SqliteConnection(connectionString);
        _connection.Open();
        Execute(LoadSchema());
    }

    /// <summary>Opens (and creates if needed) a database file.</summary>
    public static InventoryStore OpenFile(string path) => new($"Data Source={path}");

    /// <summary>An in-memory database that disappears when disposed; handy for tests.</summary>
    public static InventoryStore InMemory() => new("Data Source=:memory:");

    public ReceiptResult Record(ReceivedDelivery delivery)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        var report = delivery.Report;
        var receivedAt = delivery.ReceivedAt.ToString("O", CultureInfo.InvariantCulture);
        var status = report.HasErrors ? "needs_review" : "accepted";

        using var transaction = _connection.BeginTransaction();

        var receiptId = Convert.ToInt64(Scalar(transaction,
            """
            INSERT INTO receipt (purchase_order_number, invoice_number, shipment_id, received_at, status)
            VALUES ($po, $invoice, $shipment, $at, $status);
            SELECT last_insert_rowid();
            """,
            ("$po", delivery.Invoice.PurchaseOrderNumber),
            ("$invoice", delivery.Invoice.InvoiceNumber),
            ("$shipment", delivery.ShipNotice.ShipmentId),
            ("$at", receivedAt),
            ("$status", status)), CultureInfo.InvariantCulture);

        foreach (var product in report.Products)
        {
            NonQuery(transaction,
                """
                INSERT INTO product (ndc11, gtin, description) VALUES ($ndc, $gtin, $description)
                ON CONFLICT (ndc11) DO UPDATE SET
                    gtin = COALESCE(excluded.gtin, product.gtin),
                    description = COALESCE(product.description, excluded.description);
                """,
                ("$ndc", product.Ndc11), ("$gtin", product.Gtin), ("$description", product.Description));
        }

        foreach (var line in delivery.Invoice.Lines)
        {
            NonQuery(transaction,
                """
                INSERT INTO invoice_line (receipt_id, line_number, ndc11, quantity, unit_of_measure, unit_price)
                VALUES ($receipt, $line, $ndc, $quantity, $uom, $price);
                """,
                ("$receipt", receiptId), ("$line", line.LineNumber), ("$ndc", line.Ndc11),
                ("$quantity", line.Quantity), ("$uom", line.UnitOfMeasure), ("$price", line.UnitPrice));
        }

        foreach (var item in delivery.ShipNotice.Items)
        {
            NonQuery(transaction,
                """
                INSERT INTO shipment_line (receipt_id, ndc11, lot_number, expiration_date, quantity)
                VALUES ($receipt, $ndc, $lot, $expiration, $quantity);
                """,
                ("$receipt", receiptId), ("$ndc", item.Ndc11), ("$lot", item.LotNumber),
                ("$expiration", Date(item.ExpirationDate)), ("$quantity", item.Quantity));
        }

        var available = 0;
        var quarantined = 0;
        var duplicates = new List<string>();

        void AddPackage(EpcisItem item, string? ndc, bool quarantine)
        {
            var inserted = NonQuery(transaction,
                """
                INSERT OR IGNORE INTO serialized_item (gtin, serial_number, ndc11, lot_number, expiration_date, receipt_id, status)
                VALUES ($gtin, $serial, $ndc, $lot, $expiration, $receipt, $status);
                """,
                ("$gtin", item.Gtin), ("$serial", item.SerialNumber), ("$ndc", ndc), ("$lot", item.LotNumber),
                ("$expiration", Date(item.ExpirationDate)), ("$receipt", receiptId),
                ("$status", quarantine ? "quarantined" : "available"));

            if (inserted == 0)
            {
                duplicates.Add(item.Epc);
            }
            else if (quarantine)
            {
                quarantined++;
            }
            else
            {
                available++;
            }
        }

        foreach (var product in report.Products)
        {
            foreach (var item in product.SerializedItems)
            {
                AddPackage(item, product.Ndc11, product.RequiresQuarantine);
            }
        }

        foreach (var item in report.UnmatchedSerializedItems)
        {
            AddPackage(item, null, quarantine: true);
        }

        foreach (var issue in report.Issues)
        {
            AddIssue(transaction, receiptId, issue.Type.ToString(), issue.Severity.ToString(), issue.Ndc11, issue.Message);
        }

        foreach (var epc in duplicates)
        {
            AddIssue(transaction, receiptId, "DuplicateSerialNumber", nameof(IssueSeverity.Error), null,
                $"{epc} was already received in an earlier delivery. Investigate before dispensing (possible counterfeit or data error).");
        }

        if (duplicates.Count > 0 && status == "accepted")
        {
            status = "needs_review";
            NonQuery(transaction, "UPDATE receipt SET status = $status WHERE receipt_id = $receipt;",
                ("$status", status), ("$receipt", receiptId));
        }

        (string Type, string Content)[] documents =
        [
            ("X12-810", delivery.Raw810),
            ("X12-856", delivery.Raw856),
            ("EPCIS", delivery.RawEpcis),
        ];
        foreach (var (type, content) in documents)
        {
            NonQuery(transaction,
                """
                INSERT INTO transaction_document (receipt_id, document_type, content, received_at)
                VALUES ($receipt, $type, $content, $at);
                """,
                ("$receipt", receiptId), ("$type", type), ("$content", content), ("$at", receivedAt));
        }

        transaction.Commit();
        return new ReceiptResult(receiptId, status, available, quarantined, duplicates);
    }

    public IReadOnlyList<OnHandRow> OnHand()
    {
        using var command = _connection.CreateCommand();
        command.CommandText =
            """
            SELECT ndc11, description, lot_number, expiration_date, status, units
            FROM on_hand
            ORDER BY ndc11, lot_number, status;
            """;

        var rows = new List<OnHandRow>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new OnHandRow(
                reader.IsDBNull(0) ? null : reader.GetString(0),
                reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.GetString(4),
                reader.GetInt64(5)));
        }

        return rows;
    }

    public void Dispose() => _connection.Dispose();

    private void AddIssue(SqliteTransaction transaction, long receiptId, string type, string severity, string? ndc, string message) =>
        NonQuery(transaction,
            """
            INSERT INTO reconciliation_issue (receipt_id, issue_type, severity, ndc11, message)
            VALUES ($receipt, $type, $severity, $ndc, $message);
            """,
            ("$receipt", receiptId), ("$type", type), ("$severity", severity), ("$ndc", ndc), ("$message", message));

    private static string? Date(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string LoadSchema()
    {
        const string name = "DscsaBridge.Inventory.schema.sqlite.sql";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Embedded resource {name} is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private void Execute(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private SqliteCommand Command(SqliteTransaction transaction, string sql, (string Name, object? Value)[] parameters)
    {
        var command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }

    private int NonQuery(SqliteTransaction transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = Command(transaction, sql, parameters);
        return command.ExecuteNonQuery();
    }

    private object? Scalar(SqliteTransaction transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = Command(transaction, sql, parameters);
        return command.ExecuteScalar();
    }
}
