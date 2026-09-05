using SmartPrint.Core.Models;
namespace SmartPrint.Core.Services;

public static class DriverSettingsValidation
{
    // A simplex-only driver may omit Duplexing entirely. Never generalize this to
    // other missing settings or to printers that report automatic duplex support.
    public static bool DuplexMatches(PrintDuplex requested, PrintDuplex? reported, bool canDuplex) =>
        requested == reported || (requested == PrintDuplex.OneSided && reported == null && !canDuplex);
}
