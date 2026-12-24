using System.ComponentModel;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;
using SmartPrint.Core.Models;

PrintTools.StartApp = args.Contains("--start-app");
var builder = Host.CreateApplicationBuilder(args.Where(a => a != "--start-app").ToArray());
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Services.AddMcpServer().WithStdioServerTransport().WithTools<PrintTools>();
await builder.Build().RunAsync();

[McpServerToolType]
public sealed class PrintTools
{
    public static bool StartApp { get; set; }
    [McpServerTool, Description("Validate settings and read printable area before printing. No job is created or sent. Images fit entirely in the printable area. Paper size comes from the selected printer's current ticket.")]
    public static Task<string> Preview(PrintRequest request) => Send(new("preview", request));
    [McpServerTool, Description("Find local files by a name fragment within user-authorized folders only. Bounded search: at most 10,000 entries inspected and 100 results. Does not search Google Drive; download using your existing authorized Drive connection first.")]
    public static Task<string> FindFiles(string query) => Send(new("search", Query: query));
    [McpServerTool, Description("List installed printers from Smart Print in the current Windows session. Read only; no default-printer fallback.")]
    public static Task<string> ListPrinters() => Send(new("printers"));

    [McpServerTool, Description("Submit one image, PDF or Office document for printing. Requires explicit user intent, an exact installed printer name, an authorized local file, and a stable UUID. Reuse the UUID after a timeout; never invent a new UUID to retry an uncertain print. A Drive URL is not a local file. Submitted does not mean physically printed.")]
    public static Task<string> Submit(PrintRequest request) => Send(new("submit", request));

    [McpServerTool, Description("Read the persistent status of a print request by its UUID. Submitted means dispatch only, not physical confirmation.")]
    public static Task<string> Status(string requestId) => Send(new("status", RequestId: requestId));

    [McpServerTool, Description("Cancel a queued request before dispatch. Cancellation after dispatch is not supported or claimed.")]
    public static Task<string> Cancel(string requestId) => Send(new("cancel", RequestId: requestId));

    private static async Task<string> Send(LocalCommand command)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var pipe = new NamedPipeClientStream(".", LocalProtocol.PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try { await pipe.ConnectAsync(1000, deadline.Token); }
        catch (TimeoutException) when (StartApp)
        {
            var application = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "app", "SmartPrint.App.exe"));
            if (!File.Exists(application)) throw new FileNotFoundException("Smart Print application is missing from the installed package.");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(application) { UseShellExecute = false });
            await pipe.ConnectAsync(deadline.Token);
        }
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, Encoding.UTF8, false, 4096, true);
        await writer.WriteLineAsync(JsonSerializer.Serialize(command, LocalProtocol.Json).AsMemory(), deadline.Token);
        return await reader.ReadLineAsync(deadline.Token) ?? throw new IOException("Smart Print disconnected; query the same request ID before retrying.");
    }
}
