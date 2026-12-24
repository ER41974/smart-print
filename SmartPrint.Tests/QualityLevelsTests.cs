using SmartPrint.Core.Models;
using SmartPrint.Core.Services;
using Xunit;

namespace SmartPrint.Tests;

public class QualityLevelsTests
{
    [Fact]
    public void Default_KeepsDriverSetting()
    {
        Assert.Null(QualityLevels.PickIndex(PrintQuality.Default, 5));
    }

    [Fact]
    public void EmptyList_ReturnsNull()
    {
        Assert.Null(QualityLevels.PickIndex(PrintQuality.High, 0));
        Assert.Null(QualityLevels.PickIndex(PrintQuality.Draft, -1));
    }

    [Theory]
    [InlineData(PrintQuality.Draft, 5, 0)]
    [InlineData(PrintQuality.Normal, 5, 2)]
    [InlineData(PrintQuality.High, 5, 4)]
    [InlineData(PrintQuality.Draft, 1, 0)]
    [InlineData(PrintQuality.Normal, 1, 0)]
    [InlineData(PrintQuality.High, 1, 0)]
    [InlineData(PrintQuality.Normal, 2, 1)]
    public void PicksLowMiddleHigh(PrintQuality quality, int count, int expected)
    {
        Assert.Equal(expected, QualityLevels.PickIndex(quality, count));
    }
}
