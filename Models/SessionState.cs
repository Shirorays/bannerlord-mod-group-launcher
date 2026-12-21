namespace BannerlordGroupLauncher.Models;

/// <summary>管理器会话状态：记录最后生效的整体预设，供下次启动自动恢复。</summary>
public sealed class SessionState
{
    /// <summary>最后一次保存 / 加载的整体预设名称。</summary>
    public string LastPresetName { get; set; } = string.Empty;

    /// <summary>上次使用的游戏根目录；为空或已失效时启动自动探测。</summary>
    public string GameDirectory { get; set; } = string.Empty;

    /// <summary>是否通过 BLSE（Bannerlord.BLSE.Standalone.exe）启动游戏。</summary>
    public bool LaunchWithBlse { get; set; }
}
