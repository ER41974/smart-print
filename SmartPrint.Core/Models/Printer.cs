namespace SmartPrint.Core.Models;

public class Printer
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Null until queried: asking every queue is slow on network printers.</summary>
    public PrinterCapabilities? Capabilities { get; set; }

    public override string ToString()
    {
        return Name;
    }
}
