using DscsaBridge.Epcis;
using DscsaBridge.X12;

namespace DscsaBridge.Tests;

/// <summary>Loads the files in the repository's samples folder (copied next to the test assembly).</summary>
internal static class Samples
{
    public const string Clean = "clean";
    public const string Discrepancies = "discrepancies";

    // Facts about the made-up products in the samples (see samples/README.md).
    public const string AmoxicillinNdc = "99999010101";
    public const string LisinoprilNdc = "99999020209";
    public const string OndansetronNdc = "09998030330";
    public const string AmoxicillinGtin = "00399999101011";
    public const string OndansetronGtin = "00399980303301";
    public const string WholesalerGln = "0614141000005";
    public const string PharmacyGln = "0614141000029";

    public static string Path(string set, string file) =>
        System.IO.Path.Combine(AppContext.BaseDirectory, "samples", set, file);

    public static string Text(string set, string file) => File.ReadAllText(Path(set, file));

    public static string InvoiceText(string set) => Text(set, "invoice-810.edi");

    public static string ShipNoticeText(string set) => Text(set, "ship-notice-856.edi");

    public static string EpcisText(string set) => Text(set, "shipment-epcis.xml");

    public static Invoice Invoice(string set) => Invoice810Reader.Read(X12Parser.Parse(InvoiceText(set))).Single();

    public static ShipNotice ShipNotice(string set) => ShipNotice856Reader.Read(X12Parser.Parse(ShipNoticeText(set))).Single();

    public static EpcisShipment Epcis(string set) => EpcisReader.Read(EpcisText(set));
}
