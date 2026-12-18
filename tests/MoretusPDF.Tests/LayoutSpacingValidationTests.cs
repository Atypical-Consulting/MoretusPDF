using MoretusPDF.Fluent;

namespace MoretusPDF.Tests;

/// <summary>Column and Row reject the same spacing values as Grid, Inlined and MultiColumn.</summary>
public sealed class LayoutSpacingValidationTests
{
    [Theory]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void Column_rejects_invalid_spacing(float spacing) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Placed.Page(content => content.Column(column => column.Spacing(spacing))));

    [Theory]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void Row_rejects_invalid_spacing(float spacing) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Placed.Page(content => content.Row(row => row.Spacing(spacing))));

    [Fact]
    public void Zero_spacing_is_still_accepted()
    {
        Placed.Page(content => content.Column(column => column.Spacing(0)));
        Placed.Page(content => content.Row(row => row.Spacing(0)));
    }
}
