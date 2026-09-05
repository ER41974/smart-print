using System;
using System.Drawing.Printing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Printing;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Xps;
using PdfiumViewer;
using SmartPrint.Core.Interfaces;
using SmartPrint.Core.Models;

// Resolve ambiguity for Image
using NativeImage = System.Drawing.Image;
using WpfImage = System.Windows.Controls.Image;
// Resolve ambiguity for PrintJobStatus (conflicts with System.Printing.PrintJobStatus)
using PrintJobStatus = SmartPrint.Core.Models.PrintJobStatus;

namespace SmartPrint.App.Services;

public class PrintEngine : IPrintEngine, IPrintStatusObserver, IPrintPreflight
{
    private readonly IPrinterService _printerService;

    public PrintEngine(IPrinterService printerService)
    {
        _printerService = printerService;
    }

    public async Task PrintAsync(PrintJob job)
    {
        job.Status = PrintJobStatus.Printing;
        job.StatusMessage = string.Empty;

        try
        {
            if (string.IsNullOrWhiteSpace(job.SelectedPrinterName) ||
                !_printerService.GetPrinters().Any(p => p.Name == job.SelectedPrinterName))
                throw new InvalidOperationException("An exact installed printer is required.");
            if (job.Quality != PrintQuality.Default)
                throw new NotSupportedException("Only default quality is verified.");
            switch (job.Type)
            {
                case FileType.Pdf:
                    await PrintPdf(job);
                    break;
                case FileType.Image:
                    await PrintImage(job);
                    break;
                case FileType.Office:
                    await PrintOffice(job);
                    break;
                default:
                    throw new NotSupportedException("File type not supported.");
            }
            job.Status = PrintJobStatus.Submitted;
            job.StatusMessage = "Sent to Windows. Physical printing is not confirmed.";
            RefreshStatus(job);
        }
        catch (Exception ex)
        {
            job.Status = PrintJobStatus.Error;
            job.StatusMessage = ex.Message;
        }
    }

    public Task CancelAsync(PrintJob job)
    {
        throw new NotSupportedException("Cancellation after dispatch cannot be confirmed.");
    }

    public void RefreshStatus(PrintJob job)
    {
        try
        {
            using var server = new LocalPrintServer();
            using var queue = server.GetPrintQueue(job.SelectedPrinterName);
            queue.Refresh();
            using var jobs = queue.GetPrintJobInfoCollection();
            var match = jobs.FirstOrDefault(item => item.Name == "SmartPrint-" + job.Id &&
                (!job.SpoolerJobId.HasValue || item.JobIdentifier == job.SpoolerJobId));
            if (match == null) job.SpoolerStatus = "NotObserved; physical outcome unknown";
            else
            {
                job.SpoolerJobId = match.JobIdentifier;
                job.SpoolerStatus = match.JobStatus.ToString();
            }
        }
        catch (Exception ex) { job.SpoolerStatus = "Unavailable: " + ex.Message; }
    }

    private static PrintTicket BuildTicket(PrintJob job, PrintQueue queue)
    {
        // Clone du ticket pour éviter de corrompre le profil de l'imprimante
        var defaultTicket = queue.UserPrintTicket ?? queue.DefaultPrintTicket;
        var ticket = defaultTicket.Clone();

        ticket.PageOrientation = job.Orientation == PrintOrientation.Landscape
            ? PageOrientation.Landscape
            : PageOrientation.Portrait;
        ticket.CopyCount = job.Copies;
        ticket.OutputColor = job.IsColor ? OutputColor.Color : OutputColor.Monochrome;

        var capsBase = queue.GetPrintCapabilities();
        var requestedDuplex = job.Duplex switch
        {
            PrintDuplex.TwoSidedLongEdge => Duplexing.TwoSidedLongEdge,
            PrintDuplex.TwoSidedShortEdge => Duplexing.TwoSidedShortEdge,
            _ => Duplexing.OneSided
        };
        if (job.Duplex != PrintDuplex.OneSided && !capsBase.DuplexingCapability.Contains(requestedDuplex))
            throw new NotSupportedException("Requested duplex is not supported.");

        if (capsBase.DuplexingCapability.Contains(Duplexing.TwoSidedLongEdge) && job.Duplex == PrintDuplex.TwoSidedLongEdge)
            ticket.Duplexing = Duplexing.TwoSidedLongEdge;
        else if (capsBase.DuplexingCapability.Contains(Duplexing.TwoSidedShortEdge) && job.Duplex == PrintDuplex.TwoSidedShortEdge)
            ticket.Duplexing = Duplexing.TwoSidedShortEdge;
        else
            ticket.Duplexing = Duplexing.OneSided;

        var validation = queue.MergeAndValidatePrintTicket(defaultTicket, ticket);
        var validated = validation.ValidatedPrintTicket;
        var gdi = new PrinterSettings { PrinterName = job.SelectedPrinterName };
        if (!gdi.IsValid) throw new InvalidOperationException("Invalid selected printer.");
        PrintDuplex? reportedDuplex = validated.Duplexing switch
        {
            Duplexing.OneSided => PrintDuplex.OneSided,
            Duplexing.TwoSidedLongEdge => PrintDuplex.TwoSidedLongEdge,
            Duplexing.TwoSidedShortEdge => PrintDuplex.TwoSidedShortEdge,
            null => null,
            _ => throw new NotSupportedException("Unrecognized duplex response from the driver.")
        };
        if (validated.CopyCount != ticket.CopyCount || validated.PageOrientation != ticket.PageOrientation ||
            validated.OutputColor != ticket.OutputColor ||
            !SmartPrint.Core.Services.DriverSettingsValidation.DuplexMatches(job.Duplex, reportedDuplex, gdi.CanDuplex))
            throw new NotSupportedException("The driver changed requested settings; printing was refused.");
        return validated;
    }

