using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SmartPrint.Core.Models;

public partial class PrintJob : ObservableObject
{
    [ObservableProperty]
    private int? spoolerJobId;
    [ObservableProperty]
    private string spoolerStatus = "NotObserved";
    [ObservableProperty]
    private string id = Guid.NewGuid().ToString();

    [ObservableProperty]
    private string filePath = string.Empty;

    [ObservableProperty]
    private string fileName = string.Empty;

    [ObservableProperty]
    private FileType type = FileType.Unknown;

    [ObservableProperty]
    private int copies = 1;

    [ObservableProperty]
    private bool isColor = true;

    [ObservableProperty]
    private PrintQuality quality = PrintQuality.Default;

    [ObservableProperty]
    private PrintOrientation orientation = PrintOrientation.Auto;

    [ObservableProperty]
    private PrintDuplex duplex = PrintDuplex.OneSided;

    [ObservableProperty]
    private int pagesPerSheet = 1;

    [ObservableProperty]
    private string? selectedPrinterName;

    [ObservableProperty]
    private PrintJobStatus status = PrintJobStatus.Queued;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    /// <summary>
    /// Set by the engine just before it hands data to Windows. An error while this
    /// is false means nothing was printed, so the job may safely be tried again.
    /// </summary>
    [ObservableProperty]
    private bool dispatchStarted;

    // Not serialized/persisted usually, but useful for runtime logic
    [ObservableProperty]
    private PrinterCapabilities? capabilities;
}
