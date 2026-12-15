using System.Text;
using MoretusPDF.Pdf;

namespace MoretusPDF.Tests;

public sealed class PdfRepairCompleteLinesTests
{
    [Theory]
    [InlineData("BT (Line 6) Tj ET\nBT (Li( vi\nE", "BT (Line 6) Tj ET\n")]
    [InlineData("q 1 0 0 1 0 0 cm\nQ\n", "q 1 0 0 1 0 0 cm\nQ\n")]
    [InlineData("0 0 m 10 10 l S\n10 2", "0 0 m 10 10 l S\n")]
    [InlineData("<41\n42> Tj\n<4", "<41\n42> Tj\n")]
    [InlineData("(a\\)\nb) Tj\n(", "(a\\)\nb) Tj\n")]
    [InlineData("% comment (\nf\n", "% comment (\nf\n")]
    [InlineData("<< /MCID 0 >> BDC\nEMC\n", "<< /MCID 0 >> BDC\nEMC\n")]
    [InlineData("no line end at all", "")]
    [InlineData("", "")]
    public void Damaged_content_is_cut_at_its_last_whole_line_outside_strings(string decoded, string kept)
    {
        byte[] result = PdfRepair.CompleteLines(Encoding.Latin1.GetBytes(decoded));

        Assert.Equal(kept, Encoding.Latin1.GetString(result));
    }
}
