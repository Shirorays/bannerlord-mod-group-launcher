namespace BannerlordGroupLauncher.Models;

/// <summary>
/// 可复用的模组块模板（块预设）：把一组主题相关的成员打包存成模板，
/// 下次新建排序预设时可直接整组加入当前顺序，无需重新勾选成员打包。
/// </summary>
public sealed class GroupPreset
{
    /// <summary>模板名称，如“四前置”“常用修改器”。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>分类标签：前置 / 主体 / 工具 / 美化 等。</summary>
    public string Tag { get; set; } = string.Empty;

    private List<GroupMember>? _members;

    /// <summary>块内成员（按块内相对顺序）；反序列化为 null 时 getter 懒初始化兜底。</summary>
    public List<GroupMember> Members
    {
        get => _members ??= new();
        set => _members = value;
    }
}
