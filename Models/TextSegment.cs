namespace BannerlordGroupLauncher.Models;

/// <summary>名称文本按搜索词切分出的一段；<see cref="Match"/> 表示该段是否命中关键字。</summary>
public sealed class TextSegment
{
    public TextSegment(string text, bool match)
    {
        Text = text;
        Match = match;
    }

    public string Text { get; }

    public bool Match { get; }
}
