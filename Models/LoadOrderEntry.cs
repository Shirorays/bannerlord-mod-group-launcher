namespace BannerlordGroupLauncher.Models;

/// <summary>加载顺序条目类型。</summary>
public enum EntryKind
{
    /// <summary>一个模组块。</summary>
    Group,

    /// <summary>块外的独立模组。</summary>
    Standalone,
}

/// <summary>
/// 最终加载顺序里的一个占位项。块在顺序中整体占位；展开后才看到内部成员。
/// 参考 LauncherManager 的 LoadOrderEntry（Id / Name / IsSelected / Index）。
/// </summary>
public sealed class LoadOrderEntry
{
    /// <summary>条目类型。</summary>
    public EntryKind Kind { get; set; }

    /// <summary>引用键：块为 <see cref="ModGroup.Key"/>，独立模组为模组 Id。</summary>
    public string RefKey { get; set; } = string.Empty;

    /// <summary>该条目整体是否启用。</summary>
    public bool Enabled { get; set; } = true;
}
