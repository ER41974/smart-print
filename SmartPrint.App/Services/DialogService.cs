using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using SmartPrint.Core.Interfaces;
using SmartPrint.Core.Resources;

namespace SmartPrint.App.Services;

public class DialogService : IDialogService
{
    public Task<string[]> OpenFilesAsync()
    {
        var dlg = new OpenFileDialog
        {
            Multiselect = true,
            Filter = $"{Strings.AllSupported}|*.pdf;*.png;*.jpg;*.jpeg;*.tiff;*.tif;*.bmp;*.gif;*.docx;*.doc;*.xlsx;*.xls;*.pptx;*.ppt|PDF|*.pdf|Images|*.png;*.jpg;*.jpeg;*.tiff;*.tif;*.bmp;*.gif|Office|*.docx;*.doc;*.xlsx;*.xls;*.pptx;*.ppt|{Strings.AllFiles}|*.*"
        };

        if (dlg.ShowDialog() == true)
        {
            return Task.FromResult(dlg.FileNames);
        }
        return Task.FromResult(Array.Empty<string>());
    }

    public Task<string> OpenFolderAsync()
    {
        // Microsoft.Win32.OpenFolderDialog is available in .NET 8 for WPF
        var dlg = new OpenFolderDialog
        {
            Title = "Select Folder",
            Multiselect = false
        };

        if (dlg.ShowDialog() == true)
        {
            return Task.FromResult(dlg.FolderName);
        }
        return Task.FromResult(string.Empty);
    }

    public void ShowError(string message)
    {
        MessageBox.Show(message, Strings.Error, MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
