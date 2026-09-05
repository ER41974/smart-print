using System.Printing;
using System.Text.Json;

// Read-only probe: this executable never creates or submits a print job.
try
{
    using var server = new LocalPrintServer();
    if (args.Length == 1)
    {
        using var printer = server.GetPrintQueue(args[0]);
        var original = printer.UserPrintTicket ?? printer.DefaultPrintTicket;
        var requested = original.Clone();
        requested.CopyCount = 1;
        requested.PageOrientation = PageOrientation.Portrait;
        requested.OutputColor = OutputColor.Color;
        requested.Duplexing = Duplexing.OneSided;
        var validated = printer.MergeAndValidatePrintTicket(original, requested).ValidatedPrintTicket;
        var caps = printer.GetPrintCapabilities(validated);
        object ReadTicket(PrintTicket t) => new { t.CopyCount, orientation = t.PageOrientation?.ToString(),
            color = t.OutputColor?.ToString(), duplex = t.Duplexing?.ToString() };
        Console.WriteLine(JsonSerializer.Serialize(new { success = true, requested = ReadTicket(requested),
            validated = ReadTicket(validated), duplexCapabilities = caps.DuplexingCapability.Select(v => v.ToString()).ToArray(),
            maxCopies = caps.MaxCopyCount, paper = validated.PageMediaSize?.PageMediaSizeName?.ToString(),
            width = caps.OrientedPageMediaWidth, height = caps.OrientedPageMediaHeight,
            area = caps.PageImageableArea }));
        return;
    }
    using var queues = server.GetPrintQueues(new[] { EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections });
    var printers = new List<object>();
    foreach (var queue in queues)
    {
        using (queue)
        {
            queue.Refresh();
            printers.Add(new { name = queue.FullName, status = queue.QueueStatus.ToString() });
        }
    }
    Console.WriteLine(JsonSerializer.Serialize(new { success = true, printers }));
}
catch (Exception ex)
{
    Console.WriteLine(JsonSerializer.Serialize(new { success = false, error = ex.GetType().Name, message = ex.Message }));
    Environment.ExitCode = 1;
}
