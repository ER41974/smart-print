using System;
using System.Collections.Generic;
using System.Printing;
using SmartPrint.Core.Interfaces;
using SmartPrint.Core.Models;

namespace SmartPrint.App.Services;

public class PrinterService : IPrinterService
{
    public IEnumerable<Printer> GetPrinters()
    {
        var printers = new List<Printer>();
        try
        {
            // Local printers + per-user connections (network printers)
            using var server = new LocalPrintServer();
            var queues = server.GetPrintQueues(new[] { EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections });

            foreach (var queue in queues)
            {
                // A dead network queue can throw on property access;
                // never let one bad printer hide all the others.
                try
                {
                    // Capabilities are queried on demand (GetCapabilities): asking
                    // every queue up front stalls startup on slow network printers.
                    printers.Add(new Printer { Name = queue.Name });
                }
                catch (Exception)
                {
                    // Skip this queue
                }
            }
        }
        catch (Exception)
        {
            // Print spooler unavailable: return what we have (possibly empty)
        }
        return printers;
    }

    public PrinterCapabilities GetCapabilities(string printerName)
    {
        try
        {
            using var server = new LocalPrintServer();
            var queue = server.GetPrintQueue(printerName);
            return GetCapabilitiesInternal(queue);
        }
        catch
        {
            return new PrinterCapabilities();
        }
    }

    public string? GetDefaultPrinterName()
    {
        try
        {
            using var queue = LocalPrintServer.GetDefaultPrintQueue();
            return queue.Name;
        }
        catch
        {
            return null;
        }
    }

    public void RefreshPrinters()
    {
        // Enumeration is stateless; nothing to invalidate.
    }

    private PrinterCapabilities GetCapabilitiesInternal(PrintQueue queue)
    {
        var caps = new PrinterCapabilities();
        try
        {
            var printCaps = queue.GetPrintCapabilities();

            // Color support
            if (printCaps.OutputColorCapability.Contains(OutputColor.Color))
            {
                caps.SupportsColor = true;
            }

            caps.SupportedQualities.Add(PrintQuality.Default);

            // Draft/Normal/High are honored by the engine when the driver
            // exposes output qualities or several resolutions.
            if (printCaps.OutputQualityCapability.Count > 0 || printCaps.PageResolutionCapability.Count > 1)
            {
                caps.SupportedQualities.Add(PrintQuality.Draft);
                caps.SupportedQualities.Add(PrintQuality.Normal);
                caps.SupportedQualities.Add(PrintQuality.High);
            }
        }
        catch
        {
            if (!caps.SupportedQualities.Contains(PrintQuality.Default))
            {
                caps.SupportedQualities.Add(PrintQuality.Default);
            }
        }
        return caps;
    }
}
