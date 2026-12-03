using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace AudioWPFDemo.Converters;

/// <summary>
/// bool → Visibility。默认 true 显示、false 折叠；
/// <see cref="Invert"/> 为 true 时反过来，也可以在绑定里传参数 "Invert" 临时反转。
/// </summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    /// <summary>是否反转结果。</summary>
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool flag = value is bool boolean && boolean;

        if (Invert)
        {
            flag = !flag;
        }

        if (parameter is string text && string.Equals(text, "Invert", StringComparison.OrdinalIgnoreCase))
        {
            flag = !flag;
        }

        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is Visibility visibility && visibility == Visibility.Visible;
}
