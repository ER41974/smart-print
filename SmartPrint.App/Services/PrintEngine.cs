using System;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Printing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Xps;
using PdfiumViewer;
using SmartPrint.Core.Interfaces;
using SmartPrint.Core.Models;
using SmartPrint.Core.Resources;
using SmartPrint.Core.Services;

// Resolve ambiguity for Image
using WpfImage = System.Windows.Controls.Image;
// Resolve ambiguity for PrintJobStatus (conflicts with System.Printing.PrintJobStatus)
using PrintJobStatus = SmartPrint.Core.Models.PrintJobStatus;

namespace SmartPrint.App.Services;

/// <summary>
/// Sends a job to an explicit printer. PDFs and images are printed directly;
/// Office documents are exported to a temporary PDF first, so every per-document
/// setting applies to every file type.
/// </summary>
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
            await Task.Run(() => EnsurePrinterExists(job));
            switch (job.Type)
            {
                case FileType.Pdf:
                    await Task.Run(() => PrintPdf(job));
                    break;
                case FileType.Image:
                    await RunStaAsync(() => PrintImage(job));
                    break;
                case FileType.Office:
                    await PrintOffice(job);
                    break;
                default:
                    throw new NotSupportedException(Strings.UnsupportedFormat);
            }
            job.Status = PrintJobStatus.Submitted;
            job.StatusMessage = Strings.SentToWindows;
            await Task.Run(() => RefreshStatus(job));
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
            var match = jobs.FirstOrDefault(item => item.Name == SpoolerName(job) &&
                (!job.SpoolerJobId.HasValue || item.JobIdentifier == job.SpoolerJobId));
            if (match == null)
            {
                job.SpoolerStatus = "NotObserved; physical outcome unknown";
            }
            else
            {
                job.SpoolerJobId = match.JobIdentifier;
                job.SpoolerStatus = match.JobStatus.ToString();
            }
        }
        catch (Exception ex)
        {
            job.SpoolerStatus = "Unavailable: " + ex.Message;
        }
    }

    /// <summary>Checks the settings against the driver without sending anything.</summary>
    public object Preview(PrintJob job)
    {
        using var server = new LocalPrintServer();
        using var queue = server.GetPrintQueue(job.SelectedPrinterName);
        var ticket = BuildTicket(job, queue, SheetLandscape(job));
        var caps = queue.GetPrintCapabilities(ticket);
        var area = caps.PageImageableArea
            ?? throw new NotSupportedException(Strings.PrintableAreaUnavailable);
        return new
        {
            printer = queue.FullName,
            copies = ticket.CopyCount,
            color = ticket.OutputColor.ToString(),
            quality = job.Quality.ToString(),
            // An Office document only reveals its orientation once exported.
            orientation = job.Type == FileType.Office && job.Orientation == PrintOrientation.Auto
                ? "Auto"
                : ticket.PageOrientation.ToString(),
            pagesPerSheet = job.PagesPerSheet,
            duplex = ticket.Duplexing?.ToString() ?? "OneSided (simplex-only driver)",
            paper = ticket.PageMediaSize?.PageMediaSizeName.ToString(),
            units = "1/96 inch",
            pageWidth = caps.OrientedPageMediaWidth,
            pageHeight = caps.OrientedPageMediaHeight,
            printableWidth = area.ExtentWidth,
            printableHeight = area.ExtentHeight,
            originX = area.OriginWidth,
            originY = area.OriginHeight,
            scaling = "Fit without cropping",
            physicalConfirmation = false
        };
    }

    private void EnsurePrinterExists(PrintJob job)
    {
        if (string.IsNullOrWhiteSpace(job.SelectedPrinterName))
            throw new InvalidOperationException(Strings.PrinterRequired);
        if (!_printerService.GetPrinters().Any(p => p.Name == job.SelectedPrinterName))
            throw new InvalidOperationException(string.Format(Strings.PrinterNotFound, job.SelectedPrinterName));
    }

    // The spooler shows this name; RefreshStatus uses it to find the job again.
    private static string SpoolerName(PrintJob job) => "SmartPrint-" + job.Id;

    // --- Settings ---

    /// <summary>Orientation of the (first) physical sheet, see <see cref="NUpLayout"/>.</summary>
    private static bool SheetLandscape(PrintJob job)
    {
        bool contentLandscape = false;
        if (job.Orientation == PrintOrientation.Auto)
        {
            contentLandscape = job.Type switch
            {
                FileType.Pdf => IsFirstPdfPageLandscape(job.FilePath),
                FileType.Image => IsImageLandscape(job.FilePath),
                _ => false
            };
        }
        return NUpLayout.ComputeGrid(job.PagesPerSheet, contentLandscape, job.Orientation).SheetLandscape;
    }

    private static bool IsFirstPdfPageLandscape(string path)
    {
        using var document = PdfDocument.Load(path);
        return IsLandscape(document.PageSizes[0]);
    }

    private static bool IsLandscape(System.Drawing.SizeF size) => size.Width > size.Height;

    private static bool IsImageLandscape(string path)
    {
        using var stream = File.OpenRead(path);
        // DelayCreation: read the dimensions without decoding the pixels.
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        return frame.PixelWidth > frame.PixelHeight;
    }

    /// <summary>
    /// Builds the ticket and has the driver validate it. A driver that would
    /// change a requested setting stops the job instead of printing something else.
    /// </summary>
    private static PrintTicket BuildTicket(PrintJob job, PrintQueue queue, bool landscape)
    {
        // Work on a clone so the printer's own profile is never modified.
        var defaultTicket = queue.UserPrintTicket ?? queue.DefaultPrintTicket;
        var ticket = defaultTicket.Clone();
        var caps = queue.GetPrintCapabilities();

        ticket.PageOrientation = landscape ? PageOrientation.Landscape : PageOrientation.Portrait;
        ticket.CopyCount = job.Copies;
        ticket.OutputColor = job.IsColor ? OutputColor.Color : OutputColor.Monochrome;
        ticket.Duplexing = job.Duplex switch
        {
            PrintDuplex.TwoSidedLongEdge => Duplexing.TwoSidedLongEdge,
            PrintDuplex.TwoSidedShortEdge => Duplexing.TwoSidedShortEdge,
            _ => Duplexing.OneSided
        };
        if (job.Duplex != PrintDuplex.OneSided && !caps.DuplexingCapability.Contains(ticket.Duplexing.Value))
            throw new NotSupportedException(Strings.DuplexUnsupported);

        ApplyQuality(ticket, caps, job.Quality);

        var validated = queue.MergeAndValidatePrintTicket(defaultTicket, ticket).ValidatedPrintTicket;
        var gdi = new PrinterSettings { PrinterName = job.SelectedPrinterName };
        if (!gdi.IsValid)
            throw new InvalidOperationException(string.Format(Strings.PrinterNotFound, job.SelectedPrinterName));

        PrintDuplex? reportedDuplex = validated.Duplexing switch
        {
            Duplexing.OneSided => PrintDuplex.OneSided,
            Duplexing.TwoSidedLongEdge => PrintDuplex.TwoSidedLongEdge,
            Duplexing.TwoSidedShortEdge => PrintDuplex.TwoSidedShortEdge,
            null => null,
            _ => throw new NotSupportedException(Strings.DriverChangedSettings)
        };
        if (validated.CopyCount != ticket.CopyCount || validated.PageOrientation != ticket.PageOrientation ||
            validated.OutputColor != ticket.OutputColor ||
            !DriverSettingsValidation.DuplexMatches(job.Duplex, reportedDuplex, gdi.CanDuplex))
            throw new NotSupportedException(Strings.DriverChangedSettings);
        return validated;
    }

    /// <summary>
    /// Prefers the driver's semantic output quality, and also picks a page
    /// resolution when several are exposed. "Default" leaves the driver untouched.
    /// </summary>
    private static void ApplyQuality(PrintTicket ticket, PrintCapabilities caps, PrintQuality quality)
    {
        if (quality == PrintQuality.Default) return;

        var outputQuality = quality switch
        {
            PrintQuality.Draft => OutputQuality.Draft,
            PrintQuality.High => OutputQuality.High,
            _ => OutputQuality.Normal
        };
        if (caps.OutputQualityCapability.Contains(outputQuality))
            ticket.OutputQuality = outputQuality;

        var resolutions = caps.PageResolutionCapability
            .Where(r => r.X.HasValue)
            .OrderBy(r => r.X!.Value)
            .ToList();
        if (QualityLevels.PickIndex(quality, resolutions.Count) is { } index)
            ticket.PageResolution = resolutions[index];
    }

    /// <summary>
    /// GDI counterpart of <see cref="ApplyQuality"/>: the matching standard kind
    /// when the driver exposes it, otherwise the lowest, middle or highest DPI.
    /// </summary>
    private static PrinterResolution? PickPdfResolution(PrinterSettings settings, PrintQuality quality)
    {
        if (quality == PrintQuality.Default) return null;

        var all = settings.PrinterResolutions.Cast<PrinterResolution>().ToList();
        var kind = quality switch
        {
            PrintQuality.Draft => PrinterResolutionKind.Draft,
            PrintQuality.High => PrinterResolutionKind.High,
            _ => PrinterResolutionKind.Medium
        };
        if (all.FirstOrDefault(r => r.Kind == kind) is { } standard) return standard;

        var byDpi = all
            .Where(r => r.Kind == PrinterResolutionKind.Custom && r.X > 0)
            .OrderBy(r => r.X)
            .ToList();
        return QualityLevels.PickIndex(quality, byDpi.Count) is { } index ? byDpi[index] : null;
    }

    // --- PDF ---

    private void PrintPdf(PrintJob job)
    {
        try
        {
            Preview(job);

            using var document = PdfDocument.Load(job.FilePath);
            var grid = NUpLayout.ComputeGrid(
                job.PagesPerSheet, IsLandscape(document.PageSizes[0]), job.Orientation);
            bool useNUp = job.PagesPerSheet > 1;

            using var printDocument = document.CreatePrintDocument(new PdfPrintSettings(
                PdfPrintMode.ShrinkToMargin,
                useNUp
                    ? new PdfPrintMultiplePages(grid.Columns, grid.Rows, System.Windows.Forms.Orientation.Horizontal, 8f)
                    : null));

            var settings = printDocument.PrinterSettings;
            settings.PrinterName = job.SelectedPrinterName;
            if (!settings.IsValid)
                throw new InvalidOperationException(string.Format(Strings.PrinterNotFound, job.SelectedPrinterName));
            settings.Copies = (short)job.Copies;
            printDocument.DocumentName = SpoolerName(job);

            if (settings.CanDuplex)
            {
                settings.Duplex = job.Duplex switch
                {
                    PrintDuplex.TwoSidedLongEdge => Duplex.Vertical,
                    PrintDuplex.TwoSidedShortEdge => Duplex.Horizontal,
                    _ => Duplex.Simplex
                };
            }
            else if (job.Duplex != PrintDuplex.OneSided)
            {
                throw new NotSupportedException(Strings.DuplexUnsupported);
            }

            var resolution = PickPdfResolution(settings, job.Quality);

            // N-up uses one sheet orientation throughout. Otherwise Auto follows
            // each page, so mixed portrait/landscape documents print correctly.
            bool Landscape(int page) =>
                !useNUp && job.Orientation == PrintOrientation.Auto
                    ? IsLandscape(document.PageSizes[Math.Min(page, document.PageCount - 1)])
                    : grid.SheetLandscape;

            void Apply(PageSettings page, int index)
            {
                page.Landscape = Landscape(index);
                page.Color = job.IsColor;
                if (resolution != null) page.PrinterResolution = resolution;
            }

            Apply(printDocument.DefaultPageSettings, 0);
            int pageIndex = 0;
            // Runs after PdfiumViewer's own handler and overrides its
            // driver-dependent orientation detection.
            printDocument.QueryPageSettings += (_, e) => Apply(e.PageSettings, pageIndex++);

            job.DispatchStarted = true;
            printDocument.Print();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"PDF: {ex.Message}", ex);
        }
    }

    // --- Images ---

    private static void PrintImage(PrintJob job)
    {
        try
        {
            using var server = new LocalPrintServer();
            using var queue = server.GetPrintQueue(job.SelectedPrinterName);

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(job.FilePath);
            bitmap.EndInit();
            bitmap.Freeze();

            bool imageLandscape = bitmap.PixelWidth > bitmap.PixelHeight;
            var grid = NUpLayout.ComputeGrid(job.PagesPerSheet, imageLandscape, job.Orientation);

            var ticket = BuildTicket(job, queue, grid.SheetLandscape);
            var caps = queue.GetPrintCapabilities(ticket);
            var area = caps.PageImageableArea
                ?? throw new NotSupportedException(Strings.PrintableAreaUnavailable);
            double pageWidth = caps.OrientedPageMediaWidth
                ?? throw new NotSupportedException(Strings.PrintableAreaUnavailable);
            double pageHeight = caps.OrientedPageMediaHeight
                ?? throw new NotSupportedException(Strings.PrintableAreaUnavailable);

            // Some drivers ignore the orientation when reporting dimensions.
            if (grid.SheetLandscape != pageWidth > pageHeight)
                (pageWidth, pageHeight) = (pageHeight, pageWidth);

            // Rotate only when the image does not match its grid cell
            // (never in Auto mode, where the cell follows the image).
            bool cellLandscape = area.ExtentWidth / grid.Columns > area.ExtentHeight / grid.Rows;
            ImageSource source = bitmap;
            if (imageLandscape != cellLandscape)
            {
                var rotated = new TransformedBitmap(bitmap, new RotateTransform(90));
                rotated.Freeze();
                source = rotated;
            }

            var cells = new UniformGrid
            {
                Rows = grid.Rows,
                Columns = grid.Columns,
                Width = area.ExtentWidth,
                Height = area.ExtentHeight
            };
            double gap = job.PagesPerSheet > 1 ? 4 : 0;
            for (int i = 0; i < grid.Rows * grid.Columns; i++)
            {
                cells.Children.Add(new WpfImage
                {
                    Source = source,
                    Stretch = Stretch.Uniform,
                    Margin = new System.Windows.Thickness(gap)
                });
            }

            var page = new FixedPage { Width = pageWidth, Height = pageHeight };
            FixedPage.SetLeft(cells, area.OriginWidth);
            FixedPage.SetTop(cells, area.OriginHeight);
            page.Children.Add(cells);

            var pageContent = new PageContent();
            ((IAddChild)pageContent).AddChild(page);
            var document = new FixedDocument();
            document.DocumentPaginator.PageSize = new System.Windows.Size(pageWidth, pageHeight);
            document.Pages.Add(pageContent);

            var writer = PrintQueue.CreateXpsDocumentWriter(queue);
            queue.CurrentJobSettings.Description = SpoolerName(job);
            job.DispatchStarted = true;
            writer.Write(document.DocumentPaginator, ticket);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Image: {ex.Message}", ex);
        }
    }

    // --- Office ---

    /// <summary>
    /// Office only exports to PDF; it never selects or drives a printer. The PDF
    /// path then applies copies, colour, duplex, quality and pages per sheet.
    /// </summary>
    private async Task PrintOffice(PrintJob job)
    {
        var folder = Path.Combine(Path.GetTempPath(), "SmartPrint-" + Guid.NewGuid());
        Directory.CreateDirectory(folder);
        try
        {
            var pdf = Path.Combine(folder, "document.pdf");
            await RunStaAsync(() => ExportOfficeToPdf(job.FilePath, pdf));

            var exported = new PrintJob
            {
                Id = job.Id,
                FilePath = pdf,
                Type = FileType.Pdf,
                SelectedPrinterName = job.SelectedPrinterName,
                Copies = job.Copies,
                IsColor = job.IsColor,
                Quality = job.Quality,
                Orientation = job.Orientation,
                Duplex = job.Duplex,
                PagesPerSheet = job.PagesPerSheet
            };
            try { await Task.Run(() => PrintPdf(exported)); }
            finally { job.DispatchStarted = exported.DispatchStarted; }
        }
        finally
        {
            // A locked temporary file must not turn a sent job into a failure.
            try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static void ExportOfficeToPdf(string path, string pdf)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var progId = extension switch
        {
            ".docx" or ".doc" => "Word.Application",
            ".xlsx" or ".xls" => "Excel.Application",
            ".pptx" or ".ppt" => "PowerPoint.Application",
            _ => throw new NotSupportedException(Strings.UnsupportedFormat)
        };
        var type = Type.GetTypeFromProgID(progId)
            ?? throw new NotSupportedException(Strings.OfficeNotInstalled);

        dynamic? app = null;
        dynamic? document = null;
        try
        {
            app = Activator.CreateInstance(type)!;
            app.AutomationSecurity = 3; // msoAutomationSecurityForceDisable
            switch (progId)
            {
                case "Word.Application":
                    app.Visible = false;
                    app.DisplayAlerts = 0; // wdAlertsNone
                    app.Options.UpdateLinksAtOpen = false;
                    // An empty password makes a protected file fail instead of prompting.
                    document = app.Documents.Open(FileName: path, ConfirmConversions: false, ReadOnly: true,
                        AddToRecentFiles: false, PasswordDocument: "", Visible: false);
                    document.ExportAsFixedFormat(OutputFileName: pdf, ExportFormat: 17, OpenAfterExport: false);
                    break;
                case "Excel.Application":
                    app.Visible = false;
                    app.DisplayAlerts = false;
                    app.EnableEvents = false;
                    document = app.Workbooks.Open(Filename: path, UpdateLinks: 0, ReadOnly: true,
                        IgnoreReadOnlyRecommended: true, AddToMru: false);
                    document.ExportAsFixedFormat(Type: 0, Filename: pdf, OpenAfterPublish: false);
                    break;
                default:
                    document = app.Presentations.Open(FileName: path, ReadOnly: -1, Untitled: 0, WithWindow: 0);
                    // ppSaveAsPDF = 32. ExportAsFixedFormat needs a typed PrintRange
                    // argument that late binding cannot supply.
                    document.SaveAs(pdf, 32);
                    break;
            }
        }
        catch (Exception ex) when (ex is not NotSupportedException)
        {
            throw new InvalidOperationException(string.Format(Strings.OfficeExportFailed, ex.Message), ex);
        }
        finally
        {
            if (document != null)
            {
                try
                {
                    if (progId == "PowerPoint.Application") document.Close();
                    else document.Close(SaveChanges: 0);
                }
                catch { }
                try { Marshal.FinalReleaseComObject(document); } catch { }
            }
            if (app != null)
            {
                try { app.Quit(); } catch { }
                try { Marshal.FinalReleaseComObject(app); } catch { }
            }
        }
    }

    /// <summary>WPF imaging and Office automation both require an STA thread.</summary>
    private static Task RunStaAsync(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                action();
                completion.SetResult();
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }
}
