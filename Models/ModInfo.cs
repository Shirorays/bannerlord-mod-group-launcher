namespace BannerlordGroupLauncher.Models;

/// <summary>
/// 扫描 Modules 目录后得到的单个模组信息（只读，来自 SubModule.xml）。
/// 对应参考实现里的 Module / ModEntry 的静态部分。
/// </summary>
public sealed class ModInfo
{
    /// <summary>模组唯一 Id（SubModule.xml 里的 <c>Id value="..."</c>）。</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>显示名称。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>原始版本字符串（mod 自身版本号，来自 SubModule.xml 的 Version），如 v2.4.3.251。</summary>
    public string VersionString { get; init; } = string.Empty;

    /// <summary>模组描述（SubModule.xml 的 Description 节点；多数第三方 mod 未填写）。</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>要求 / 适配的游戏基础版本（RequiredBaseVersion，如 v1.3.9；多数第三方 mod 未填写）。</summary>
    public string RequiredBaseVersion { get; init; } = string.Empty;

    /// <summary>依赖官方本体模组声明的版本（DependedModule DependentVersion / Metadata version），作为适配游戏版本参考。</summary>
    public string DependencyVersion { get; init; } = string.Empty;

    /// <summary>模组目录总字节数（含资源文件）。</summary>
    public long SizeBytes { get; init; }

    /// <summary>按目录结构 / Xml 节点 / 是否带 DLL 推断出的类型标签，如 装备/物品、剧本/阵营、功能/代码。</summary>
    public string Category { get; init; } = string.Empty;

    /// <summary>Modules 下的目录名。</summary>
    public string Directory { get; init; } = string.Empty;

    /// <summary>模组目录的绝对路径（本地与工坊均为真实磁盘路径，打开文件夹直接用）。</summary>
    public string FullDirectory { get; init; } = string.Empty;

    /// <summary>是否来自 Steam 创意工坊目录（workshop\content\261550）。</summary>
    public bool IsWorkshop { get; init; }

    /// <summary>原始 ModuleType：Official / OfficialOptional / Community / 空。</summary>
    public string ModuleType { get; init; } = string.Empty;

    /// <summary>
    /// 是否为官方模块。核心本体 <c>Official</c> 与官方可选 / 官方 DLC <c>OfficialOptional</c> 均算官方。
    /// </summary>
    public bool Official => ModuleType is "Official" or "OfficialOptional";

    /// <summary>徽章文案：核心本体标“官方”，官方可选 / DLC 标“官方可选”；第三方为空。</summary>
    public string OfficialLabel => ModuleType switch
    {
        "Official" => "官方",
        "OfficialOptional" => "官方可选",
        _ => string.Empty,
    };

    /// <summary>是否为单机模块。</summary>
    public bool Singleplayer { get; init; } = true;

    private List<string>? _dependsOn;

    /// <summary>硬依赖的模组 Id 列表（DependedModules）；反序列化为 null 时 getter 兜底。</summary>
    public List<string> DependsOn
    {
        get => _dependsOn ??= new();
        set => _dependsOn = value;
    }

    private List<string>? _loadAfterThis;

    /// <summary>声明应排在本模组之后的模组 Id（ModulesToLoadAfterThis）；null 时 getter 兜底。</summary>
    public List<string> LoadAfterThis
    {
        get => _loadAfterThis ??= new();
        set => _loadAfterThis = value;
    }

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Id : Name;
}
