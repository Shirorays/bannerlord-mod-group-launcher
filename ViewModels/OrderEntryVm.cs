using System.Collections.ObjectModel;
using BannerlordGroupLauncher.Models;
using BannerlordGroupLauncher.Services;

namespace BannerlordGroupLauncher.ViewModels;

/// <summary>加载顺序条目的展示包装：关联对应模组块或独立模组。</summary>
public sealed class OrderEntryVm : ObservableObject
{
    public LoadOrderEntry Entry { get; }
    public ModGroup? Group { get; }
    public ModInfo? Mod { get; }
    private readonly string _category;
    private bool _isSelected;

    public OrderEntryVm(LoadOrderEntry entry, ModGroup? group, ModInfo? mod, string category)
    {
        Entry = entry;
        Group = group;
        Mod = mod;
        _category = category;
    }

    /// <summary>组合改动回调（成员勾选 / 改名 / 整块启停），由外层 ViewModel 绑定为脏标记。</summary>
    public Action? OnChanged { get; set; }

    public EntryKind Kind => Entry.Kind;
    public bool IsGroup => Group is not null;

    public string DisplayName => Group?.Name ?? Mod?.DisplayName ?? Entry.RefKey;

    public string VersionString => Mod?.VersionString ?? string.Empty;

    /// <summary>最终显示类型（优先用户覆盖）；块条目无单体类型时显示“—”。</summary>
    public string Category => _category;

    /// <summary>适配游戏版本；未填写显示“—”。</summary>
    public string RequiredVersion =>
        !string.IsNullOrWhiteSpace(Mod?.DependencyVersion) ? Mod!.DependencyVersion! :
        !string.IsNullOrWhiteSpace(Mod?.RequiredBaseVersion) ? Mod!.RequiredBaseVersion! : "—";

    public bool Official => Mod?.Official ?? false;

    /// <summary>块名（可编辑，独立项显示模组名）。</summary>
    public string Name
    {
        get => DisplayName;
        set
        {
            if (Group is not null && !string.Equals(Group.Name, value, StringComparison.Ordinal))
            {
                Group.Name = value;
                RaisePropertyChanged(nameof(DisplayName));
                RaisePropertyChanged();
                OnChanged?.Invoke();
            }
        }
    }

    /// <summary>块内成员展示列表（仅块条目有效）。</summary>
    public ObservableCollection<MemberVm> MembersView { get; } = new();

    public bool Enabled
    {
        get => Entry.Enabled;
        set
        {
            Entry.Enabled = value;
            RaisePropertyChanged();
            OnChanged?.Invoke();
        }
    }

    /// <summary>右侧独立项的多选勾选状态（块模块不参与多选拖拽）。</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }

    /// <summary>块是否展开；独立项恒为 true。折叠后整块按独立项方式整体操作，成员区隐藏。</summary>
    public bool IsExpanded
    {
        get => Group?.IsExpanded ?? true;
        set
        {
            if (Group is null) return;
            Group.IsExpanded = value;
            RaisePropertyChanged();
        }
    }

    /// <summary>整块 / 独立项状态摘要；块显示总计与启用数量。</summary>
    public string StateText
    {
        get
        {
            if (!IsGroup || Group is null) return LocalizationService.Get(Enabled ? "StateEnabled" : "StateDisabled");
            return LocalizationService.Format("GroupStateCount", Group.TotalCount, Group.EnabledCount);
        }
    }

    /// <summary>成员启用状态变化后，回刷块计数与整块状态显示。</summary>
    public void RefreshState()
    {
        RaisePropertyChanged(nameof(StateText));
        RaisePropertyChanged(nameof(Enabled));
        OnChanged?.Invoke();
    }

    // 条目级命令（由 ViewModel 注入，按钮直接绑定，避免嵌套模板 RelativeSource 失效）。
    public RelayCommand<OrderEntryVm>? UpCommand { get; set; }
    public RelayCommand<OrderEntryVm>? DownCommand { get; set; }
    public RelayCommand<OrderEntryVm>? RemoveCommand { get; set; }
    public RelayCommand<OrderEntryVm>? ToggleCommand { get; set; }
}
