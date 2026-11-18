using DscsaBridge.Gs1;

namespace DscsaBridge.Tests;

public class Gs1Tests
{
    [Theory]
    [InlineData("03600029145", 2)]        // the classic UPC-A example 036000291452
    [InlineData("0039999910101", 1)]      // sample amoxicillin GTIN
    [InlineData("061414100000", 5)]       // sample wholesaler GLN
    public void CheckDigit_matches_known_values(string digits, int expected) =>
        Assert.Equal(expected, Gs1Codes.CheckDigit(digits));

    [Fact]
    public void Sgtin_parses_to_gtin_and_serial()
    {
        var sgtin = Sgtin.Parse("urn:epc:id:sgtin:0399999.010101.A10001");

        Assert.Equal(Samples.AmoxicillinGtin, sgtin.Gtin);
        Assert.Equal("A10001", sgtin.SerialNumber);
        Assert.Equal("urn:epc:id:sgtin:0399999.010101.A10001", sgtin.ToUri());
    }

    [Theory]
    [InlineData("urn:epc:id:sgtin:0399999.010101")]          // no serial
    [InlineData("urn:epc:id:sgtin:0399999.0101.X1")]          // too few digits
    [InlineData("urn:epc:id:sscc:0614141.1000000001")]        // not an SGTIN
    public void Sgtin_rejects_other_values(string value) =>
        Assert.False(Sgtin.TryParse(value, out _));

    [Fact]
    public void Ndc10_is_read_from_a_us_drug_gtin()
    {
        Assert.Equal("9999910101", Ndc.Ndc10FromGtin(Samples.AmoxicillinGtin));
        Assert.Null(Ndc.Ndc10FromGtin("00614141123452")); // not NDC-based
    }

    [Fact]
    public void Ndc11_candidates_cover_all_three_layouts()
    {
        var candidates = Ndc.Ndc11Candidates("9999910101");

        Assert.Equal(new[] { "09999910101", "99999010101", "99999101001" }, candidates);
    }

    [Fact]
    public void Gln_round_trips_through_sgln()
    {
        var sgln = Gs1Codes.GlnToSgln(Samples.WholesalerGln);

        Assert.Equal("urn:epc:id:sgln:0614141.00000.0", sgln);
        Assert.Equal(Samples.WholesalerGln, Gs1Codes.SglnToGln(sgln));
    }

    [Fact]
    public void Ndc_format_uses_5_4_2()
    {
        Assert.Equal("99999-0101-01", Ndc.Format("99999010101"));
    }
}
