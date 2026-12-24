using SmartPrint.Core.Models;
using SmartPrint.Core.Services;
namespace SmartPrint.Tests;

public class DriverSettingsValidationTests
{
    [Theory]
    [InlineData(PrintDuplex.OneSided, null, false, true)]
    [InlineData(PrintDuplex.OneSided, null, true, false)]
    [InlineData(PrintDuplex.TwoSidedLongEdge, null, false, false)]
    [InlineData(PrintDuplex.TwoSidedLongEdge, PrintDuplex.OneSided, true, false)]
    [InlineData(PrintDuplex.TwoSidedLongEdge, PrintDuplex.TwoSidedShortEdge, true, false)]
    [InlineData(PrintDuplex.TwoSidedShortEdge, PrintDuplex.TwoSidedShortEdge, true, true)]
    public void OnlyVerifiedSimplexOmissionIsAccepted(PrintDuplex requested, PrintDuplex? reported, bool canDuplex, bool expected)
        => Assert.Equal(expected, DriverSettingsValidation.DuplexMatches(requested, reported, canDuplex));
}
