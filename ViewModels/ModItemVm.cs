using System.Collections.Generic;
using BannerlordGroupLauncher.Models;

namespace BannerlordGroupLauncher.ViewModels;

/// <summary>左侧“全部模组”列表的包装项，带勾选状态。</summary>
public sealed class ModItemVm : ObservableObject
{
    public ModInfo Mod { get; }

    private bool _isSelected;
    private bool _isInOrder;
    private string _customCategory = string.Empty;
    private string _note = string.Empty;

    public ModItemVm(ModInfo mod)
    {
        Mod = mod;
    }

    public string Id => Mod.Id;
    public string DisplayName => Mod.DisplayName;
    public string VersionString => Mod.VersionString;
    public bool Official => Mod.Official;
    public string OfficialLabel => Mod.OfficialLabel;

    /// <summary>是否来自 Steam 创意工坊目录。</summary>
    public bool IsWorkshop => Mod.IsWorkshop;

    /// <summary>列表序号（从 1 开始），扫描 / 刷新后由 VM 统一赋值。</summary>
    public int Index { get; set; }

    /// <summary>用户手动指定的类型；为空表示沿用扫描推断类型。</summary>
    public string CustomCategory
    {
        get => _customCategory;
        set
        {
            if (SetField(ref _customCategory, value ?? string.Empty))
                RaisePropertyChanged(nameof(Category));
        }
    }

    /// <summary>用户备注（跨会话持久化）。</summary>
    public string Note
    {
        get => _note;
        set
        {
            if (SetField(ref _note, value ?? string.Empty))
                RaisePropertyChanged(nameof(HasNote));
        }
    }

    /// <summary>是否有备注。</summary>
    public bool HasNote => !string.IsNullOrWhiteSpace(_note);

    /// <summary>显示类型：优先用户覆盖，否则按结构推断。</summary>
    public string Category =>
        !string.IsNullOrWhiteSpace(_customCategory) ? _customCategory :
        string.IsNullOrWhiteSpace(Mod.Category) ? "—" : Mod.Category;

    /// <summary>分类在定义顺序中的序号（用于按类型排序）。</summary>
    public int CategoryOrder => CategoryOrderMap.TryGetValue(Category, out var o) ? o : 999;

    /// <summary>xml 自带描述（多数第三方未填写）。</summary>
    public string Description => string.IsNullOrWhiteSpace(Mod.Description) ? "—" : Mod.Description;

    /// <summary>适配游戏版本：优先依赖官方本体声明版本，其次 RequiredBaseVersion；未填写显示“—”。</summary>
    public string RequiredVersion =>
        !string.IsNullOrWhiteSpace(Mod.DependencyVersion) ? Mod.DependencyVersion :
        !string.IsNullOrWhiteSpace(Mod.RequiredBaseVersion) ? Mod.RequiredBaseVersion : "—";

    /// <summary>目录体量档位级别：0=&lt;10M … 4=&gt;10G（用于按大小排序）。</summary>
    public int SizeTier => SizeTierOf(Mod.SizeBytes);

    /// <summary>目录体量档位文案：&lt;10M / 10–100M / 100M–1G / 1–10G / &gt;10G。</summary>
    public string SizeLabel => FormatSize(SizeTier);

    /// <summary>分类定义顺序（与类型下拉一致，按此顺序排序）。</summary>
    private static readonly Dictionary<string, int> CategoryOrderMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["官方本体"] = 0,
        ["官方可选"] = 1,
        ["大型剧本"] = 2,
        ["小剧本/事件"] = 3,
        ["角色/美化"] = 4,
        ["武器/装备"] = 5,
        ["物品/护甲"] = 6,
        ["功能/代码"] = 7,
        ["场景/环境"] = 8,
        ["其他/未分类"] = 9,
    };

    private static int SizeTierOf(long bytes)
    {
        const long mb = 1024 * 1024;
        const long gb = 1024 * 1024 * 1024;
        if (bytes < 10 * mb) return 0;
        if (bytes < 100 * mb) return 1;
        if (bytes < gb) return 2;
        if (bytes < 10 * gb) return 3;
        return 4;
    }

    private static string FormatSize(int tier) => tier switch
    {
        0 => "<10M",
        1 => "10–100M",
        2 => "100M–1G",
        3 => "1–10G",
        _ => ">10G",
    };

    /// <summary>官方本体 / 可选 DLC 与创意工坊模组均禁止在本管理器内卸载删除。</summary>
    public bool Protected => Mod.Official || Mod.IsWorkshop;

    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }

    /// <summary>是否已加入右侧加载顺序（块内成员或独立项）。已加入时左侧显示黑色实心方块且不可勾选。</summary>
    public bool IsInOrder
    {
        get => _isInOrder;
        set => SetField(ref _isInOrder, value);
    }
}
