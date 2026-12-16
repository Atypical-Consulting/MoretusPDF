using System.Text;
using MoretusPDF.Pdf;

namespace MoretusPDF.Tests;

public sealed class PdfRepairCloseOpenTokensTests
{
    [Theory]
    [InlineData("BT (Line 6) Tj ET\nBT (Li( vi\nE", "BT (Line 6) Tj ET\nBT (Li( vi\nE))")]
    [InlineData("q 1 0 0 1 0 0 cm\nQ", "q 1 0 0 1 0 0 cm\nQ")]
    [InlineData("<41\n42> Tj\n<4", "<41\n42> Tj\n<4>")]
    [InlineData("(a\\)\nb) Tj\n(c\\", "(a\\)\nb) Tj\n(c)")]
    [InlineData("(a\\\\", "(a\\\\)")]
    [InlineData("f % comment (", "f % comment (\n")]
    [InlineData("<< /MCID 0 >> BDC\nEMC", "<< /MCID 0 >> BDC\nEMC")]
    [InlineData("<", "<")]
    [InlineData("", "")]
    public void The_string_damaged_content_stops_inside_is_closed_and_nothing_else_changes(string decoded, string repaired)
    {
        byte[] result = PdfRepair.CloseOpenTokens(Encoding.Latin1.GetBytes(decoded));

        Assert.Equal(repaired, Encoding.Latin1.GetString(result));
    }
}
