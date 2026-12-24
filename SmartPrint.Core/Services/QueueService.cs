using System.Collections.ObjectModel;
using SmartPrint.Core.Interfaces;
using SmartPrint.Core.Models;

namespace SmartPrint.Core.Services;

public class QueueService : IQueueService
{
    private readonly ISettingsService _settingsService;
    private readonly IFileTypeService _fileTypeService;
    private readonly IPrinterService _printerService;
    private readonly AllowedFiles? _allowedFiles;
    private readonly ObservableCollection<PrintJob> _queue = new();

    public ObservableCollection<PrintJob> Queue => _queue;

    public QueueService(ISettingsService settingsService, IFileTypeService fileTypeService,
        IPrinterService printerService, AllowedFiles? allowedFiles = null)
    {
        _settingsService = settingsService;
        _fileTypeService = fileTypeService;
        _printerService = printerService;
        _allowedFiles = allowedFiles;
    }

    public void AddFiles(string[] paths)
    {
        // Ask Windows once per batch, not once per file.
        var printer = ResolveDefaultPrinter();
        foreach (var path in paths)
        {
            _allowedFiles?.AuthorizeSelectedFile(path);
            var fileType = _fileTypeService.GetFileType(path);
            var job = new PrintJob
            {
                FilePath = path,
                FileName = Path.GetFileName(path),
                Type = fileType,
                SelectedPrinterName = printer,
                Copies = _settingsService.Settings.DefaultCopies,
                IsColor = _settingsService.Settings.DefaultColor,
                Quality = _settingsService.Settings.DefaultQuality,
                Duplex = _settingsService.Settings.DefaultDuplex
            };

            Queue.Add(job);
        }
    }

    public void RemoveJob(PrintJob job)
    {
        if (Queue.Contains(job))
        {
            Queue.Remove(job);
        }
    }

    public void ClearQueue()
    {
        Queue.Clear();
    }

    public void ApplyDefaults(PrintJob job)
    {
        job.SelectedPrinterName = ResolveDefaultPrinter();
        job.Copies = _settingsService.Settings.DefaultCopies;
        job.IsColor = _settingsService.Settings.DefaultColor;
        job.Quality = _settingsService.Settings.DefaultQuality;
        job.Orientation = PrintOrientation.Auto;
        job.Duplex = _settingsService.Settings.DefaultDuplex;
        job.PagesPerSheet = 1;
    }

    // App setting first, then the system default printer, so a fresh
    // installation prints somewhere sensible instead of nowhere.
    private string? ResolveDefaultPrinter()
    {
        var configured = _settingsService.Settings.DefaultPrinter;
        return string.IsNullOrWhiteSpace(configured)
            ? _printerService.GetDefaultPrinterName()
            : configured;
    }
}
