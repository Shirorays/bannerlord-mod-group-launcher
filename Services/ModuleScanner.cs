using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using BannerlordGroupLauncher.Models;

namespace BannerlordGroupLauncher.Services;

/// <summary>
/// 扫描游戏 Modules 目录，解析每个模组的 SubModule.xml。
/// 借鉴自参考仓库 BannerLord.Common/Xml/Module.cs，去掉旧框架依赖。
/// </summary>
public sealed class ModuleScanner
{
    /// <summary>扫描指定 Modules 目录，返回解析成功的模组列表；单个坏目录跳过继续。</summary>
    public List<ModInfo> Scan(string modulesDirectory)
    {
        var result = new List<ModInfo>();
        if (string.IsNullOrWhiteSpace(modulesDirectory) || !Directory.Exists(modulesDirectory)) return result;

        string[] dirs;
        try
        {
            dirs = Directory.GetDirectories(modulesDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            CrashLogger.Log(ex, $"枚举模组目录失败：{modulesDirectory}");
            return result;
        }

        foreach (var dir in dirs)
        {
            try
            {
                var mod = TryLoadModule(Path.GetFileName(dir), dir, isWorkshop: false);
                if (mod is not null) result.Add(mod);
            }
            catch (Exception ex)
            {
                CrashLogger.Log(ex, $"解析模组失败：{dir}");
            }
        }

        return result;
    }

    /// <summary>
    /// 扫描 Steam 创意工坊目录（workshop\content\261550）。工坊条目下 SubModule.xml
    /// 可能在条目根目录或再套一层目录，故按递归查找 SubModule.xml 的方式解析，按 Id 由调用方去重。
    /// </summary>
    public List<ModInfo> ScanWorkshop(string workshopDirectory)
    {
        var result = new List<ModInfo>();
        if (string.IsNullOrWhiteSpace(workshopDirectory) || !Directory.Exists(workshopDirectory)) return result;

        string[] files;
        try
        {
            files = Directory.GetFiles(workshopDirectory, "SubModule.xml", SearchOption.AllDirectories);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            CrashLogger.Log(ex, $"枚举工坊目录失败：{workshopDirectory}");
            return result;
        }

        foreach (var file in files)
        {
            try
            {
                var dir = Path.GetDirectoryName(file);
                if (string.IsNullOrEmpty(dir)) continue;
                var mod = TryLoadModule(Path.GetFileName(dir), dir, isWorkshop: true);
                if (mod is not null) result.Add(mod);
            }
            catch (Exception ex)
            {
                CrashLogger.Log(ex, $"解析工坊模组失败：{file}");
            }
        }

        return result;
    }

    /// <summary>由游戏根目录推导 Steam 工坊内容目录（steamapps\workshop\content\261550）；目录非法时返回空串。</summary>
    public static string ResolveWorkshopDirectory(string gameDirectory)
    {
        if (string.IsNullOrWhiteSpace(gameDirectory)) return string.Empty;
        try
        {
            // GameDirectory = <SteamLibrary>\steamapps\common\Mount & Blade II Bannerlord
            return Path.GetFullPath(Path.Combine(gameDirectory, "..", "..", "workshop", "content", "261550"));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            CrashLogger.Log(ex, "推导工坊目录失败");
            return string.Empty;
        }
    }

    private static ModInfo? TryLoadModule(string directoryName, string directoryFull, bool isWorkshop)
    {
        var file = Path.Combine(directoryFull, "SubModule.xml");
        if (!File.Exists(file)) return null;

        XmlDocument doc;
        try
        {
            doc = new XmlDocument();
            doc.Load(file);
        }
        catch (XmlException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            CrashLogger.Log(ex, $"读取 SubModule.xml 失败：{file}");
            return null;
        }

        var moduleNode = doc.SelectSingleNode("Module");
        if (moduleNode is null) return null;

        var id = GetValue(moduleNode, "Id");
        var name = GetValue(moduleNode, "Name");
        if (string.IsNullOrWhiteSpace(id)) return null;

        var sizeBytes = DirectorySize(directoryFull);

        var info = new ModInfo
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(name) ? id : name,
            VersionString = GetValue(moduleNode, "Version"),
            Description = GetValue(moduleNode, "Description"),
            RequiredBaseVersion = GetValue(moduleNode, "RequiredBaseVersion"),
            DependencyVersion = ResolveDependencyVersion(moduleNode),
            SizeBytes = sizeBytes,
            Directory = directoryName,
            FullDirectory = directoryFull,
            IsWorkshop = isWorkshop,
            ModuleType = GetValue(moduleNode, "ModuleType"),
            Singleplayer = !string.Equals(GetValue(moduleNode, "ModuleCategory"), "Multiplayer", StringComparison.OrdinalIgnoreCase),
            Category = Classify(moduleNode, directoryFull, sizeBytes),
        };

        foreach (var dep in GetChildIds(moduleNode, "DependedModules", "DependedModule"))
            info.DependsOn.Add(dep);

        foreach (var after in GetChildIds(moduleNode, "ModulesToLoadAfterThis", "Module"))
            info.LoadAfterThis.Add(after);

        return info;
    }

