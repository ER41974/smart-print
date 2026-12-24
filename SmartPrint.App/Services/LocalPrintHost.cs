using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using SmartPrint.Core.Interfaces;
using SmartPrint.Core.Models;
using SmartPrint.Core.Services;

namespace SmartPrint.App.Services;

public sealed class LocalPrintHost : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly Dispatcher dispatcher;
    private readonly PrintCoordinator coordinator;
    private readonly IPrinterService printers;
    private readonly Task loop;
    public LocalPrintHost(Dispatcher dispatcher, PrintCoordinator coordinator, IPrinterService printers)
    {
        this.dispatcher = dispatcher; this.coordinator = coordinator; this.printers = printers;
        loop = Task.Run(Run);
    }
    private async Task Run()
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(LocalProtocol.PipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop.Token);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(10));
                using var reader = new StreamReader(pipe, Encoding.UTF8, false, 4096, true);
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, true) { AutoFlush = true };
                // Bound input before deserialization; the local pipe accepts one request per connection.
                var text = new StringBuilder();
                var one = new char[1];
                while (await reader.ReadAsync(one.AsMemory(), deadline.Token) > 0 && one[0] != '\n')
                {
                    text.Append(one[0]);
                    if (text.Length > 32768) throw new InvalidDataException("Request is too large.");
                }
                LocalReply reply;
                deadline.CancelAfter(TimeSpan.FromSeconds(60));
                try
                {
                    var command = JsonSerializer.Deserialize<LocalCommand>(text.ToString(), LocalProtocol.Json)
                        ?? throw new ArgumentException("Missing command.");
                    // Reading every driver can take seconds: keep it off the UI thread.
                    reply = command.Operation == "printers"
                        ? new(true, ListPrinters())
                        : await dispatcher.InvokeAsync(() => Handle(command));
                }
                catch (Exception ex) { reply = new(false, Error: ex.Message); }
                await writer.WriteLineAsync(JsonSerializer.Serialize(reply, LocalProtocol.Json).AsMemory(), deadline.Token);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine(ex);
                var folder = Environment.GetEnvironmentVariable("SMARTPRINT_DATA_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SmartPrint");
                try { File.WriteAllText(Path.Combine(folder, "connection-error.txt"), ex.ToString()); } catch { }
                await Task.Delay(1000);
            }
        }
    }
    private Printer[] ListPrinters()
    {
        var list = printers.GetPrinters().ToArray();
        foreach (var printer in list)
        {
            // One unreachable printer must not hide the others; null means unknown.
            try { printer.Capabilities = printers.GetCapabilities(printer.Name); }
            catch (InvalidOperationException) { }
        }
        return list;
    }
    private LocalReply Handle(LocalCommand command)
    {
        switch (command.Operation)
        {
            case "search": return new(true, coordinator.Search(command.Query ?? ""));
            case "preview": return new(true, coordinator.Preview(command.Request ?? throw new ArgumentException("Missing request.")));
            case "status": return new(true, coordinator.Get(command.RequestId ?? "") ?? throw new ArgumentException("Unknown request ID."));
            case "submit":
                var job = coordinator.Submit(command.Request ?? throw new ArgumentException("Missing request."));
                dispatcher.BeginInvoke(new Action(async () =>
                {
                    try { await coordinator.PrintAsync(job); }
                    catch (Exception ex) { job.StatusMessage = ex.Message; }
                }));
                return new(true, job);
            case "cancel":
                var pending = coordinator.Get(command.RequestId ?? "") ?? throw new ArgumentException("Unknown request ID.");
                coordinator.CancelAsync(pending).GetAwaiter().GetResult();
                return new(true, pending);
            default: throw new ArgumentException("Unknown operation.");
        }
    }
    public void Dispose() { stop.Cancel(); }
}
