using BannerlordGroupLauncher.Models;

namespace BannerlordGroupLauncher.ViewModels;

/// <summary>块内成员的展示包装，自带上下移命令，避免嵌套模板里找不到外层命令。</summary>
public sealed class MemberVm : ObservableObject
{
    public GroupMember Member { get; }
    public ModInfo? Mod { get; }
    private readonly string _category;
    private bool _isSelected;

    /// <summary>所属外层条目包装，用于成员启用状态变化时回刷块计数。</summary>
    public OrderEntryVm? Owner { get; set; }

    public MemberVm(GroupMember member, ModInfo? mod, string category)
    {
        Member = member;
        Mod = mod;
        _category = category;
    }

    public string ModId => Member.ModId;
    public string DisplayName => Mod?.DisplayName ?? ModId;
    public string VersionString => Mod?.VersionString ?? string.Empty;

    /// <summary>最终显示类型（优先用户覆盖）；官方本体 / 可选 DLC 红色加粗由界面样式处理。</summary>
    public string Category => _category;

    /// <summary>适配游戏版本；未填写显示“—”。</summary>
    public string RequiredVersion =>
        !string.IsNullOrWhiteSpace(Mod?.DependencyVersion) ? Mod!.DependencyVersion! :
        !string.IsNullOrWhiteSpace(Mod?.RequiredBaseVersion) ? Mod!.RequiredBaseVersion! : "—";

    public bool Official => Mod?.Official ?? false;

    public bool Enabled
    {
        get => Member.Enabled;
        set
        {
            Member.Enabled = value;
            RaisePropertyChanged();
            Owner?.RefreshState();
        }
    }

    /// <summary>右侧块内成员的多选状态（与独立项分属两类，不可混合多选）。</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }

    public RelayCommand<MemberVm>? UpCommand { get; set; }
    public RelayCommand<MemberVm>? DownCommand { get; set; }
    public RelayCommand<MemberVm>? RemoveCommand { get; set; }
}
