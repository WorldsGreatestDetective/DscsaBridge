using System.Text.RegularExpressions;
using DscsaBridge.X12;

namespace DscsaBridge.Tests;

public class X12Tests
{
    [Fact]
    public void Parser_reads_delimiters_from_the_isa_segment()
    {
        var interchange = X12Parser.Parse(Samples.InvoiceText(Samples.Clean));

        Assert.Equal('*', interchange.Delimiters.Element);
        Assert.Equal('>', interchange.Delimiters.Component);
        Assert.Equal('~', interchange.Delimiters.Segment);
        Assert.Equal("EXAMPLEWHSL", interchange.SenderId);
        Assert.Equal("DEMOPHARM01", interchange.ReceiverId);
        Assert.True(interchange.IsTest);
    }

    [Theory]
    [InlineData(Samples.Clean)]
    [InlineData(Samples.Discrepancies)]
    public void Sample_files_have_valid_envelopes(string set)
    {
        Assert.True(X12Parser.Parse(Samples.InvoiceText(set)).IsValid);
        Assert.True(X12Parser.Parse(Samples.ShipNoticeText(set)).IsValid);
    }

    [Fact]
    public void Parser_handles_a_file_with_no_line_breaks()
    {
        var oneLine = Samples.InvoiceText(Samples.Clean).Replace("\r", "").Replace("\n", "");

        var interchange = X12Parser.Parse(oneLine);

        Assert.True(interchange.IsValid);
        Assert.Single(interchange.Transactions);
    }

    [Fact]
    public void Wrong_segment_count_is_reported_with_ak5_code_4()
    {
        var tampered = Regex.Replace(Samples.InvoiceText(Samples.Clean), @"SE\*\d+\*0001", "SE*99*0001");

        var transaction = X12Parser.Parse(tampered).Transactions.Single();

        Assert.False(transaction.IsValid);
        Assert.Contains(transaction.Errors, e => e.Code == "4");
    }

    [Fact]
    public void Mismatched_interchange_control_number_is_reported()
    {
        var tampered = Samples.InvoiceText(Samples.Clean).Replace("IEA*1*000000101", "IEA*1*000000999");

        var interchange = X12Parser.Parse(tampered);

        Assert.False(interchange.IsValid);
        Assert.Contains(interchange.Errors, e => e.Message.Contains("IEA02"));
    }

    [Fact]
    public void Text_that_is_not_x12_throws()
    {
        Assert.Throws<X12FormatException>(() => X12Parser.Parse("this is not EDI"));
    }

    [Fact]
    public void Invoice_810_is_read()
    {
        var invoice = Samples.Invoice(Samples.Clean);

        Assert.Equal("INV-50001", invoice.InvoiceNumber);
        Assert.Equal("PO-1001", invoice.PurchaseOrderNumber);
        Assert.Equal(new DateOnly(2026, 11, 10), invoice.InvoiceDate);
        Assert.Equal(Samples.PharmacyGln, invoice.ShipTo?.Id);
        Assert.Equal(Samples.WholesalerGln, invoice.Seller?.Id);
        Assert.Equal(3, invoice.Lines.Count);

        var first = invoice.Lines[0];
        Assert.Equal(Samples.AmoxicillinNdc, first.Ndc11);
        Assert.Equal(3m, first.Quantity);
        Assert.Equal("EA", first.UnitOfMeasure);
        Assert.Equal(45.00m, first.UnitPrice);
        Assert.Equal("AMOXICILLIN 500MG CAP 100CT", first.Description);

        Assert.Equal(262.50m, invoice.StatedTotal);
        Assert.Equal(262.50m, invoice.LinesTotal);
    }

    [Fact]
    public void Ship_notice_856_is_read()
    {
        var notice = Samples.ShipNotice(Samples.Clean);

        Assert.Equal("ASN-70001", notice.ShipmentId);
        Assert.Equal(new DateOnly(2026, 11, 10), notice.ShipDate);
        Assert.Equal(new[] { "PO-1001" }, notice.PurchaseOrderNumbers);
        Assert.Equal(Samples.PharmacyGln, notice.ShipTo?.Id);
        Assert.Equal(3, notice.Items.Count);

        var lisinopril = notice.Items.Single(i => i.Ndc11 == Samples.LisinoprilNdc);
        Assert.Equal("LOTB7", lisinopril.LotNumber);
        Assert.Equal(new DateOnly(2027, 11, 30), lisinopril.ExpirationDate);
        Assert.Equal(4m, lisinopril.Quantity);
        Assert.Equal("PO-1001", lisinopril.PurchaseOrderNumber);
    }

    [Fact]
    public void Ack_997_accepts_a_valid_file_and_is_itself_valid_x12()
    {
        var received = X12Parser.Parse(Samples.InvoiceText(Samples.Clean));

        var ack = FunctionalAcknowledgment.Create997(received, 5001, new DateTime(2026, 11, 10, 10, 0, 0));
        var parsed = X12Parser.Parse(ack);

        Assert.True(parsed.IsValid);
        Assert.Equal("DEMOPHARM01", parsed.SenderId);   // sender and receiver are swapped
        Assert.Equal("EXAMPLEWHSL", parsed.ReceiverId);
        Assert.Equal("997", parsed.Transactions.Single().TransactionSetId);
        Assert.Contains("AK1*IN*101~", ack);
        Assert.Contains("AK2*810*0001~", ack);
        Assert.Contains("AK5*A~", ack);
        Assert.Contains("AK9*A*1*1*1~", ack);
    }

    [Fact]
    public void Ack_997_rejects_a_transaction_with_a_bad_segment_count()
    {
        var tampered = Regex.Replace(Samples.InvoiceText(Samples.Clean), @"SE\*\d+\*0001", "SE*99*0001");

        var ack = FunctionalAcknowledgment.Create997(X12Parser.Parse(tampered), 5002, new DateTime(2026, 11, 10, 10, 0, 0));

        Assert.Contains("AK5*R*4~", ack);
        Assert.Contains("AK9*R*1*1*0~", ack);
        Assert.True(X12Parser.Parse(ack).IsValid);
    }
}
