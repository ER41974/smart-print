using SmartPrint.Core.Models;

namespace SmartPrint.Core.Services;

/// <summary>
/// Computes the N-up grid (pages per sheet) and the resulting sheet orientation.
/// Pure logic, shared by the PDF and image print paths.
/// </summary>
public static class NUpLayout
{
    /// <summary>Values offered in the UI, mirroring standard printer drivers.</summary>
    public static readonly int[] AllowedPagesPerSheet = { 1, 2, 4, 6, 9, 16 };

    /// <summary>
    /// Returns the grid (columns x rows) and whether the physical sheet is landscape.
    /// In Auto mode the sheet orientation is chosen so that grid cells match the
    /// content's native orientation (e.g. two portrait pages side by side on a
    /// landscape sheet). A forced orientation applies to the sheet, and the grid
    /// adapts (2-up on a portrait sheet becomes one column of two rows).
    /// </summary>
    public static (int Columns, int Rows, bool SheetLandscape) ComputeGrid(
        int pagesPerSheet, bool contentLandscape, PrintOrientation orientation)
    {
        bool? forced = orientation switch
        {
            PrintOrientation.Landscape => true,
            PrintOrientation.Portrait => false,
            _ => null
        };

        switch (pagesPerSheet)
        {
            case 2:
            {
                bool sheetLandscape = forced ?? !contentLandscape;
                return sheetLandscape ? (2, 1, true) : (1, 2, false);
            }
            case 4:
            {
                bool sheetLandscape = forced ?? contentLandscape;
                return (2, 2, sheetLandscape);
            }
            case 6:
            {
                bool sheetLandscape = forced ?? !contentLandscape;
                return sheetLandscape ? (3, 2, true) : (2, 3, false);
            }
            case 9:
            {
                bool sheetLandscape = forced ?? contentLandscape;
                return (3, 3, sheetLandscape);
            }
            case 16:
            {
                bool sheetLandscape = forced ?? contentLandscape;
                return (4, 4, sheetLandscape);
            }
            default:
            {
                // 1 page per sheet (and any unexpected value): no grid.
                bool sheetLandscape = forced ?? contentLandscape;
                return (1, 1, sheetLandscape);
            }
        }
    }
}
