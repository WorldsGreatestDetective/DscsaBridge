using DscsaBridge.Inventory;
using DscsaBridge.Reconciliation;

namespace DscsaBridge.Tests;

public class InventoryStoreTests
{
    private static ReceivedDelivery Delivery(string set)
    {
        var invoice = Samples.Invoice(set);
        var shipNotice = Samples.ShipNotice(set);
        var epcis = Samples.Epcis(set);
        return new ReceivedDelivery(
            invoice,
            shipNotice,
            epcis,
            Reconciler.Reconcile(invoice, shipNotice, epcis),
            Samples.InvoiceText(set),
            Samples.ShipNoticeText(set),
            Samples.EpcisText(set),
            new DateTimeOffset(2026, 11, 10, 11, 0, 0, TimeSpan.FromHours(-5)));
    }

    [Fact]
    public void Clean_delivery_is_accepted_and_every_package_is_available()
    {
        using var store = InventoryStore.InMemory();

        var result = store.Record(Delivery(Samples.Clean));

        Assert.Equal("accepted", result.Status);
        Assert.Equal(9, result.AvailableUnits);
        Assert.Equal(0, result.QuarantinedUnits);
        Assert.Equal(9, store.OnHand().Where(r => r.Status == "available").Sum(r => r.Units));
    }

    [Fact]
    public void Delivery_with_problems_needs_review_and_quarantines_affected_packages()
    {
        using var store = InventoryStore.InMemory();

        var result = store.Record(Delivery(Samples.Discrepancies));

        Assert.Equal("needs_review", result.Status);
        Assert.Equal(4, result.AvailableUnits);    // lisinopril: billing issue only
        Assert.Equal(4, result.QuarantinedUnits);  // 3 amoxicillin (wrong lot) + 1 ondansetron (data missing)
    }

    [Fact]
    public void Receiving_the_same_packages_twice_is_flagged()
    {
        using var store = InventoryStore.InMemory();
        store.Record(Delivery(Samples.Clean));

        var second = store.Record(Delivery(Samples.Clean));

        Assert.Equal("needs_review", second.Status);
        Assert.Equal(9, second.DuplicateSerials.Count);
        Assert.Equal(0, second.AvailableUnits);
    }
}
