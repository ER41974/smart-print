using SmartPrint.Core.Models;

namespace SmartPrint.Core.Services;

/// <summary>
/// Maps the user-facing quality choice to an index in a printer's list of
/// resolutions sorted from lowest to highest DPI. Returns null when the
/// driver default should be kept or when the list is empty/too small.
/// </summary>
public static class QualityLevels
{
    public static int? PickIndex(PrintQuality quality, int count)
    {
        if (count <= 0) return null;

        return quality switch
        {
            PrintQuality.Draft => 0,
            PrintQuality.Normal => count / 2,
            PrintQuality.High => count - 1,
            _ => null // Default: keep the driver's own setting
        };
    }
}
