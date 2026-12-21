using System.Globalization;
using System.Windows.Data;

namespace BannerlordGroupLauncher.Converters;

/// <summary>布尔取反：true -> false，false -> true。用于 IsEnabled 等反向绑定。</summary>
public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        !(value is bool x && x);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        !(value is bool x && x);
}
