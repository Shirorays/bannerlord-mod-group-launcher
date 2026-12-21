namespace BannerlordGroupLauncher.Models;

/// <summary>
/// 用户对单个模组的本地定制：覆盖推断类型 + 备注。
/// 按模组 Id 持久化到 mod-overrides.json，跨扫描 / 重启保留。
/// </summary>
public sealed class ModOverride
{
    /// <summary>用户手动指定的类型；为空字符串表示沿用扫描推断类型。</summary>
    public string Category { get; set; } = string.Empty;

    /// <summary>用户备注。</summary>
    public string Note { get; set; } = string.Empty;
}

/// <summary>全部模组定制集合：key 为模组 Id（忽略大小写）。</summary>
public sealed class ModOverrideSet
{
    private Dictionary<string, ModOverride>? _overrides;

    /// <summary>定制集合（key 忽略大小写）；反序列化为 null 时 getter 懒初始化兜底。</summary>
    public Dictionary<string, ModOverride> Overrides
    {
        get => _overrides ??= new Dictionary<string, ModOverride>(StringComparer.OrdinalIgnoreCase);
        set => _overrides = value;
    }
}
