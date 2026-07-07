using System;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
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
using SmartPrint.Core.Services;

// Resolve ambiguity for Image
using NativeImage = System.Drawing.Image;
using WpfImage = System.Windows.Controls.Image;
// Resolve ambiguity for PrintJobStatus (conflicts with System.Printing.PrintJobStatus)
using PrintJobStatus = SmartPrint.Core.Models.PrintJobStatus;

namespace SmartPrint.App.Services;

public class PrintEngine : IPrintEngine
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
            job.Status = PrintJobStatus.Completed;
        }
        catch (Exception ex)
        {
            job.Status = PrintJobStatus.Error;
            job.StatusMessage = ex.Message;
        }
    }

    public Task CancelAsync(PrintJob job)
    {
        return Task.CompletedTask;
    }

    private async Task PrintPdf(PrintJob job)
    {
        await Task.Run(() =>
        {
            try
            {
                using var document = PdfDocument.Load(job.FilePath);

                bool IsPageLandscape(int index)
                {
                    var size = document.PageSizes[index % document.PageCount];
                    return size.Width > size.Height;
                }

                bool ForcedLandscape() => job.Orientation == PrintOrientation.Landscape;

                // N-up: PdfiumViewer lays out the grid; we choose the grid and the
                // sheet orientation (its own auto-orientation is disabled in this mode).
                var grid = NUpLayout.ComputeGrid(job.PagesPerSheet, IsPageLandscape(0), job.Orientation);
                bool useNUp = job.PagesPerSheet > 1;

                var pdfPrintSettings = new PdfPrintSettings(
                    PdfPrintMode.CutMargin,
                    useNUp
                        ? new PdfPrintMultiplePages(grid.Columns, grid.Rows, System.Windows.Forms.Orientation.Horizontal, 8f)
                        : null);

                using var printDocument = document.CreatePrintDocument(pdfPrintSettings);

                if (!string.IsNullOrWhiteSpace(job.SelectedPrinterName))
                {
                    printDocument.PrinterSettings.PrinterName = job.SelectedPrinterName;
                }

                if (!printDocument.PrinterSettings.IsValid)
                {
                    throw new InvalidOperationException(
                        string.Format(SmartPrint.Core.Resources.Strings.PrinterNotFound, job.SelectedPrinterName));
                }

                printDocument.PrinterSettings.Copies = (short)job.Copies;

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

                // Quality: pick a printer resolution matching the requested level.
                // "Default" leaves the driver's own setting untouched.
                var resolution = PickPdfResolution(printDocument.PrinterSettings, job.Quality);
                if (resolution != null)
                {
                    printDocument.DefaultPageSettings.PrinterResolution = resolution;
                }

                // Orientation:
                //  - N-up: constant sheet orientation chosen by NUpLayout.
                //  - Auto: each page keeps its native orientation (from the PDF page dimensions),
                //    so mixed portrait/landscape documents print correctly.
                //  - Portrait/Landscape: the user's explicit choice wins for every page.
                // The QueryPageSettings handler runs after PdfiumViewer's internal one,
                // so this assignment overrides its driver-dependent auto-detection.
                bool SheetLandscape(int index) =>
                    useNUp ? grid.SheetLandscape
                    : job.Orientation == PrintOrientation.Auto ? IsPageLandscape(index)
                    : ForcedLandscape();

                printDocument.DefaultPageSettings.Landscape = SheetLandscape(0);
                printDocument.DefaultPageSettings.Color = job.IsColor;

                int pageIndex = 0;
                printDocument.QueryPageSettings += (s, e) =>
                {
                    e.PageSettings.Landscape = SheetLandscape(pageIndex);
                    e.PageSettings.Color = job.IsColor;
                    if (resolution != null)
                    {
                        e.PageSettings.PrinterResolution = resolution;
                    }
                    pageIndex++;
                };

                printDocument.Print();
            }
            catch (Exception ex)
            {
                throw new Exception($"PDF Print Error: {ex.Message}", ex);
            }
        });
    }

    /// <summary>
    /// Maps Draft/Normal/High to one of the driver's resolutions: the matching
    /// standard kind when the driver exposes it, otherwise the lowest, middle
    /// or highest DPI it offers. Returns null for Default (driver setting kept)
    /// or when the driver gives us nothing usable.
    /// </summary>
    private static PrinterResolution? PickPdfResolution(PrinterSettings settings, PrintQuality quality)
    {
        if (quality == PrintQuality.Default) return null;

        try
        {
            var all = settings.PrinterResolutions.Cast<PrinterResolution>().ToList();

            var kind = quality switch
            {
                PrintQuality.Draft => PrinterResolutionKind.Draft,
                PrintQuality.High => PrinterResolutionKind.High,
                _ => PrinterResolutionKind.Medium
            };
            var standard = all.FirstOrDefault(r => r.Kind == kind);
            if (standard != null) return standard;

            var customByDpi = all
                .Where(r => r.Kind == PrinterResolutionKind.Custom && r.X > 0)
                .OrderBy(r => r.X)
                .ToList();
            var index = QualityLevels.PickIndex(quality, customByDpi.Count);
            return index != null ? customByDpi[index.Value] : null;
        }
        catch
        {
            return null;
        }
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
                    // Fall back to the system default printer when none is selected for this job
                    var queue = string.IsNullOrWhiteSpace(job.SelectedPrinterName)
                        ? LocalPrintServer.GetDefaultPrintQueue()
                        : server.GetPrintQueue(job.SelectedPrinterName);

                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.UriSource = new Uri(job.FilePath);
                    bitmap.EndInit();
                    bitmap.Freeze();

                    // Orientation: Auto follows the image's own shape; Portrait/Landscape is forced.
                    // With several copies per sheet, NUpLayout picks the sheet orientation
                    // so that each grid cell matches the image shape.
                    bool isImageLandscape = bitmap.PixelWidth > bitmap.PixelHeight;
                    var grid = NUpLayout.ComputeGrid(job.PagesPerSheet, isImageLandscape, job.Orientation);
                    bool isRequestedLandscape = grid.SheetLandscape;

                    // Clone du ticket pour éviter de corrompre le profil de l'imprimante
                    var defaultTicket = queue.UserPrintTicket ?? queue.DefaultPrintTicket;
                    var ticket = defaultTicket.Clone();

                    ticket.PageOrientation = isRequestedLandscape
                        ? PageOrientation.Landscape
                        : PageOrientation.Portrait;
                    ticket.CopyCount = job.Copies;
                    ticket.OutputColor = job.IsColor ? OutputColor.Color : OutputColor.Monochrome;

                    var capsBase = queue.GetPrintCapabilities();

                    if (capsBase.DuplexingCapability.Contains(Duplexing.TwoSidedLongEdge) && job.Duplex == PrintDuplex.TwoSidedLongEdge)
                        ticket.Duplexing = Duplexing.TwoSidedLongEdge;
                    else if (capsBase.DuplexingCapability.Contains(Duplexing.TwoSidedShortEdge) && job.Duplex == PrintDuplex.TwoSidedShortEdge)
                        ticket.Duplexing = Duplexing.TwoSidedShortEdge;
                    else
                        ticket.Duplexing = Duplexing.OneSided;

                    // Quality: prefer the driver's semantic output quality; also pick
                    // a page resolution when several are exposed. Default = untouched.
                    if (job.Quality != PrintQuality.Default)
                    {
                        var outputQuality = job.Quality switch
                        {
                            PrintQuality.Draft => OutputQuality.Draft,
                            PrintQuality.High => OutputQuality.High,
                            _ => OutputQuality.Normal
                        };
                        if (capsBase.OutputQualityCapability.Contains(outputQuality))
                        {
                            ticket.OutputQuality = outputQuality;
                        }

                        var sortedResolutions = capsBase.PageResolutionCapability
                            .Where(r => r.X.HasValue)
                            .OrderBy(r => r.X!.Value)
                            .ToList();
                        var index = QualityLevels.PickIndex(job.Quality, sortedResolutions.Count);
                        if (index != null)
                        {
                            ticket.PageResolution = sortedResolutions[index.Value];
                        }
                    }

                    var caps = queue.GetPrintCapabilities(ticket);

                    double pageWidth = caps.OrientedPageMediaWidth ?? 816;
                    double pageHeight = caps.OrientedPageMediaHeight ?? 1056;

                    // Forcer l'inversion des dimensions selon l'orientation désirée
                    if (isRequestedLandscape && pageWidth < pageHeight)
                    {
                        (pageWidth, pageHeight) = (pageHeight, pageWidth);
                    }
                    else if (!isRequestedLandscape && pageWidth > pageHeight)
                    {
                        (pageWidth, pageHeight) = (pageHeight, pageWidth);
                    }

                    ImageSource imageSource = bitmap;

                    // Rotate the image only when its shape does not match its grid cell
                    // (never happens in Auto mode: the cell follows the image)
                    double slotWidth = pageWidth / grid.Columns;
                    double slotHeight = pageHeight / grid.Rows;
                    bool slotLandscape = slotWidth > slotHeight;

                    if (isImageLandscape != slotLandscape)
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

                    System.Windows.FrameworkElement content;
                    if (job.PagesPerSheet > 1)
                    {
                        // Several copies of the same image, one per grid cell
                        var uniformGrid = new System.Windows.Controls.Primitives.UniformGrid
                        {
                            Rows = grid.Rows,
                            Columns = grid.Columns,
                            Width = pageWidth,
                            Height = pageHeight
                        };
                        for (int i = 0; i < grid.Rows * grid.Columns; i++)
                        {
                            uniformGrid.Children.Add(new WpfImage
                            {
                                Source = imageSource,
                                Stretch = Stretch.Uniform,
                                Margin = new System.Windows.Thickness(4)
                            });
                        }
                        content = uniformGrid;
                    }
                    else
                    {
                        content = new WpfImage
                        {
                            Source = imageSource,
                            Stretch = Stretch.Uniform,
                            Width = pageWidth,
                            Height = pageHeight
                        };
                    }

                    fixedPage.Children.Add(content);

                    var pageContent = new PageContent();
                    ((IAddChild)pageContent).AddChild(fixedPage);
                    fixedDoc.Pages.Add(pageContent);

                    var writer = PrintQueue.CreateXpsDocumentWriter(queue);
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
        await Task.Run(() =>
        {
            // Office COM automation is only reliable from an STA thread
            RunSta(() =>
            {
                string ext = Path.GetExtension(job.FilePath).ToLowerInvariant();
                if (ext == ".docx" || ext == ".doc")
                {
                    PrintWord(job);
                }
                else
                {
                    PrintLegacyOffice(job);
                }
            });
        });
    }

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (error != null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        }
    }

    /// <summary>
    /// Sets ActivePrinter on a Word/Excel application object, trying the name
    /// formats the various Office versions and languages expect.
    /// </summary>
    private static bool TrySetActivePrinter(dynamic officeApp, string printerName)
    {
        string? devicesValue = null;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows NT\CurrentVersion\Devices");
            devicesValue = key?.GetValue(printerName) as string;
        }
        catch { }

        foreach (var candidate in OfficePrinterNames.BuildCandidates(printerName, devicesValue))
        {
            try
            {
                officeApp.ActivePrinter = candidate;
                return true;
            }
            catch { }
        }
        return false;
    }

    private void PrintWord(PrintJob job)
    {
        dynamic wordApp = null;
        dynamic originalPrinter = null;
        dynamic doc = null;

        try
        {
            Type wordType = Type.GetTypeFromProgID("Word.Application");
            if (wordType == null)
            {
                throw new NotSupportedException(SmartPrint.Core.Resources.Strings.OfficeNotInstalled);
            }

            wordApp = Activator.CreateInstance(wordType);
            
            // Refined Strategy: Visible=true, Minimize, DisplayAlerts=0
            wordApp.Visible = true;
            try { wordApp.WindowState = 2; } catch { } // wdWindowStateMinimize = 2
            try { wordApp.DisplayAlerts = 0; } catch { } // wdAlertsNone = 0

            // Store original printer to restore later (good practice)
            try { originalPrinter = wordApp.ActivePrinter; } catch { }

            // Select the target printer BEFORE opening the document. Word may expect
            // "name", "name on port" or "name sur port" depending on its version and
            // UI language; failing silently used to send the document to the default
            // printer, so a failure now stops the job with a visible error.
            if (!string.IsNullOrWhiteSpace(job.SelectedPrinterName) &&
                !TrySetActivePrinter(wordApp, job.SelectedPrinterName))
            {
                throw new InvalidOperationException(string.Format(
                    SmartPrint.Core.Resources.Strings.OfficePrinterSelectFailed,
                    job.SelectedPrinterName, "Word"));
            }

            // Open document
            // ReadOnly: true, Visible: true (since app is visible), AddToRecentFiles: false
            doc = wordApp.Documents.Open(
                FileName: job.FilePath,
                ConfirmConversions: false,
                ReadOnly: true,
                AddToRecentFiles: false,
                PasswordDocument: "",
                PasswordTemplate: "",
                Revert: false,
                WritePasswordDocument: "",
                WritePasswordTemplate: "",
                Format: 0, // wdOpenFormatAuto
                Encoding: 0,
                Visible: true
            );

            // Orientation: in Auto mode the document keeps its own page setup.
            // Forcing an orientation reflows the whole document, so only do it
            // when the user explicitly asked for it (the file is never saved).
            if (job.Orientation != PrintOrientation.Auto)
            {
                try
                {
                    // wdOrientPortrait = 0, wdOrientLandscape = 1
                    doc.PageSetup.Orientation = job.Orientation == PrintOrientation.Landscape ? 1 : 0;
                }
                catch { }
            }

            // Activate to ensure it's the active window for printing focus
            try { doc.Activate(); } catch { }
            
            // Short delay for stability
            System.Threading.Thread.Sleep(500);

            // Print
            // Background: false IS CRITICAL to wait for completion

            // Setting active printer duplex capabilities programmatically through Word COM
            // is not reliable without interacting with the OS print queue defaults.
            // As a fallback, we send it to the selected printer. Word will use the default printer properties.
            doc.PrintOut(
                Background: false,
                Append: false,
                Range: 0, // wdPrintAllDocument
                Item: 0, // wdPrintDocumentContent
                Copies: job.Copies,
                PageType: 0, // wdPrintAllPages
                PrintToFile: false,
                Collate: true,
                ManualDuplexPrint: false
            );
        }
        catch (Exception ex)
        {
            string suggestion = SmartPrint.Core.Resources.Strings.WordPrintSuggestion;
            string printerName = job.SelectedPrinterName ?? "Default";
            string fileName = Path.GetFileName(job.FilePath);
            string message = string.Format(SmartPrint.Core.Resources.Strings.WordPrintFailed, $"{ex.Message} (File: {fileName}, Printer: {printerName}). {suggestion}");
            throw new Exception(message, ex);
        }
        finally
        {
            // Reset alerts
            if (wordApp != null)
            {
                 try { wordApp.DisplayAlerts = -1; } catch { } // wdAlertsAll = -1
            }

            // Close document
            if (doc != null)
            {
                try
                {
                    // wdDoNotSaveChanges = 0
                    doc.Close(SaveChanges: 0);
                }
                catch { }
                try { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(doc); } catch { }
            }

            // Restore printer (optional)
            if (wordApp != null && originalPrinter != null)
            {
                try { wordApp.ActivePrinter = originalPrinter; } catch { }
            }

            // Quit Word
            if (wordApp != null)
            {
                try
                {
                    // wdDoNotSaveChanges = 0
                    wordApp.Quit(SaveChanges: 0);
                }
                catch { }
                try { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(wordApp); } catch { }
            }

            doc = null;
            wordApp = null;
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    private void PrintLegacyOffice(PrintJob job)
    {
         dynamic app = null;
         try
         {
             string ext = Path.GetExtension(job.FilePath).ToLowerInvariant();
             string progId = ext switch
             {
                 ".xlsx" or ".xls" => "Excel.Application",
                 ".pptx" or ".ppt" => "PowerPoint.Application",
                 _ => null
             };

             if (progId == null) throw new NotSupportedException(SmartPrint.Core.Resources.Strings.Unsupported);

             Type officeType = Type.GetTypeFromProgID(progId);
             if (officeType == null) throw new NotSupportedException(SmartPrint.Core.Resources.Strings.OfficeNotInstalled);

             app = Activator.CreateInstance(officeType);
             // PowerPoint refuses Visible = false (COM error); guard it
             try { app.Visible = false; } catch { }

             if (progId.Contains("Excel"))
             {
                 try { app.DisplayAlerts = false; } catch { }

                 // Excel uses the same ActivePrinter formats as Word
                 if (!string.IsNullOrWhiteSpace(job.SelectedPrinterName) &&
                     !TrySetActivePrinter(app, job.SelectedPrinterName))
                 {
                     throw new InvalidOperationException(string.Format(
                         SmartPrint.Core.Resources.Strings.OfficePrinterSelectFailed,
                         job.SelectedPrinterName, "Excel"));
                 }

                 dynamic wb = null;
                 try
                 {
                     wb = app.Workbooks.Open(job.FilePath, ReadOnly: true);

                     // Black & white is a per-sheet page setting in Excel
                     // (the file is opened read-only and never saved)
                     if (!job.IsColor)
                     {
                         try
                         {
                             int sheetCount = wb.Worksheets.Count;
                             for (int i = 1; i <= sheetCount; i++)
                             {
                                 try { wb.Worksheets[i].PageSetup.BlackAndWhite = true; } catch { }
                             }
                         }
                         catch { }
                     }

                     wb.PrintOut(Copies: job.Copies, Collate: true);
                     wb.Close(SaveChanges: false);
                 }
                 finally
                 {
                     if (wb != null)
                     {
                         try { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(wb); } catch { }
                     }
                 }
             }
             else if (progId.Contains("PowerPoint"))
             {
                 dynamic pres = null;
                 try
                 {
                     // ReadOnly: -1 (msoTrue), WithWindow: 0 (msoFalse)
                     pres = app.Presentations.Open(job.FilePath, ReadOnly: -1, Untitled: 0, WithWindow: 0);

                     if (!string.IsNullOrWhiteSpace(job.SelectedPrinterName))
                     {
                         try
                         {
                             pres.PrintOptions.ActivePrinter = job.SelectedPrinterName;
                         }
                         catch
                         {
                             throw new InvalidOperationException(string.Format(
                                 SmartPrint.Core.Resources.Strings.OfficePrinterSelectFailed,
                                 job.SelectedPrinterName, "PowerPoint"));
                         }
                     }
                     try { pres.PrintOptions.NumberOfCopies = job.Copies; } catch { }
                     // ppPrintColor = 1, ppPrintBlackAndWhite = 2
                     try { pres.PrintOptions.PrintColorType = job.IsColor ? 1 : 2; } catch { }

                     pres.PrintOut();

                     // PowerPoint prints asynchronously and offers no Background:=false
                     // equivalent; give the job time to reach the spooler before closing.
                     Thread.Sleep(3000);

                     pres.Close();
                 }
                 finally
                 {
                     if (pres != null)
                     {
                         try { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(pres); } catch { }
                     }
                 }
             }
         }
         catch (Exception ex)
         {
             throw new Exception($"Legacy Office Print Error: {ex.Message}", ex);
         }
         finally
         {
             if (app != null)
             {
                 try { app.Quit(); } catch {}
                 try { System.Runtime.InteropServices.Marshal.ReleaseComObject(app); } catch {}
             }
         }
    }
}
