namespace BannerlordGroupLauncher.Models;

/// <summary>
/// 模组块内的一个成员引用。块只记录“引用 + 顺序 + 启用状态”，不复制模组本体。
/// </summary>
public sealed class GroupMember
{
    /// <summary>所属模组 Id。</summary>
    public string ModId { get; set; } = string.Empty;

    /// <summary>要求的版本（可空，为空表示不校验版本）。</summary>
    public string? RequiredVersion { get; set; }

    /// <summary>该成员在块内是否启用。</summary>
    public bool Enabled { get; set; } = true;
}
