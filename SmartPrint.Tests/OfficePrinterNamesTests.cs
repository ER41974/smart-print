using SmartPrint.Core.Services;
using Xunit;

namespace SmartPrint.Tests;

public class OfficePrinterNamesTests
{
    [Fact]
    public void WithoutRegistryValue_ReturnsPlainNameOnly()
    {
        var candidates = OfficePrinterNames.BuildCandidates("HP LaserJet", null);

        Assert.Equal(new[] { "HP LaserJet" }, candidates);
    }

    [Fact]
    public void WithRegistryValue_AddsEnglishAndFrenchPortFormats()
    {
        var candidates = OfficePrinterNames.BuildCandidates("HP LaserJet", "winspool,Ne03:");

        Assert.Equal(3, candidates.Length);
        Assert.Equal("HP LaserJet", candidates[0]);
        Assert.Contains("HP LaserJet on Ne03:", candidates);
        Assert.Contains("HP LaserJet sur Ne03:", candidates);
    }

    [Fact]
    public void MalformedRegistryValue_FallsBackToPlainName()
    {
        Assert.Equal(new[] { "P1" }, OfficePrinterNames.BuildCandidates("P1", "winspool"));
        Assert.Equal(new[] { "P1" }, OfficePrinterNames.BuildCandidates("P1", "winspool, "));
        Assert.Equal(new[] { "P1" }, OfficePrinterNames.BuildCandidates("P1", ""));
    }
}
