namespace SmartPrint.Core.Services;

/// <summary>
/// Word and Excel set their target printer through the ActivePrinter property,
/// which depending on the Office version and UI language expects "name",
/// "name on port" (English) or "name sur port" (French). This builds the
/// candidate strings to try in order. Pure logic so it stays unit-testable;
/// the caller supplies the raw value read from the
/// HKCU\Software\Microsoft\Windows NT\CurrentVersion\Devices registry key
/// (e.g. "winspool,Ne03:").
/// </summary>
public static class OfficePrinterNames
{
    public static string[] BuildCandidates(string printerName, string? devicesRegistryValue)
    {
        var candidates = new List<string> { printerName };

        var parts = devicesRegistryValue?.Split(',');
        if (parts is { Length: >= 2 } && !string.IsNullOrWhiteSpace(parts[1]))
        {
            string port = parts[1].Trim();
            candidates.Add($"{printerName} on {port}");
            candidates.Add($"{printerName} sur {port}");
        }

        return candidates.ToArray();
    }
}
