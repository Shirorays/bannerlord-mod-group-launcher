namespace BannerlordGroupLauncher.Models;

/// <summary>界面布局状态：窗口尺寸 / 位置 / 最大化与左侧列宽，跨会话恢复。</summary>
public sealed class UiState
{
    public double WindowWidth { get; set; }

    public double WindowHeight { get; set; }

    public double WindowLeft { get; set; }

    public double WindowTop { get; set; }

    public bool WindowMaximized { get; set; }

    private Dictionary<string, double>? _columnWidths;

    /// <summary>左侧各列列宽（键为列标识，值为像素宽度）；反序列化为 null 时 getter 兜底。</summary>
    public Dictionary<string, double> ColumnWidths
    {
        get => _columnWidths ??= new();
        set => _columnWidths = value;
    }

    /// <summary>界面语言代码（zh-CN / en-US），空值回退默认中文。</summary>
    public string Language { get; set; } = string.Empty;
}
