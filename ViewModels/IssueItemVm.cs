namespace BannerlordGroupLauncher.ViewModels;

/// <summary>底部校验问题条目：携带对应模组 Id，便于点击后在左侧列表定位。</summary>
public sealed class IssueItemVm
{
    public IssueItemVm(string modId, string text)
    {
        ModId = modId;
        Text = text;
    }

    /// <summary>关联的模组 Id（缺失模组可能在本地列表中不存在）。</summary>
    public string ModId { get; }

    /// <summary>界面展示文本。</summary>
    public string Text { get; }
}
