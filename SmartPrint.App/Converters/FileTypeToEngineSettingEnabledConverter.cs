using System;
using System.Globalization;
using System.Windows.Data;
using SmartPrint.Core.Models;

namespace SmartPrint.App.Converters;

/// <summary>
/// Settings applied by SmartPrint's own print engine (pages per sheet,
/// quality) only work for the PDF and image paths; Office documents are
/// printed by the Office application itself, so those cells are disabled.
/// </summary>
public class FileTypeToEngineSettingEnabledConverter : IValueConverter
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
