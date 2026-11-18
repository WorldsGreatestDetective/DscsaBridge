using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using DscsaBridge.Epcis;
using DscsaBridge.Gs1;
using DscsaBridge.Inventory;
using DscsaBridge.Reconciliation;
using DscsaBridge.X12;

namespace DscsaBridge.Cli;

/// <summary>The dscsa-bridge command-line tool. Kept separate from Program.cs so tests can call it.</summary>
public static class CommandLine
{
    public const int Success = 0;
    public const int UsageOrInputError = 1;
    public const int ReconciliationErrors = 2;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private const string Usage =
        """
        dscsa-bridge: reads pharmacy EDI and EPCIS files and checks that they agree.

        Commands:
          parse <file>
              Read an X12 file (810, 856 or 997) or an EPCIS XML file and print what it contains as JSON.

          reconcile --invoice <810 file> --asn <856 file> --epcis <EPCIS file> [--json]
              Check the invoice, ship notice and EPCIS data against each other.
              Exit code 0 = no errors, 2 = errors found.

          ack <X12 file> [--control <number>] [--out <file>]
              Write the 997 functional acknowledgment for a received X12 file.

          receive --invoice <file> --asn <file> --epcis <file> [--db <file>]
              Reconcile a delivery and record it in a SQLite inventory database (default: inventory.db),
              then print what is on hand. Packages with traceability problems are quarantined.

          transfer --epcis <received EPCIS file> --from-gln <GLN> --to-gln <GLN> --id <shipment number>
                   [--serials <s1,s2,...>] [--out <file>]
              Write an outbound EPCIS shipping document for packages you received, for example a
              transfer to another facility or a return. Without --serials, every package is included.

        Try it on the sample files:
          dscsa-bridge reconcile --invoice samples/clean/invoice-810.edi --asn samples/clean/ship-notice-856.edi --epcis samples/clean/shipment-epcis.xml
        """;

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        if (args.Length == 0 || args[0] is "help" or "--help" or "-h")
        {
            output.WriteLine(Usage);
            return args.Length == 0 ? UsageOrInputError : Success;
        }

