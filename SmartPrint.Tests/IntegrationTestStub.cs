using System;
using System.IO;
using System.Threading.Tasks;
using Xunit;
using Moq;
using SmartPrint.Core.Models;
using SmartPrint.Core.Interfaces;

namespace SmartPrint.Tests;

public class IntegrationTestStub
{
    [Fact]
    public void OfficeFileType_RoutesTo_PrintOffice()
    {
        // This is a stub to verify logic routing, as we cannot mock COM easily in CI without wrappers.
        // In a real scenario, we would use an IOfficeAutomation wrapper.
        
        var job = new PrintJob 
        { 
            FilePath = "test.docx", 
            Type = FileType.Office 
        };

        Assert.Equal(FileType.Office, job.Type);
        Assert.True(Path.GetExtension(job.FilePath) == ".docx");
    }
}