    /// <summary>递归统计目录总字节数；跳过 junction / 符号链接等重解析点，避免重复计数与循环。</summary>
    private static long DirectorySize(string directoryFull)
    {
        long total = 0;
        var stack = new Stack<string>();
        stack.Push(directoryFull);

        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            string[] files;
            string[] subDirs;
            try
            {
                files = Directory.GetFiles(dir);
                subDirs = Directory.GetDirectories(dir);
            }
            catch (DirectoryNotFoundException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            catch (IOException) { continue; }

            foreach (var file in files)
            {
                try { total += new FileInfo(file).Length; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            foreach (var sub in subDirs)
            {
                try
                {
                    var attrs = File.GetAttributes(sub);
                    if (!attrs.HasFlag(FileAttributes.ReparsePoint)) stack.Push(sub);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        return total;
    }

    private static readonly HashSet<string> OfficialIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "Native", "Sandbox", "SandBoxCore", "StoryMode", "CustomBattle", "Multiplayer"
    };

    /// <summary>解析依赖官方本体模组声明的版本（优先 Metadata version，其次 DependentVersion），清洗占位 / 脏值。</summary>
    private static string ResolveDependencyVersion(XmlNode moduleNode)
    {
        var meta = moduleNode.SelectNodes("DependedModuleMetadatas/DependedModuleMetadata");
        if (meta is not null)
        {
            foreach (XmlNode n in meta)
            {
                var id = n.Attributes?["id"]?.InnerText;
                var v = n.Attributes?["version"]?.InnerText;
                if (OfficialIds.Contains(id ?? "") && IsCleanVersion(v)) return CleanVersion(v);
            }
        }

        var dep = moduleNode.SelectNodes("DependedModules/DependedModule");
        if (dep is not null)
        {
            foreach (XmlNode n in dep)
            {
                var id = n.Attributes?["Id"]?.InnerText;
                var v = n.Attributes?["DependentVersion"]?.InnerText;
                if (OfficialIds.Contains(id ?? "") && IsCleanVersion(v)) return CleanVersion(v);
            }
        }

        return string.Empty;
    }

    private static bool IsCleanVersion(string? v)
    {
        if (string.IsNullOrWhiteSpace(v) || v == "$gameversion$") return false;
        var trimmed = v.Trim().TrimStart('v');
        return trimmed.Length > 0 && char.IsDigit(trimmed[0]);
    }

    private static string CleanVersion(string? v) => "v" + (v ?? string.Empty).Trim().TrimStart('v').Trim();

    private static string GetValue(XmlNode parent, string nodeName)
    {
        var node = parent.SelectSingleNode(nodeName);
        return node?.Attributes?["value"]?.InnerText ?? string.Empty;
    }

    private static List<string> GetChildIds(XmlNode parent, string parentNode, string childNode)
    {
        var list = new List<string>();
        var container = parent.SelectSingleNode(parentNode);
        if (container is null) return list;

        var nodes = container.SelectNodes(childNode);
        if (nodes is null) return list;
        foreach (XmlNode child in nodes)
        {
            var id = child.Attributes?["Id"]?.InnerText
                     ?? child.Attributes?["id"]?.InnerText;
            if (!string.IsNullOrWhiteSpace(id)) list.Add(id);
        }

        return list;
    }

    /// <summary>阵营 / 剧本类节点（王国、势力、文化、聚落、队伍模板、宗教、概念）。</summary>
    private static readonly HashSet<string> KingdomNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Kingdoms", "Factions", "SPCultures", "Settlements", "partyTemplates",
        "Religions", "Concepts", "CustomBattleScenes"
    };

    /// <summary>角色 / 美化类节点（人物、英雄、体型、装备 roster、怪物）。</summary>
    private static readonly HashSet<string> CharNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "NPCCharacters", "Heroes", "BodyProperties", "EquipmentRosters", "Monsters"
    };

    /// <summary>武器 / 锻造类节点（武器描述、锻造部件、锻造模板）。</summary>
    private static readonly HashSet<string> WeaponNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "WeaponDescriptions", "CraftingPieces", "CraftingTemplates"
    };

    /// <summary>物品 / 护甲类节点（物品、词条、徽章、体型等）。</summary>
    private static readonly HashSet<string> ItemNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Items", "ItemTraits", "ItemModifiers", "BannerIcons", "ItemAttributeOverrides",
        "ItemModifierGroups", "SkeletonScales"
    };

