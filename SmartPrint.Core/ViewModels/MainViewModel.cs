using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartPrint.Core.Interfaces;
using SmartPrint.Core.Models;
using SmartPrint.Core.Resources;

namespace SmartPrint.Core.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly IQueueService _queueService;
    private readonly IPrinterService _printerService;
    private readonly IPrintEngine _printEngine;
    private readonly ISettingsService _settingsService;
    private readonly ILocalizationService _localizationService;
    private readonly IDialogService _dialogService;
    private Task _printerLoad = Task.CompletedTask;

    [ObservableProperty]
    private ObservableCollection<Printer> printers = new();

    [ObservableProperty]
    private PrintJob? selectedJob;

    public ObservableCollection<PrintJob> Queue => _queueService.Queue;

    public int[] PagesPerSheetOptions => Services.NUpLayout.AllowedPagesPerSheet;

    public PrintSettings Settings => _settingsService.Settings;

    public MainViewModel(
        IQueueService queueService,
        IPrinterService printerService,
        IPrintEngine printEngine,
        ISettingsService settingsService,
        ILocalizationService localizationService,
        IDialogService dialogService)
    {
        _queueService = queueService;
        _printerService = printerService;
        _printEngine = printEngine;
        _settingsService = settingsService;
        _localizationService = localizationService;
        _dialogService = dialogService;

        ReloadPrinters();
    }

    // Enumerating printers can be slow with network queues; do it off the UI
    // thread so the window opens immediately. The collection is updated in place:
    // replacing it would make WPF clear the printer chosen on every row.
    // Loads run one after the other, so a slow one cannot overwrite a newer one.
    private Task ReloadPrinters() => _printerLoad = LoadPrintersAsync(after: _printerLoad);

    private async Task LoadPrintersAsync(Task after)
    {
        await after;
        try
        {
            var list = await Task.Run(() => _printerService.GetPrinters().ToList());
            foreach (var gone in Printers.Where(p => list.All(n => n.Name != p.Name)).ToList())
                Printers.Remove(gone);
            foreach (var added in list.Where(n => Printers.All(p => p.Name != n.Name)))
                Printers.Add(added);
        }
        catch (Exception ex)
        {
            _dialogService.ShowError(ex.Message);
        }
    }

    [RelayCommand]
    private Task RefreshPrinters()
    {
        _printerService.RefreshPrinters();
        return ReloadPrinters();
    }

    [RelayCommand]
    private async Task AddFiles(string[]? files)
    {
        // Dropped files come as the parameter; the toolbar button has none.
        files ??= await _dialogService.OpenFilesAsync();
        if (files.Length > 0)
        {
            _queueService.AddFiles(files);
        }
    }

    [RelayCommand]
    private void RemoveJob(PrintJob? job)
    {
        if (job != null)
        {
            _queueService.RemoveJob(job);
        }
    }

    [RelayCommand]
    private void ClearQueue()
    {
        _queueService.ClearQueue();
    }

    [RelayCommand]
    private async Task PrintAll()
    {
        // Error means refused before anything was sent, so trying again is safe.
        var jobsToPrint = Queue
            .Where(j => j.Status is PrintJobStatus.Queued or PrintJobStatus.Error)
            .ToList();

        foreach (var job in jobsToPrint)
        {
             job.Status = PrintJobStatus.Queued;
             job.StatusMessage = string.Empty;
             try
             {
                 await UseMonochromeIfNeeded(job);
                 await _printEngine.PrintAsync(job);
             }
             catch (Exception ex)
             {
                 if (job.Status == PrintJobStatus.Queued) job.Status = PrintJobStatus.Error;
                 job.StatusMessage = ex.Message;
             }
        }
    }

    // Colour is on by default, but a monochrome printer refuses it. Untick the
    // box, visibly, rather than failing every document of the batch.
    private async Task UseMonochromeIfNeeded(PrintJob job)
    {
        if (!job.IsColor || string.IsNullOrWhiteSpace(job.SelectedPrinterName)) return;
        var name = job.SelectedPrinterName;
        var capabilities = await Task.Run(() => _printerService.GetCapabilities(name));
        if (capabilities is { SupportsColor: false }) job.IsColor = false;
    }

    [RelayCommand]
    private void ApplyAllSettingsToSelection(System.Collections.IList? items)
    {
        if (SelectedJob == null || items == null) return;

        foreach (var item in items)
        {
            if (item is PrintJob job && job != SelectedJob)
            {
                job.SelectedPrinterName = SelectedJob.SelectedPrinterName;
                job.Copies = SelectedJob.Copies;
                job.IsColor = SelectedJob.IsColor;
                job.Quality = SelectedJob.Quality;
                job.Orientation = SelectedJob.Orientation;
                job.Duplex = SelectedJob.Duplex;
                job.PagesPerSheet = SelectedJob.PagesPerSheet;
            }
        }
    }

    [RelayCommand]
    private void ResetDefaults(System.Collections.IList? items)
    {
        if (items == null) return;
        foreach (var item in items)
        {
            if (item is PrintJob job)
            {
                _queueService.ApplyDefaults(job);
            }
        }
    }
}
