using System;
using System.Globalization;
using System.Windows.Data;

namespace Lancir.App.Converters;

/// <summary>
/// Bayt cinsinden değeri GB olarak biçimlendirir.
/// </summary>
public sealed class BytesToGbConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is long bytes)
            return (bytes / 1024.0 / 1024.0 / 1024.0).ToString("0.0", culture) + " GB";
        return "0.0 GB";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
