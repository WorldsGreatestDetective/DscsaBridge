using System.Xml.Linq;
using DscsaBridge.Epcis;

namespace DscsaBridge.Tests;

public class EpcisTests
{
    [Fact]
    public void Shipping_event_is_expanded_through_the_case_to_every_package()
    {
        var shipment = Samples.Epcis(Samples.Clean);

        // The shipping event lists one case (SSCC); the aggregation event says what is in it.
        Assert.Equal(9, shipment.Items.Count);
        Assert.Empty(shipment.Warnings);
    }

    [Fact]
    public void Lot_and_expiration_come_from_the_commissioning_events()
    {
        var shipment = Samples.Epcis(Samples.Clean);

        var amoxicillin = shipment.Items.Where(i => i.Gtin == Samples.AmoxicillinGtin).ToList();
        Assert.Equal(3, amoxicillin.Count);
        Assert.All(amoxicillin, i =>
        {
            Assert.Equal("LOTA1", i.LotNumber);
            Assert.Equal(new DateOnly(2028, 3, 31), i.ExpirationDate);
        });
    }

    [Fact]
    public void Business_transactions_and_parties_are_read()
    {
        var shipment = Samples.Epcis(Samples.Clean);

        Assert.Equal(new[] { "PO-1001" }, shipment.PurchaseOrderNumbers);
        Assert.Equal(new[] { "ASN-70001" }, shipment.ShipmentNumbers);
        Assert.Equal(Samples.WholesalerGln, shipment.SourceGln);
        Assert.Equal(Samples.PharmacyGln, shipment.DestinationGln);
        Assert.Equal(new DateTimeOffset(2026, 11, 10, 9, 15, 0, TimeSpan.FromHours(-5)), shipment.ShippedAt);
    }

    [Fact]
    public void Product_master_data_is_read_when_present()
    {
        var shipment = Samples.Epcis(Samples.Clean);

        var amoxicillin = shipment.Products[Samples.AmoxicillinGtin];
        Assert.Equal(Samples.AmoxicillinNdc, amoxicillin.Ndc);
        Assert.Equal("Amoxicillin", amoxicillin.Name);
        Assert.Equal("500 mg", amoxicillin.Strength);

        // The sample deliberately leaves out master data for ondansetron.
        Assert.False(shipment.Products.ContainsKey(Samples.OndansetronGtin));
    }

    [Fact]
    public void A_file_without_a_shipping_event_is_rejected()
    {
        const string xml = """<epcis:EPCISDocument xmlns:epcis="urn:epcglobal:epcis:xsd:1"><EPCISBody><EventList/></EPCISBody></epcis:EPCISDocument>""";

        Assert.Throws<EpcisFormatException>(() => EpcisReader.Read(xml));
    }

    [Fact]
    public void Outbound_transfer_round_trips_with_lot_history()
    {
        var receivedXml = XDocument.Parse(Samples.EpcisText(Samples.Clean));
        var received = EpcisReader.Read(receivedXml);
        var transferring = received.Items.Where(i => i.Gtin == Samples.AmoxicillinGtin).Take(2).ToList();
        const string otherFacilityGln = "0614141000036";

        var document = EpcisWriter.CreateShipment(new OutboundShipment(
            transferring,
            received.Products,
            receivedXml,
            Samples.PharmacyGln,
            otherFacilityGln,
            "XFER-1",
            new DateTimeOffset(2026, 11, 12, 14, 0, 0, TimeSpan.FromHours(-5))));

        var reread = EpcisReader.Read(document.ToString());

        Assert.Equal(transferring.Select(i => i.Epc), reread.Items.Select(i => i.Epc));
        Assert.All(reread.Items, i => Assert.Equal("LOTA1", i.LotNumber));
        Assert.Equal(new[] { "XFER-1" }, reread.ShipmentNumbers);
        Assert.Equal(Samples.PharmacyGln, reread.SourceGln);
        Assert.Equal(otherFacilityGln, reread.DestinationGln);
        Assert.Equal(Samples.AmoxicillinNdc, reread.Products[Samples.AmoxicillinGtin].Ndc);
        Assert.Empty(reread.Warnings);
    }
}
