using SmartPrint.Core.Models;
namespace SmartPrint.Core.Interfaces;
public interface IPrintStatusObserver { void RefreshStatus(PrintJob job); }
