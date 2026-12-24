using System.Threading.Tasks;
using System.Collections.ObjectModel;
using Moq;
using SmartPrint.Core.Interfaces;
using SmartPrint.Core.Models;
using SmartPrint.Core.ViewModels;
using Xunit;

namespace SmartPrint.Tests;

public class MainViewModelTests
{
    private readonly Mock<IQueueService> _mockQueue;
    private readonly Mock<IPrinterService> _mockPrinter;
    private readonly Mock<IPrintEngine> _mockEngine;
    private readonly Mock<ISettingsService> _mockSettings;
    private readonly Mock<ILocalizationService> _mockLoc;
    private readonly Mock<IDialogService> _mockDialog = new();

    private readonly ObservableCollection<PrintJob> _queue;

    public MainViewModelTests()
    {
        _queue = new ObservableCollection<PrintJob>();
        _mockQueue = new Mock<IQueueService>();
        _mockQueue.Setup(q => q.Queue).Returns(_queue);

        _mockPrinter = new Mock<IPrinterService>();
        _mockPrinter.Setup(p => p.GetPrinters()).Returns(new[] { new Printer { Name = "P1" } });

        _mockEngine = new Mock<IPrintEngine>();
        _mockSettings = new Mock<ISettingsService>();
        _mockLoc = new Mock<ILocalizationService>();
    }

    [Fact]
    public void AddFilesCommand_ShouldCallQueueService()
    {
        var vm = CreateViewModel();
        var files = new[] { "file1.pdf" };

        vm.AddFilesCommand.Execute(files);

        _mockQueue.Verify(q => q.AddFiles(files), Times.Once);
    }

    [Fact]
    public async Task PrintAllCommand_ShouldCallEngineForEachQueuedJob()
    {
        var job1 = new PrintJob { Status = PrintJobStatus.Queued };
        var job2 = new PrintJob { Status = PrintJobStatus.Completed };
        _queue.Add(job1);
        _queue.Add(job2);

        var vm = CreateViewModel();

        await vm.PrintAllCommand.ExecuteAsync(null);

        _mockEngine.Verify(e => e.PrintAsync(job1), Times.Once);
        _mockEngine.Verify(e => e.PrintAsync(job2), Times.Never);
    }

    [Fact]
    public void ApplyAllSettingsToSelection_ShouldCopySettings()
    {
        var vm = CreateViewModel();
        var source = new PrintJob { SelectedPrinterName = "P2", Copies = 5, IsColor = false, Quality = PrintQuality.Draft, PagesPerSheet = 4 };
        var target = new PrintJob { SelectedPrinterName = "P1", Copies = 1, IsColor = true, Quality = PrintQuality.Normal };

        vm.SelectedJob = source;
        vm.ApplyAllSettingsToSelectionCommand.Execute(new[] { source, target });

        Assert.Equal("P2", target.SelectedPrinterName);
        Assert.Equal(5, target.Copies);
        Assert.False(target.IsColor);
        Assert.Equal(PrintQuality.Draft, target.Quality);
        Assert.Equal(4, target.PagesPerSheet);
    }

    private MainViewModel CreateViewModel() => new(_mockQueue.Object, _mockPrinter.Object, _mockEngine.Object,
        _mockSettings.Object, _mockLoc.Object, _mockDialog.Object);

    [Fact]
    public async Task AddFilesButton_OpensTheFileDialog()
    {
        var picked = new[] { "picked.pdf" };
        _mockDialog.Setup(d => d.OpenFilesAsync()).ReturnsAsync(picked);

        await CreateViewModel().AddFilesCommand.ExecuteAsync(null);

        _mockQueue.Verify(q => q.AddFiles(picked), Times.Once);
    }

    [Fact]
    public async Task AddFilesButton_DialogCancelled_AddsNothing()
    {
        _mockDialog.Setup(d => d.OpenFilesAsync()).ReturnsAsync(Array.Empty<string>());

        await CreateViewModel().AddFilesCommand.ExecuteAsync(null);

        _mockQueue.Verify(q => q.AddFiles(It.IsAny<string[]>()), Times.Never);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task PrintAll_SwitchesToBlackAndWhiteOnMonochromePrinters(bool supportsColor, bool expected)
    {
        _mockPrinter.Setup(p => p.GetCapabilities("P1")).Returns(new PrinterCapabilities { SupportsColor = supportsColor });
        var job = new PrintJob { SelectedPrinterName = "P1", IsColor = true };
        _queue.Add(job);

        await CreateViewModel().PrintAllCommand.ExecuteAsync(null);

        Assert.Equal(expected, job.IsColor);
    }

    [Fact]
    public async Task PrintAll_RetriesRefusedJobsButNeverUncertainOnes()
    {
        var refused = new PrintJob { Status = PrintJobStatus.Error };
        var uncertain = new PrintJob { Status = PrintJobStatus.Unknown };
        var sent = new PrintJob { Status = PrintJobStatus.Submitted };
        foreach (var job in new[] { refused, uncertain, sent }) _queue.Add(job);

        await CreateViewModel().PrintAllCommand.ExecuteAsync(null);

        _mockEngine.Verify(e => e.PrintAsync(refused), Times.Once);
        _mockEngine.Verify(e => e.PrintAsync(uncertain), Times.Never);
        _mockEngine.Verify(e => e.PrintAsync(sent), Times.Never);
    }

    [Fact]
    public async Task RefreshPrinters_KeepsKnownPrintersInPlace()
    {
        // Replacing the collection or its items makes WPF clear every row's printer.
        var vm = CreateViewModel();
        await vm.RefreshPrintersCommand.ExecuteAsync(null);
        var collection = vm.Printers;
        var known = Assert.Single(vm.Printers);

        _mockPrinter.Setup(p => p.GetPrinters()).Returns(new[] { new Printer { Name = "P1" }, new Printer { Name = "USB" } });
        await vm.RefreshPrintersCommand.ExecuteAsync(null);

        Assert.Same(collection, vm.Printers);
        Assert.Same(known, vm.Printers[0]);
        Assert.Equal(new[] { "P1", "USB" }, vm.Printers.Select(p => p.Name));
    }

    [Fact]
    public void Settings_DefaultDuplexIsLoadedAndSaved()
    {
        var settings = new PrintSettings { DefaultDuplex = PrintDuplex.TwoSidedLongEdge };
        _mockSettings.Setup(s => s.Settings).Returns(settings);
        var vm = new SettingsViewModel(_mockSettings.Object, _mockLoc.Object, _mockPrinter.Object);
        Assert.Equal(PrintDuplex.TwoSidedLongEdge, vm.TempSettings.DefaultDuplex);

        vm.TempSettings.DefaultDuplex = PrintDuplex.TwoSidedShortEdge;
        vm.SaveCommand.Execute(null);

        Assert.Equal(PrintDuplex.TwoSidedShortEdge, settings.DefaultDuplex);
    }
}