        try
        {
            var options = new Arguments(args.Skip(1));
            return args[0] switch
            {
                "parse" => Parse(options, output),
                "reconcile" => Reconcile(options, output),
                "ack" => Acknowledge(options, output),
                "receive" => Receive(options, output),
                "transfer" => Transfer(options, output),
                _ => throw new UsageException($"Unknown command '{args[0]}'. Run with --help to see the commands."),
            };
        }
        catch (Exception ex) when (ex is UsageException or X12FormatException or EpcisFormatException
                                       or FileNotFoundException or FormatException or System.Xml.XmlException)
        {
            error.WriteLine($"error: {ex.Message}");
            return UsageOrInputError;
        }
    }

    private static int Parse(Arguments options, TextWriter output)
    {
        var path = options.Positional.FirstOrDefault() ?? throw new UsageException("parse needs a file path.");
        var text = ReadFile(path);

        if (text.TrimStart().StartsWith('<'))
        {
            output.WriteLine(JsonSerializer.Serialize(EpcisReader.Read(text), Json));
            return Success;
        }

        var interchange = X12Parser.Parse(text);
        var summary = new
        {
            interchange.SenderId,
            interchange.ReceiverId,
            interchange.ControlNumber,
            interchange.IsTest,
            interchange.IsValid,
            EnvelopeErrors = interchange.Errors.Select(e => e.Message),
            TransactionErrors = interchange.Transactions
                .SelectMany(t => t.Errors.Select(e => $"{t.TransactionSetId} {t.ControlNumber}: {e.Message}")),
            TransactionSets = interchange.Transactions.Select(t => t.TransactionSetId),
            Invoices = Invoice810Reader.Read(interchange),
            ShipNotices = ShipNotice856Reader.Read(interchange),
        };

        output.WriteLine(JsonSerializer.Serialize(summary, Json));
        return interchange.IsValid ? Success : UsageOrInputError;
    }

    private static int Reconcile(Arguments options, TextWriter output)
    {
        var delivery = LoadDelivery(options);
        if (options.Flag("json"))
        {
            output.WriteLine(JsonSerializer.Serialize(delivery.Report, Json));
        }
        else
        {
            output.Write(ReportFormatter.ToText(delivery.Report));
            WriteWarnings(delivery, output);
        }

        return delivery.Report.HasErrors ? ReconciliationErrors : Success;
    }

    private static int Acknowledge(Arguments options, TextWriter output)
    {
        var path = options.Positional.FirstOrDefault() ?? throw new UsageException("ack needs an X12 file path.");
        var interchange = X12Parser.Parse(ReadFile(path));
        var control = options.Optional("control") is { } value
            ? int.Parse(value, System.Globalization.CultureInfo.InvariantCulture)
            : 1;

        var ack = FunctionalAcknowledgment.Create997(interchange, control, DateTime.Now);
        if (options.Optional("out") is { } outPath)
        {
            File.WriteAllText(outPath, ack);
            output.WriteLine($"Wrote {outPath}");
        }
        else
        {
            output.Write(ack);
        }

        return Success;
    }

    private static int Receive(Arguments options, TextWriter output)
    {
        var delivery = LoadDelivery(options);
        var databasePath = options.Optional("db") ?? "inventory.db";

        using var store = InventoryStore.OpenFile(databasePath);
        var result = store.Record(delivery);

        output.Write(ReportFormatter.ToText(delivery.Report));
        WriteWarnings(delivery, output);
        output.WriteLine();
        output.WriteLine($"Recorded receipt {result.ReceiptId} in {databasePath} with status '{result.Status}': " +
                         $"{result.AvailableUnits} package(s) available, {result.QuarantinedUnits} quarantined.");
        foreach (var epc in result.DuplicateSerials)
        {
            output.WriteLine($"  DUPLICATE: {epc} was already received before. Investigate before dispensing.");
        }

        output.WriteLine();
        output.WriteLine("On hand:");
        foreach (var row in store.OnHand())
        {
            var ndc = row.Ndc11 is null ? "(unknown)" : Ndc.Format(row.Ndc11);
            output.WriteLine($"  {ndc,-14} lot {row.LotNumber ?? "-",-8} exp {row.ExpirationDate ?? "-",-10} {row.Status,-11} {row.Units,4}  {row.Description}");
        }

        return delivery.Report.HasErrors || result.DuplicateSerials.Count > 0 ? ReconciliationErrors : Success;
    }

    private static int Transfer(Arguments options, TextWriter output)
    {
        var path = options.Required("epcis");
        var receivedXml = ReadFile(path);
        var received = XDocument.Parse(receivedXml);
        var shipment = EpcisReader.Read(received);

        var items = shipment.Items;
        if (options.Optional("serials") is { } serialList)
        {
            var wanted = serialList.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.Ordinal);
            items = shipment.Items.Where(i => wanted.Contains(i.SerialNumber)).ToList();
            var missing = wanted.Except(items.Select(i => i.SerialNumber)).ToList();
            if (missing.Count > 0)
            {
                throw new UsageException($"These serial numbers are not in {path}: {string.Join(", ", missing)}.");
            }
        }

        var document = EpcisWriter.CreateShipment(new OutboundShipment(
            items,
            shipment.Products,
            received,
            options.Required("from-gln"),
            options.Required("to-gln"),
            options.Required("id"),
            DateTimeOffset.Now));

        if (options.Optional("out") is { } outPath)
        {
            document.Save(outPath);
            output.WriteLine($"Wrote {outPath} with {items.Count} package(s).");
        }
        else
        {
            output.WriteLine(document.Declaration);
            output.WriteLine(document.ToString());
        }

        return Success;
    }

    private static ReceivedDelivery LoadDelivery(Arguments options)
    {
        var raw810 = ReadFile(options.Required("invoice"));
        var raw856 = ReadFile(options.Required("asn"));
        var rawEpcis = ReadFile(options.Required("epcis"));

        var invoice = Single(Invoice810Reader.Read(X12Parser.Parse(raw810)), "810 invoice", options.Required("invoice"));
        var shipNotice = Single(ShipNotice856Reader.Read(X12Parser.Parse(raw856)), "856 ship notice", options.Required("asn"));
        var epcis = EpcisReader.Read(rawEpcis);
        var report = Reconciler.Reconcile(invoice, shipNotice, epcis);

        return new ReceivedDelivery(invoice, shipNotice, epcis, report, raw810, raw856, rawEpcis, DateTimeOffset.Now);
    }

    private static T Single<T>(IReadOnlyList<T> documents, string kind, string path) => documents.Count switch
    {
        1 => documents[0],
        0 => throw new UsageException($"{path} contains no {kind}."),
        _ => throw new UsageException($"{path} contains {documents.Count} of them; this demo reconciles one {kind} at a time."),
    };

    private static void WriteWarnings(ReceivedDelivery delivery, TextWriter output)
    {
        foreach (var warning in delivery.Epcis.Warnings)
        {
            output.WriteLine($"  [EPCIS] {warning}");
        }
    }

    private static string ReadFile(string path) =>
        File.Exists(path) ? File.ReadAllText(path) : throw new FileNotFoundException($"File not found: {path}");
}

internal sealed class UsageException(string message) : Exception(message);

/// <summary>Minimal argument parsing: <c>--name value</c> options, <c>--flag</c> switches and positional values.</summary>
internal sealed class Arguments
{
    private readonly Dictionary<string, string> _options = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _flags = new(StringComparer.OrdinalIgnoreCase);

    public Arguments(IEnumerable<string> args)
    {
        var list = args.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            var arg = list[i];
            if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                var name = arg[2..];
                if (i + 1 < list.Count && !list[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    _options[name] = list[++i];
                }
                else
                {
                    _flags.Add(name);
                }
            }
            else
            {
                Positional.Add(arg);
            }
        }
    }

    public List<string> Positional { get; } = [];

    public string Required(string name) =>
        _options.TryGetValue(name, out var value) ? value : throw new UsageException($"Missing required option --{name}.");

    public string? Optional(string name) => _options.GetValueOrDefault(name);

    public bool Flag(string name) => _flags.Contains(name) || _options.ContainsKey(name);
}
