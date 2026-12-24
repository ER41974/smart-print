using SmartPrint.Core.Models;
using SmartPrint.Core.Services;
using Xunit;

namespace SmartPrint.Tests;

public class FileTypeServiceTests
{
    private readonly FileTypeService _service = new();

    [Theory]
    [InlineData("doc.pdf", FileType.Pdf)]
    [InlineData("photo.png", FileType.Image)]
    [InlineData("photo.JPG", FileType.Image)]
    [InlineData("scan.tiff", FileType.Image)]
    [InlineData("dessin.bmp", FileType.Image)]
    [InlineData("anim.gif", FileType.Image)]
    [InlineData("courrier.docx", FileType.Office)]
    [InlineData("courrier.doc", FileType.Office)]
    [InlineData("tableau.xlsx", FileType.Office)]
    [InlineData("tableau.xls", FileType.Office)]
    [InlineData("diapo.pptx", FileType.Office)]
    [InlineData("diapo.ppt", FileType.Office)]
    [InlineData("archive.zip", FileType.Unknown)]
    [InlineData("sans-extension", FileType.Unknown)]
    public void GetFileType_MapsExtensions(string path, FileType expected)
    {
        Assert.Equal(expected, _service.GetFileType(path));
    }
}
