using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace BannerlordGroupLauncher.Models;

/// <summary>
/// 模组块（Bundle / Group）：一组主题相关、有依赖关系的模组打包成一个可整体启用、
/// 禁用、插入和排序的单位。介于“单个模组”和“整套预设”之间。
/// </summary>
public sealed class ModGroup
{
    /// <summary>块唯一键（序列化、引用用）。</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>块名称，如“四前置”“衣谷三国主体”“常用修改器”。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>备注/说明。</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>分类标签：前置 / 主体 / 工具 / 美化 等。</summary>
    public string Tag { get; set; } = string.Empty;

    /// <summary>是否锁定块内顺序（锁定后只能整体调位置）。</summary>
    public bool LockInnerOrder { get; set; } = true;

    private ObservableCollection<GroupMember>? _members;

    /// <summary>块内成员，按块内相对顺序排列；反序列化为 null 时 getter 懒初始化兜底。</summary>
    public ObservableCollection<GroupMember> Members
    {
        get => _members ??= new();
        set => _members = value;
    }

    /// <summary>界面展开状态（不参与序列化，仅界面临时态）。</summary>
    [JsonIgnore]
    public bool IsExpanded { get; set; } = true;

    public int TotalCount => Members.Count;

    public int EnabledCount => Members.Count(m => m.Enabled);

    /// <summary>块状态：总计数量与启用数量。</summary>
    public string StateText => $"共 {TotalCount} 个 · 启用 {EnabledCount} 个";
}
