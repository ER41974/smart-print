using SmartPrint.Core.Models;
using SmartPrint.Core.Services;
using Xunit;

namespace SmartPrint.Tests;

public class NUpLayoutTests
{
    [Fact]
    public void OnePerSheet_Auto_FollowsContentOrientation()
    {
        Assert.Equal((1, 1, false), NUpLayout.ComputeGrid(1, contentLandscape: false, PrintOrientation.Auto));
        Assert.Equal((1, 1, true), NUpLayout.ComputeGrid(1, contentLandscape: true, PrintOrientation.Auto));
    }

    [Fact]
    public void TwoPerSheet_Auto_PortraitContent_UsesLandscapeSheet()
    {
        // Two portrait pages side by side on a landscape sheet
        Assert.Equal((2, 1, true), NUpLayout.ComputeGrid(2, contentLandscape: false, PrintOrientation.Auto));
    }

    [Fact]
    public void TwoPerSheet_Auto_LandscapeContent_UsesPortraitSheet()
    {
        // Two landscape pages stacked on a portrait sheet
        Assert.Equal((1, 2, false), NUpLayout.ComputeGrid(2, contentLandscape: true, PrintOrientation.Auto));
    }

    [Fact]
    public void TwoPerSheet_ForcedPortrait_StacksVertically()
    {
        Assert.Equal((1, 2, false), NUpLayout.ComputeGrid(2, contentLandscape: false, PrintOrientation.Portrait));
    }

    [Fact]
    public void FourPerSheet_Auto_MatchesContentOrientation()
    {
        Assert.Equal((2, 2, false), NUpLayout.ComputeGrid(4, contentLandscape: false, PrintOrientation.Auto));
        Assert.Equal((2, 2, true), NUpLayout.ComputeGrid(4, contentLandscape: true, PrintOrientation.Auto));
    }

    [Fact]
    public void SixPerSheet_Auto_PortraitContent_UsesLandscapeSheet()
    {
        Assert.Equal((3, 2, true), NUpLayout.ComputeGrid(6, contentLandscape: false, PrintOrientation.Auto));
    }

    [Fact]
    public void ForcedOrientation_AlwaysWinsForTheSheet()
    {
        Assert.True(NUpLayout.ComputeGrid(4, contentLandscape: false, PrintOrientation.Landscape).SheetLandscape);
        Assert.False(NUpLayout.ComputeGrid(2, contentLandscape: false, PrintOrientation.Portrait).SheetLandscape);
    }

    [Fact]
    public void UnexpectedValue_FallsBackToSinglePage()
    {
        Assert.Equal((1, 1, false), NUpLayout.ComputeGrid(3, contentLandscape: false, PrintOrientation.Auto));
        Assert.Equal((1, 1, false), NUpLayout.ComputeGrid(0, contentLandscape: false, PrintOrientation.Auto));
    }

    [Fact]
    public void GridAlwaysHoldsRequestedPageCount()
    {
        foreach (var n in NUpLayout.AllowedPagesPerSheet)
        {
            var grid = NUpLayout.ComputeGrid(n, contentLandscape: false, PrintOrientation.Auto);
            Assert.True(grid.Columns * grid.Rows >= n);
        }
    }
}
