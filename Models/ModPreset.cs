namespace BannerlordGroupLauncher.Models;

/// <summary>
/// 一套预设：若干模组块的元数据 + 块与独立项的完整混合加载顺序。
/// 预设只记录组合与顺序，不复制模组本体。
/// </summary>
public sealed class ModPreset
{
    /// <summary>预设名称。</summary>
    public string Name { get; set; } = string.Empty;

    private List<ModGroup>? _groups;

    /// <summary>预设包含的模组块元数据（按块自身顺序）；反序列化为 null 时 getter 兜底。</summary>
    public List<ModGroup> Groups
    {
        get => _groups ??= new();
        set => _groups = value;
    }

    private List<LoadOrderEntry>? _orderEntries;

    /// <summary>完整混合加载顺序（块条目 + 块外独立模组），含启用状态；null 时 getter 兜底。</summary>
    public List<LoadOrderEntry> OrderEntries
    {
        get => _orderEntries ??= new();
        set => _orderEntries = value;
    }
}
