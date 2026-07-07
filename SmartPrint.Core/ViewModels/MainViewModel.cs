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
        ILocalizationService localizationService)
    {
        _queueService = queueService;
        _printerService = printerService;
        _printEngine = printEngine;
        _settingsService = settingsService;
        _localizationService = localizationService;

        _ = LoadPrintersAsync();
    }

    // Enumerating printers can be slow with network queues; do it off the UI
    // thread so the window opens immediately. Assigning a fresh collection
    // (rather than mutating one) is safe from a background continuation.
    private async Task LoadPrintersAsync()
    {
        try
        {
            var list = await Task.Run(() => _printerService.GetPrinters().ToList());
            Printers = new ObservableCollection<Printer>(list);
        }
        catch
        {
            Printers = new ObservableCollection<Printer>();
        }
    }

    [RelayCommand]
    private Task RefreshPrinters()
    {
        _printerService.RefreshPrinters();
        return LoadPrintersAsync();
    }

    [RelayCommand]
    private void AddFiles(string[] files)
    {
        if (files != null && files.Length > 0)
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
        var jobsToPrint = Queue.Where(j => j.Status == PrintJobStatus.Queued || j.Status == PrintJobStatus.Error).ToList();

        foreach (var job in jobsToPrint)
        {
             await _printEngine.PrintAsync(job);
        }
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
