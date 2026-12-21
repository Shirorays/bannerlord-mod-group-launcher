using System;
using System.IO;

namespace BannerlordGroupLauncher.Services;

/// <summary>
/// 应用持久化数据目录。预设 / 模板 / 会话不放在程序输出目录（bin），
/// 避免清理编译产物时被一并删除。
/// </summary>
public static class AppPaths
{
    /// <summary>数据根目录：%AppData%\BannerlordGroupLauncher。</summary>
    public static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "BannerlordGroupLauncher");

    /// <summary>整体预设目录。</summary>
    public static string PresetDirectory => Path.Combine(DataDirectory, "presets");

    /// <summary>块模板目录。</summary>
    public static string GroupPresetDirectory => Path.Combine(DataDirectory, "group-presets");

    /// <summary>会话状态文件路径。</summary>
    public static string SessionFilePath => Path.Combine(DataDirectory, "session.json");

    /// <summary>模组类型覆盖 / 备注的本地定制文件路径。</summary>
    public static string ModOverrideFilePath => Path.Combine(DataDirectory, "mod-overrides.json");

    /// <summary>界面布局状态（窗口尺寸 / 位置 / 列宽）文件路径。</summary>
    public static string UiStateFilePath => Path.Combine(DataDirectory, "ui-state.json");

    /// <summary>
    /// 官方启动器 / 游戏实际读取的模组配置路径。
    /// 位于「我的文档\Mount and Blade II Bannerlord\Configs\LauncherData.xml」；
    /// 文档目录可能被重定向，统一用 SpecialFolder.MyDocuments 解析。
    /// </summary>
    public static string LauncherDataFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "Mount and Blade II Bannerlord",
        "Configs",
        "LauncherData.xml");
}
