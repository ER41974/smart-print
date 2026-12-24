using System.Text.Json;
using SmartPrint.Core.Interfaces;
using SmartPrint.Core.Models;
using SmartPrint.Core.Resources;

namespace SmartPrint.Core.Services;

/// <summary>Single dispatch boundary for manual and protocol adapters. Use on the UI dispatcher.</summary>
public sealed class PrintCoordinator : IPrintEngine, IDisposable
{
    private sealed record Entry(PrintRequest Request, PrintJob Job);
    private readonly Dictionary<string, Entry> history;
    private readonly IPrintEngine backend;
    private readonly IPrinterService printers;
    private readonly IQueueService queue;
    private readonly AllowedFiles files;
    private readonly string journal;
    private readonly FileStream lease;
    private readonly SemaphoreSlim gate = new(1, 1);

    public PrintCoordinator(IPrintEngine backend, IPrinterService printers, IQueueService queue,
        AllowedFiles files, string journal)
    {
        this.backend = backend; this.printers = printers; this.queue = queue; this.files = files; this.journal = journal;
        Directory.CreateDirectory(Path.GetDirectoryName(journal)!);
        lease = new FileStream(journal + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            history = File.Exists(journal)
                ? JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(journal))
                    ?? throw new InvalidDataException("Invalid print history.")
                : new();
            foreach (var entry in history.Values)
            {
                if (entry.Job.Status == PrintJobStatus.Printing)
                {
                    entry.Job.Status = PrintJobStatus.Unknown;
                    entry.Job.StatusMessage = Strings.InterruptedDispatch;
                }
                queue.Queue.Add(entry.Job);
            }
            Save();
        }
        catch { lease.Dispose(); throw; }
    }

    private void Save()
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(history);
        using (var stream = new FileStream(journal + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
        { stream.Write(bytes); stream.Flush(true); }
        File.Move(journal + ".tmp", journal, true);
    }

    public PrintJob? Get(string requestId)
    {
        if (!history.TryGetValue(requestId, out var entry)) return null;
        if (backend is IPrintStatusObserver observer && entry.Job.Status is PrintJobStatus.Submitted or PrintJobStatus.Unknown)
        { observer.RefreshStatus(entry.Job); Save(); }
        return entry.Job;
    }
    public IReadOnlyList<string> Search(string query) => files.Search(query);
    public object Preview(PrintRequest request)
    {
        Validate(request);
        var job = ToJob(request);
        return backend is IPrintPreflight preflight ? preflight.Preview(job) : throw new NotSupportedException("Preview is unavailable.");
    }

    public PrintJob Submit(PrintRequest request)
    {
        if (history.TryGetValue(request.RequestId, out var existing))
        {
            if (existing.Request != request) throw new InvalidOperationException("Request ID already used with different parameters.");
            return existing.Job;
        }
        Validate(request);
        var job = ToJob(request);
        history.Add(request.RequestId, new(request, job));
        try { Save(); } catch { history.Remove(request.RequestId); throw; }
        queue.Queue.Add(job);
        return job;
    }

    private static PrintJob ToJob(PrintRequest request) => new()
    {
        Id = request.RequestId, FilePath = request.FilePath, FileName = Path.GetFileName(request.FilePath),
        Type = new FileTypeService().GetFileType(request.FilePath), SelectedPrinterName = request.PrinterName,
        Copies = request.Copies, IsColor = request.IsColor, Quality = request.Quality,
        Orientation = request.Orientation, Duplex = request.Duplex, PagesPerSheet = request.PagesPerSheet
    };

    private void Validate(PrintRequest request)
    {
        ValidateRequest(request);
        ValidatePrinter(request);
    }

    private void ValidateRequest(PrintRequest request)
    {
        if (request.Version != 1 || !Guid.TryParseExact(request.RequestId, "D", out _))
            throw new ArgumentException("Version 1 and a stable UUID request ID are required.");
        files.Validate(request.FilePath);
        if (request.Copies < 1 || request.Copies > 99 || !Enum.IsDefined(request.Orientation) || !Enum.IsDefined(request.Duplex)
            || !Enum.IsDefined(request.Quality) || !NUpLayout.AllowedPagesPerSheet.Contains(request.PagesPerSheet))
            throw new ArgumentException(Strings.InvalidSettings);
        if (new FileTypeService().GetFileType(request.FilePath) == FileType.Unknown)
            throw new NotSupportedException(Strings.UnsupportedFormat);
    }

    // Talks to the print spooler, which can be slow with network printers.
    private void ValidatePrinter(PrintRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.PrinterName)) throw new ArgumentException(Strings.PrinterRequired);
        var printer = printers.GetPrinters().SingleOrDefault(p => string.Equals(p.Name, request.PrinterName, StringComparison.Ordinal));
        if (printer == null) throw new ArgumentException(string.Format(Strings.PrinterNotFound, request.PrinterName));
        if (!request.IsColor && request.Quality == PrintQuality.Default) return;
        var capabilities = printers.GetCapabilities(printer.Name);
        if (request.IsColor && !capabilities.SupportsColor) throw new NotSupportedException(Strings.ColorUnsupported);
        if (request.Quality != PrintQuality.Default && !capabilities.SupportsQuality(request.Quality))
            throw new NotSupportedException(Strings.QualityUnsupported);
    }

    public async Task PrintAsync(PrintJob job)
    {
        await gate.WaitAsync();
        try
        {
            var request = new PrintRequest(job.Id, job.FilePath, job.SelectedPrinterName ?? "", job.Copies,
                job.IsColor, job.Quality, job.Orientation, job.Duplex, job.PagesPerSheet);
            if (history.TryGetValue(job.Id, out var entry))
            {
                if (entry.Job.Status != PrintJobStatus.Queued) return;
                if (entry.Request != request) throw new InvalidOperationException("Queued request parameters changed. Create a new request.");
            }
            ValidateRequest(request);
            var candidate = ToJob(request);
            await Task.Run(() =>
            {
                ValidatePrinter(request);
                if (backend is IPrintPreflight preflight) preflight.Preview(candidate);
            });
            // Cancelled while the driver was being queried.
            if (job.Status != PrintJobStatus.Queued) return;
            // Recorded only once valid, so a rejected manual job can be corrected and retried.
            if (entry == null) history.Add(job.Id, new(request, job));
            // Persist before entering the backend: even a crash must never trigger a blind retry.
            job.Status = PrintJobStatus.Printing;
            Save();
            try
            {
                // Keep the source stable until the backend has finished reading it.
                using var source = new FileStream(request.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                // Exactly what was validated: the row may have been edited since.
                await backend.PrintAsync(candidate);
                job.Status = candidate.Status;
                job.StatusMessage = candidate.StatusMessage;
                job.SpoolerJobId = candidate.SpoolerJobId;
                job.SpoolerStatus = candidate.SpoolerStatus;
            }
            catch (Exception ex) { job.Status = PrintJobStatus.Unknown; job.StatusMessage = ex.Message; }
            if (job.Status == PrintJobStatus.Completed) job.Status = PrintJobStatus.Submitted;
            if (job.Status == PrintJobStatus.Error)
            {
                if (candidate.DispatchStarted) job.Status = PrintJobStatus.Unknown;
                // Nothing left the application: a manual job stays editable and printable.
                else if (entry == null) history.Remove(job.Id);
            }
            Save();
        }
        catch (Exception ex)
        {
            if (job.Status == PrintJobStatus.Queued) job.Status = PrintJobStatus.Error;
            job.StatusMessage = ex.Message;
            if (history.ContainsKey(job.Id)) Save();
            throw;
        }
        finally { gate.Release(); }
    }

    public Task CancelAsync(PrintJob job)
    {
        if (job.Status != PrintJobStatus.Queued)
            throw new NotSupportedException("Already dispatched: cancellation cannot be confirmed. Check the Windows print queue.");
        job.Status = PrintJobStatus.Cancelled;
        job.StatusMessage = "Cancelled before dispatch.";
        Save();
        return Task.CompletedTask;
    }

    public void Dispose() { lease.Dispose(); gate.Dispose(); }
}
