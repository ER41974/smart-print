using System.IO;
using SmartPrint.Core.Interfaces;
using SmartPrint.Core.Models;

namespace SmartPrint.Core.Services;

public class FileTypeService : IFileTypeService
{
    public FileType GetFileType(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".pdf" => FileType.Pdf,
            ".png" or ".jpg" or ".jpeg" or ".tiff" or ".tif" or ".bmp" or ".gif" => FileType.Image,
            ".docx" or ".doc" or ".xlsx" or ".xls" or ".pptx" or ".ppt" => FileType.Office,
            _ => FileType.Unknown
        };
    }
}