    private static readonly HashSet<string> SceneDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "Prefabs", "SceneObj", "SceneEditData", "NavMeshPrefabs"
    };

    private const long LargeModBytes = 100L * 1024 * 1024;

    /// <summary>依据 Xml 节点类型、是否带 DLL、场景资源目录与目录体量推断模组细分类别。</summary>
    private static string Classify(XmlNode moduleNode, string directoryFull, long sizeBytes)
    {
        var mt = GetValue(moduleNode, "ModuleType");
        if (mt == "Official") return "官方本体";
        if (mt == "OfficialOptional") return "官方可选";

        var xmlIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nodes = moduleNode.SelectNodes("//XmlName");
        if (nodes is not null)
        {
            foreach (XmlNode n in nodes)
            {
                var v = n.Attributes?["id"]?.InnerText;
                if (!string.IsNullOrWhiteSpace(v)) xmlIds.Add(v);
            }
        }

        var dlls = moduleNode.SelectNodes("//DLLName");
        var hasDll = dlls is { Count: > 0 };

        var hasSceneDir = false;
        try
        {
            hasSceneDir = Directory.EnumerateDirectories(directoryFull)
                .Any(p => SceneDirs.Contains(Path.GetFileName(p)));
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or UnauthorizedAccessException or IOException)
        {
            CrashLogger.Log(ex, $"枚举场景目录失败：{directoryFull}");
        }

        var kingdom = xmlIds.Overlaps(KingdomNames);
        var weapon = xmlIds.Overlaps(WeaponNames);
        var item = xmlIds.Overlaps(ItemNames);
        var chara = xmlIds.Overlaps(CharNames);

        if (kingdom)
        {
            // 体量大的阵营 / 剧本整合归为大型剧本；带商人事件等轻量剧本节点的装备包仍归装备类，小剧本单列。
            if (sizeBytes >= LargeModBytes) return "大型剧本";
            if (weapon) return "武器/装备";
            if (item) return "物品/护甲";
            return "小剧本/事件";
        }
        if (weapon) return "武器/装备";
        if (item) return "物品/护甲";
        if (chara) return "角色/美化";
        if (hasDll) return "功能/代码";
        if (hasSceneDir) return "场景/环境";
        return "其他/未分类";
    }
}