    public object Preview(PrintJob job)
    {
        using var server = new LocalPrintServer();
        using var queue = server.GetPrintQueue(job.SelectedPrinterName);
        var ticket = BuildTicket(job, queue);
        var caps = queue.GetPrintCapabilities(ticket);
        var area = caps.PageImageableArea ?? throw new NotSupportedException("Printable area is unavailable.");
        return new { printer = queue.FullName, copies = ticket.CopyCount, color = ticket.OutputColor.ToString(),
            orientation = ticket.PageOrientation.ToString(), duplex = ticket.Duplexing?.ToString() ?? "OneSided (simplex-only driver)",
            paper = ticket.PageMediaSize?.PageMediaSizeName.ToString(), units = "1/96 inch",
            pageWidth = caps.OrientedPageMediaWidth, pageHeight = caps.OrientedPageMediaHeight,
            printableWidth = area.ExtentWidth, printableHeight = area.ExtentHeight,
            originX = area.OriginWidth, originY = area.OriginHeight, scaling = "Fit without cropping",
            physicalConfirmation = false };
    }

    private async Task PrintPdf(PrintJob job)
    {
        Preview(job);
        await Task.Run(() =>
        {
            try
            {
                using var document = PdfDocument.Load(job.FilePath);
                using var printDocument = document.CreatePrintDocument(PdfPrintMode.ShrinkToMargin);

                printDocument.PrinterSettings.PrinterName = job.SelectedPrinterName;
                printDocument.PrinterSettings.Copies = (short)job.Copies;
                printDocument.DocumentName = "SmartPrint-" + job.Id;
                if (!printDocument.PrinterSettings.IsValid) throw new InvalidOperationException("Invalid printer.");
                if (job.Duplex != PrintDuplex.OneSided && !printDocument.PrinterSettings.CanDuplex)
                    throw new NotSupportedException("Requested duplex is not supported.");

                // Add Duplex logic with capability checking
                if (printDocument.PrinterSettings.CanDuplex)
                {
                    if (job.Duplex == PrintDuplex.TwoSidedLongEdge)
                        printDocument.PrinterSettings.Duplex = Duplex.Vertical;
                    else if (job.Duplex == PrintDuplex.TwoSidedShortEdge)
                        printDocument.PrinterSettings.Duplex = Duplex.Horizontal;
                    else
                        printDocument.PrinterSettings.Duplex = Duplex.Simplex;
                }

                printDocument.DefaultPageSettings.Landscape = job.Orientation == PrintOrientation.Landscape;

                // Force orientation on each page via QueryPageSettings event
                printDocument.QueryPageSettings += (s, e) =>
                {
                    e.PageSettings.Landscape = job.Orientation == PrintOrientation.Landscape;
                };

                if (job.IsColor)
                {
                    printDocument.DefaultPageSettings.Color = true;
                }
                else
                {
                    printDocument.DefaultPageSettings.Color = false;
                }

                printDocument.Print();
            }
            catch (Exception ex)
            {
                throw new Exception($"PDF Print Error: {ex.Message}", ex);
            }
        });
    }

