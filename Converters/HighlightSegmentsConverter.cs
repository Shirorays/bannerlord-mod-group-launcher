using System.Globalization;
using System.Windows.Data;
using BannerlordGroupLauncher.Models;

namespace BannerlordGroupLauncher.Converters;

/// <summary>
/// 把文本按搜索词切分为高亮 / 普通段列表。
/// MultiBinding 入参：[0] 原始文本，[1] 搜索关键字（忽略大小写匹配）。
/// </summary>
public sealed class HighlightSegmentsConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        var text = values.Length > 0 ? values[0] as string ?? string.Empty : string.Empty;
        var phrase = values.Length > 1 ? (values[1] as string ?? string.Empty).Trim() : string.Empty;

        var segments = new List<TextSegment>();
        if (phrase.Length == 0)
        {
            segments.Add(new TextSegment(text, false));
            return segments;
        }

        var index = 0;
        while (index < text.Length)
        {
            var hit = text.IndexOf(phrase, index, StringComparison.OrdinalIgnoreCase);
            if (hit < 0)
            {
                segments.Add(new TextSegment(text.Substring(index), false));
                break;
            }

            if (hit > index) segments.Add(new TextSegment(text.Substring(index, hit - index), false));
            segments.Add(new TextSegment(text.Substring(hit, phrase.Length), true));
            index = hit + phrase.Length;
        }

        return segments;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
