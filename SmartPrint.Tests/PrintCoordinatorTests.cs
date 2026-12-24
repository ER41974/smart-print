using Moq;
using SmartPrint.Core.Interfaces;
using SmartPrint.Core.Models;
using SmartPrint.Core.Services;

namespace SmartPrint.Tests;

public sealed class PrintCoordinatorTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "SmartPrintTests-" + Guid.NewGuid());
    private readonly Mock<IPrintEngine> backend = new();
    private readonly Mock<IPrinterService> printers = new();
    public PrintCoordinatorTests()
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "synthetic.png"), "synthetic fixture: backend is mocked");
        printers.Setup(p => p.GetPrinters()).Returns(new[] { new Printer { Name = "Synthetic printer" } });
        printers.Setup(p => p.GetCapabilities("Synthetic printer")).Returns(new PrinterCapabilities { SupportsColor = true });
        backend.Setup(p => p.PrintAsync(It.IsAny<PrintJob>())).Callback<PrintJob>(j => j.Status = PrintJobStatus.Submitted).Returns(Task.CompletedTask);
    }
    private PrintRequest Request() => new(Guid.NewGuid().ToString(), Path.Combine(root, "synthetic.png"), "Synthetic printer");
    private PrintCoordinator Create()
    {
        var settings = new Mock<ISettingsService>();
        settings.Setup(s => s.Settings).Returns(new PrintSettings());
        return new(backend.Object, printers.Object, new QueueService(settings.Object, new FileTypeService(), printers.Object), new AllowedFiles(new[] { root }), Path.Combine(root, "history.json"));
    }
    [Fact] public async Task RetryAfterRestartDoesNotPrintTwice()
    {
        var request = Request();
        using (var service = Create()) await service.PrintAsync(service.Submit(request));
        using (var service = Create())
        {
            var job = service.Submit(request);
            await service.PrintAsync(job);
            Assert.Equal(PrintJobStatus.Submitted, job.Status);
        }
        backend.Verify(p => p.PrintAsync(It.IsAny<PrintJob>()), Times.Once);
    }
    [Fact] public void ReusedIdWithDifferentSettingsIsRejected()
    {
        using var service = Create(); var request = Request(); service.Submit(request);
        Assert.Throws<InvalidOperationException>(() => service.Submit(request with { Copies = 2 }));
    }
    [Fact] public async Task CancellationBeforeDispatchPersists()
    {
        var request = Request();
        using (var service = Create()) await service.CancelAsync(service.Submit(request));
        using (var service = Create()) await service.PrintAsync(service.Submit(request));
        backend.Verify(p => p.PrintAsync(It.IsAny<PrintJob>()), Times.Never);
    }
    [Fact] public async Task CancellationAfterDispatchIsNotClaimed()
    {
        using var service = Create(); var job = service.Submit(Request()); await service.PrintAsync(job);
        await Assert.ThrowsAsync<NotSupportedException>(() => service.CancelAsync(job));
    }
    [Fact] public async Task BackendFailureIsUnknownAndNeverRetried()
    {
        backend.Setup(p => p.PrintAsync(It.IsAny<PrintJob>())).ThrowsAsync(new IOException("Dispatch interrupted"));
        var request = Request();
        using (var service = Create()) { var job = service.Submit(request); await service.PrintAsync(job); Assert.Equal(PrintJobStatus.Unknown, job.Status); }
        using (var service = Create()) await service.PrintAsync(service.Submit(request));
        backend.Verify(p => p.PrintAsync(It.IsAny<PrintJob>()), Times.Once);
    }
    [Theory]
    [InlineData(0)] [InlineData(100)]
    public void InvalidCopiesAreRejected(int copies)
    { using var service = Create(); Assert.Throws<ArgumentException>(() => service.Submit(Request() with { Copies = copies })); }
    [Fact] public void WrongPrinterNeverFallsBack()
    { using var service = Create(); Assert.Throws<ArgumentException>(() => service.Submit(Request() with { PrinterName = "Missing printer" })); backend.Verify(p => p.PrintAsync(It.IsAny<PrintJob>()), Times.Never); }
    [Fact] public void OutsideRootAndDriveUrlAreRejected()
    {
        var files = new AllowedFiles(new[] { Path.Combine(root, "authorized") });
        Assert.Throws<UnauthorizedAccessException>(() => files.Validate(Path.Combine(root, "synthetic.png")));
        Assert.Throws<ArgumentException>(() => files.Validate("https://drive.google.com/file/d/synthetic/view"));
    }
    [Fact] public void CorruptJournalFailsClosed()
    { File.WriteAllText(Path.Combine(root, "history.json"), "not json"); Assert.Throws<System.Text.Json.JsonException>(() => Create()); }
    [Fact] public void SecondProcessCannotOwnJournal()
    { using var service = Create(); Assert.Throws<IOException>(() => Create()); }
    [Fact] public void UnsupportedQualityIsRejected()
    { using var service = Create(); Assert.Throws<NotSupportedException>(() => service.Submit(Request() with { Quality = PrintQuality.High })); }
    [Fact] public async Task InterruptedJournalIsRecoveredAsUnknown()
    {
        string? interrupted = null;
        backend.Setup(p => p.PrintAsync(It.IsAny<PrintJob>())).Callback<PrintJob>(j =>
        {
            interrupted = File.ReadAllText(Path.Combine(root, "history.json"));
            j.Status = PrintJobStatus.Submitted;
        }).Returns(Task.CompletedTask);
        var request = Request();
        using (var service = Create()) await service.PrintAsync(service.Submit(request));
        File.WriteAllText(Path.Combine(root, "history.json"), interrupted!);
        using (var service = Create())
        {
            var job = service.Submit(request);
            Assert.Equal(PrintJobStatus.Unknown, job.Status);
            await service.PrintAsync(job);
        }
        backend.Verify(p => p.PrintAsync(It.IsAny<PrintJob>()), Times.Once);
    }
    [Fact] public async Task ConcurrentRetriesDispatchOnlyOnce()
    {
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        backend.Setup(p => p.PrintAsync(It.IsAny<PrintJob>())).Returns(async (PrintJob j) =>
        { await finish.Task; j.Status = PrintJobStatus.Submitted; });
        using var service = Create();
        var job = service.Submit(Request());
        var first = service.PrintAsync(job);
        var second = service.PrintAsync(job);
        finish.SetResult();
        await Task.WhenAll(first, second);
        backend.Verify(p => p.PrintAsync(It.IsAny<PrintJob>()), Times.Once);
    }
    [Fact] public void ManualSelectionDoesNotGrantDirectorySearch()
    {
        var files = new AllowedFiles(Array.Empty<string>());
        var path = Request().FilePath;
        files.AuthorizeSelectedFile(path);
        Assert.Equal(path, files.Validate(path));
        Assert.Empty(files.Search("synthetic"));
        File.WriteAllText(Path.Combine(root, "neighbor.png"), "fixture");
        Assert.Throws<UnauthorizedAccessException>(() => files.Validate(Path.Combine(root, "neighbor.png")));
    }
    [Fact] public void AlternateDataStreamsAreRefused()
    { Assert.Throws<ArgumentException>(() => new AllowedFiles(new[] { root }).Validate(Request().FilePath + ":hidden")); }
    [Fact] public void QualityOfferedByThePrinterIsAccepted()
    {
        printers.Setup(p => p.GetCapabilities("Synthetic printer")).Returns(new PrinterCapabilities { SupportsColor = true, SupportedQualities = { PrintQuality.High } });
        using var service = Create();
        Assert.Equal(PrintQuality.High, service.Submit(Request() with { Quality = PrintQuality.High }).Quality);
    }
    [Theory]
    [InlineData(0)] [InlineData(3)] [InlineData(100)]
    public void UnknownPagesPerSheetIsRejected(int pages)
    { using var service = Create(); Assert.Throws<ArgumentException>(() => service.Submit(Request() with { PagesPerSheet = pages })); }
    [Fact] public async Task PagesPerSheetReachesTheBackend()
    {
        using var service = Create();
        await service.PrintAsync(service.Submit(Request() with { PagesPerSheet = 4, Orientation = PrintOrientation.Auto }));
        backend.Verify(p => p.PrintAsync(It.Is<PrintJob>(j => j.PagesPerSheet == 4 && j.Orientation == PrintOrientation.Auto)), Times.Once);
    }
    [Fact] public async Task RefusedManualJobCanBeCorrectedAndRetried()
    {
        using var service = Create();
        var job = new PrintJob { FilePath = Request().FilePath, SelectedPrinterName = "Missing printer" };
        await Assert.ThrowsAsync<ArgumentException>(() => service.PrintAsync(job));
        Assert.Equal(PrintJobStatus.Error, job.Status);

        job.SelectedPrinterName = "Synthetic printer";
        job.Status = PrintJobStatus.Queued;
        await service.PrintAsync(job);

        Assert.Equal(PrintJobStatus.Submitted, job.Status);
        backend.Verify(p => p.PrintAsync(It.IsAny<PrintJob>()), Times.Once);
    }
    [Fact] public void JournalWrittenBeforeAutoAndPagesPerSheetStillMatches()
    {
        var request = Request() with { Orientation = PrintOrientation.Portrait };
        // As stored by the first connector preview: enums as numbers, no PagesPerSheet.
        var path = System.Text.Json.JsonSerializer.Serialize(request.FilePath);
        var fields = $"\"FilePath\":{path},\"Copies\":1,\"IsColor\":true,\"Quality\":0,\"Orientation\":0,\"Duplex\":0";
        File.WriteAllText(Path.Combine(root, "history.json"),
            $"{{\"{request.RequestId}\":{{\"Request\":{{\"RequestId\":\"{request.RequestId}\",\"PrinterName\":\"Synthetic printer\",\"Version\":1,{fields}}},"
            + $"\"Job\":{{\"Id\":\"{request.RequestId}\",\"SelectedPrinterName\":\"Synthetic printer\",\"Status\":4,{fields}}}}}}}");
        using var service = Create();
        var job = service.Submit(request);
        Assert.Equal(PrintJobStatus.Submitted, job.Status);
        Assert.Equal(1, job.PagesPerSheet);
    }
    [Fact] public void PickedFileMayBeAReparsePoint()
    {
        // OneDrive placeholders are reparse points, like this link.
        var link = Path.Combine(root, "cloud.png");
        try { File.CreateSymbolicLink(link, Request().FilePath); }
        catch (IOException) { return; } // Windows without developer mode
        catch (UnauthorizedAccessException) { return; }
        var files = new AllowedFiles(new[] { root });
        Assert.Throws<UnauthorizedAccessException>(() => files.Validate(link));
        files.AuthorizeSelectedFile(link);
        Assert.Equal(link, files.Validate(link));
    }
    [Fact] public async Task SettingsEditedDuringValidationAreNotPrinted()
    {
        using var service = Create();
        var job = new PrintJob { FilePath = Request().FilePath, SelectedPrinterName = "Synthetic printer", Copies = 1 };
        printers.Setup(p => p.GetCapabilities("Synthetic printer"))
            .Callback(() => job.Copies = 99)
            .Returns(new PrinterCapabilities { SupportsColor = true });

        await service.PrintAsync(job);

        backend.Verify(p => p.PrintAsync(It.Is<PrintJob>(j => j.Copies == 1)), Times.Once);
    }
    [Theory]
    [InlineData(false, PrintJobStatus.Error)]   // e.g. Office is not installed
    [InlineData(true, PrintJobStatus.Unknown)]  // some pages may be on paper
    public async Task BackendErrorIsRetryableOnlyIfNothingWasSent(bool dispatchStarted, PrintJobStatus expected)
    {
        backend.Setup(p => p.PrintAsync(It.IsAny<PrintJob>())).Callback<PrintJob>(j =>
        { j.DispatchStarted = dispatchStarted; j.Status = PrintJobStatus.Error; }).Returns(Task.CompletedTask);
        using var service = Create();
        var job = new PrintJob { FilePath = Request().FilePath, SelectedPrinterName = "Synthetic printer" };
        await service.PrintAsync(job);
        Assert.Equal(expected, job.Status);
        Assert.Equal(dispatchStarted, service.Get(job.Id) != null);
        if (dispatchStarted) return;

        // Corrected and printed again from the window.
        job.Copies = 2;
        job.Status = PrintJobStatus.Queued;
        await service.PrintAsync(job);
        backend.Verify(p => p.PrintAsync(It.IsAny<PrintJob>()), Times.Exactly(2));
    }
    public void Dispose() => Directory.Delete(root, true);
}