    private async Task PrintImage(PrintJob job)
    {
        await Task.Run(() =>
        {
            Exception? error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    using var server = new LocalPrintServer();
                    var queue = server.GetPrintQueue(job.SelectedPrinterName);

                    var ticket = BuildTicket(job, queue);
                    var caps = queue.GetPrintCapabilities(ticket);
                    var area = caps.PageImageableArea ?? throw new NotSupportedException("Printable area is unavailable.");

                    double pageWidth = caps.OrientedPageMediaWidth ?? throw new NotSupportedException("Paper width is unavailable.");
                    double pageHeight = caps.OrientedPageMediaHeight ?? throw new NotSupportedException("Paper height is unavailable.");

                    // Forcer l'inversion des dimensions selon l'orientation désirée
                    if (job.Orientation == PrintOrientation.Landscape && pageWidth < pageHeight)
                    {
                        (pageWidth, pageHeight) = (pageHeight, pageWidth);
                    }
                    else if (job.Orientation == PrintOrientation.Portrait && pageWidth > pageHeight)
                    {
                        (pageWidth, pageHeight) = (pageHeight, pageWidth);
                    }

                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.UriSource = new Uri(job.FilePath);
                    bitmap.EndInit();
                    bitmap.Freeze();

                    ImageSource imageSource = bitmap;

                    // Auto-rotate image to match requested orientation
                    bool isImageLandscape = bitmap.PixelWidth > bitmap.PixelHeight;
                    bool isRequestedLandscape = job.Orientation == PrintOrientation.Landscape;

                    if (isImageLandscape != isRequestedLandscape)
                    {
                        var transformed = new TransformedBitmap();
                        transformed.BeginInit();
                        transformed.Source = bitmap;
                        transformed.Transform = new RotateTransform(90);
                        transformed.EndInit();
                        transformed.Freeze();
                        imageSource = transformed;
                    }

                    var fixedDoc = new FixedDocument();
                    var fixedPage = new FixedPage
                    {
                        Width = pageWidth,
                        Height = pageHeight
                    };

                    fixedDoc.DocumentPaginator.PageSize = new System.Windows.Size(pageWidth, pageHeight);

                    var image = new System.Windows.Controls.Image
                    {
                        Source = imageSource,
                        Stretch = Stretch.Uniform,
                        Width = area.ExtentWidth,
                        Height = area.ExtentHeight
                    };

                    fixedDoc.DocumentPaginator.PageSize = new System.Windows.Size(pageWidth, pageHeight);



                    FixedPage.SetLeft(image, area.OriginWidth);
                    FixedPage.SetTop(image, area.OriginHeight);
                    fixedPage.Children.Add(image);

                    var pageContent = new PageContent();
                    ((IAddChild)pageContent).AddChild(fixedPage);
                    fixedDoc.Pages.Add(pageContent);

                    var writer = PrintQueue.CreateXpsDocumentWriter(queue);
                    queue.CurrentJobSettings.Description = "SmartPrint-" + job.Id;
                    writer.Write(fixedDoc.DocumentPaginator, ticket);
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (error != null)
            {
                throw new Exception($"Image Print Error: {error.Message}", error);
            }
        });
    }

    private async Task PrintOffice(PrintJob job)
    {
        // Office only exports; it never selects or sends to a printer.
        var folder = Path.Combine(Path.GetTempPath(), "SmartPrint-" + Guid.NewGuid());
        Directory.CreateDirectory(folder);
        var pdf = Path.Combine(folder, "document.pdf");
        try
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                dynamic? app = null;
                dynamic? document = null;
                try
                {
                    var extension = Path.GetExtension(job.FilePath).ToLowerInvariant();
                    var progId = extension switch
                    {
                        ".docx" => "Word.Application",
                        ".xlsx" => "Excel.Application",
                        ".pptx" => "PowerPoint.Application",
                        _ => throw new NotSupportedException("Export this Office format to PDF first.")
                    };
                    var type = Type.GetTypeFromProgID(progId) ?? throw new NotSupportedException("Microsoft Office is not installed. Export to PDF first.");
                    app = Activator.CreateInstance(type)!;
                    app.AutomationSecurity = 3; // msoAutomationSecurityForceDisable
                    if (extension == ".docx")
                    {
                        app.Visible = false;
                        app.DisplayAlerts = 0;
                        app.Options.UpdateLinksAtOpen = false;
                        document = app.Documents.Open(FileName: job.FilePath, ReadOnly: true, AddToRecentFiles: false, Visible: false);
                        document.ExportAsFixedFormat(OutputFileName: pdf, ExportFormat: 17, OpenAfterExport: false);
                    }
                    else if (extension == ".xlsx")
                    {
                        app.Visible = false;
                        app.DisplayAlerts = false;
                        app.EnableEvents = false;
                        document = app.Workbooks.Open(Filename: job.FilePath, UpdateLinks: 0, ReadOnly: true, IgnoreReadOnlyRecommended: true, AddToMru: false);
                        document.ExportAsFixedFormat(Type: 0, Filename: pdf, OpenAfterPublish: false);
                    }
                    else
                    {
                        document = app.Presentations.Open(FileName: job.FilePath, ReadOnly: -1, Untitled: 0, WithWindow: 0);
                        document.ExportAsFixedFormat(Path: pdf, FixedFormatType: 2);
                    }
                    completion.SetResult();
                }
                catch (Exception ex) { completion.SetException(ex); }
                finally
                {
                    if (document != null)
                    {
                        try
                        {
                            if (Path.GetExtension(job.FilePath).Equals(".pptx", StringComparison.OrdinalIgnoreCase)) document.Close();
                            else document.Close(SaveChanges: 0);
                        }
                        catch { }
                        try { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(document); } catch { }
                    }
                    if (app != null)
                    {
                        try { app.Quit(); } catch { }
                        try { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(app); } catch { }
                    }
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            await completion.Task;
            var exported = new PrintJob { Id = job.Id, FilePath = pdf, Type = FileType.Pdf,
                SelectedPrinterName = job.SelectedPrinterName, Copies = job.Copies, IsColor = job.IsColor,
                Quality = job.Quality, Orientation = job.Orientation, Duplex = job.Duplex };
            await PrintPdf(exported);
        }
        finally
        {
            if (File.Exists(pdf)) File.Delete(pdf);
            if (Directory.Exists(folder)) Directory.Delete(folder);
        }
    }
}
