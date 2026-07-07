using System;
using System.Globalization;
using System.Windows.Data;
using SmartPrint.Core.Models;

namespace SmartPrint.App.Converters;

/// <summary>
/// Pages-per-sheet is only supported for the PDF and image print paths;
/// Office documents are printed by the Office application itself.
/// </summary>
public class FileTypeToNUpEnabledConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is FileType type && (type == FileType.Pdf || type == FileType.Image);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}
