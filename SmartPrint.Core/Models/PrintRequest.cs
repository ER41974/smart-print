namespace SmartPrint.Core.Models;

/// <summary>Versioned input shared by manual and external adapters. No client-specific fields.</summary>
public sealed record PrintRequest(
    string RequestId,
    string FilePath,
    string PrinterName,
    int Copies = 1,
    bool IsColor = true,
    PrintQuality Quality = PrintQuality.Default,
    PrintOrientation Orientation = PrintOrientation.Portrait,
    PrintDuplex Duplex = PrintDuplex.OneSided,
    int PagesPerSheet = 1,
    int Version = 1);
