using DscsaBridge.Reconciliation;

namespace DscsaBridge.Tests;

public class ReconcilerTests
{
    private static ReconciliationReport Reconcile(string set) =>
        Reconciler.Reconcile(Samples.Invoice(set), Samples.ShipNotice(set), Samples.Epcis(set));

    [Fact]
    public void Clean_delivery_has_no_issues()
    {
        var report = Reconcile(Samples.Clean);

        Assert.True(report.IsClean, string.Join(Environment.NewLine, report.Issues.Select(i => i.Message)));
        Assert.Equal(3, report.Products.Count);
        Assert.All(report.Products, p =>
        {
            Assert.Equal(p.InvoicedQuantity, p.ShippedQuantity);
            Assert.Equal((int)p.ShippedQuantity, p.SerializedCount);
            Assert.False(p.RequiresQuarantine);
        });
    }

    [Fact]
    public void Product_without_master_data_is_matched_through_its_gtin()
    {
        var report = Reconcile(Samples.Clean);

        var ondansetron = report.Products.Single(p => p.Ndc11 == Samples.OndansetronNdc);
        Assert.Equal(2, ondansetron.SerializedCount);
        Assert.Equal(Samples.OndansetronGtin, ondansetron.Gtin);
    }

    [Fact]
    public void Discrepancies_are_each_reported_once()
    {
        var report = Reconcile(Samples.Discrepancies);

        Assert.True(report.HasErrors);
        var found = report.Issues.Select(i => (i.Type, i.Ndc11)).OrderBy(x => x.Type).ToList();
        var expected = new (IssueType, string?)[]
        {
            (IssueType.InvoiceTotalMismatch, null),
            (IssueType.QuantityMismatch, Samples.LisinoprilNdc),
            (IssueType.MissingSerializedData, Samples.OndansetronNdc),
            (IssueType.LotMismatch, Samples.AmoxicillinNdc),
        }.OrderBy(x => x.Item1).ToList();

        Assert.Equal(expected, found);
    }

    [Fact]
    public void Only_traceability_problems_quarantine_stock()
    {
        var report = Reconcile(Samples.Discrepancies);

        Assert.True(Product(report, Samples.AmoxicillinNdc).RequiresQuarantine);   // wrong lot in EPCIS
        Assert.True(Product(report, Samples.OndansetronNdc).RequiresQuarantine);   // missing serial data
        Assert.False(Product(report, Samples.LisinoprilNdc).RequiresQuarantine);   // billing problem only
    }

    [Fact]
    public void Report_text_lists_every_product_and_issue()
    {
        var text = ReportFormatter.ToText(Reconcile(Samples.Discrepancies));

        Assert.Contains("99999-0101-01", text);
        Assert.Contains("QUARANTINE", text);
        Assert.Contains("4 issue(s)", text);
        Assert.Contains("billed 5 but the ship notice shows 4 shipped", text);
    }

    private static ProductReconciliation Product(ReconciliationReport report, string ndc) =>
        report.Products.Single(p => p.Ndc11 == ndc);
}
