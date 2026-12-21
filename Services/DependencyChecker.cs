using BannerlordGroupLauncher.Models;

namespace BannerlordGroupLauncher.Services;

/// <summary>校验问题类型。</summary>
public enum IssueType
{
    /// <summary>缺少硬依赖。</summary>
    MissingDependency,

    /// <summary>依赖排在了被依赖项之后（顺序冲突）。</summary>
    OrderConflict,

    /// <summary>版本与要求不符。</summary>
    VersionMismatch,
}

/// <summary>一条依赖/顺序/版本问题。</summary>
public sealed record ModIssue(string ModId, IssueType Type, string? DependsOnId, string Message);

/// <summary>
/// 依赖与加载顺序校验。借鉴参考仓库 ModManager.Validate / BuildDependencies：
/// 检查硬依赖是否启用、是否排在被依赖项之前，以及版本是否匹配。
/// </summary>
public sealed class DependencyChecker
{
    /// <summary>
    /// 校验当前组合。
    /// </summary>
    /// <param name="allMods">扫描得到的全部已安装模组。</param>
    /// <param name="groups">当前预设中的模组块。</param>
    /// <param name="order">当前加载顺序条目。</param>
    public List<ModIssue> Check(IReadOnlyList<ModInfo> allMods, IEnumerable<ModGroup> groups, IEnumerable<LoadOrderEntry> order)
    {
        var byId = allMods.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
        var groupByKey = groups.ToDictionary(g => g.Key, StringComparer.OrdinalIgnoreCase);

        // 展开成有序的启用模组 Id 列表（块按块内成员顺序展开）。
        var enabledOrder = new List<string>();
        foreach (var entry in order)
        {
            if (!entry.Enabled) continue;

            if (entry.Kind == EntryKind.Group)
            {
                if (!groupByKey.TryGetValue(entry.RefKey, out var group)) continue;
                foreach (var member in group.Members.Where(m => m.Enabled))
                    enabledOrder.Add(member.ModId);
            }
            else
            {
                enabledOrder.Add(entry.RefKey);
            }
        }

        var enabledSet = new HashSet<string>(enabledOrder, StringComparer.OrdinalIgnoreCase);
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < enabledOrder.Count; i++) index[enabledOrder[i]] = i;

        var issues = new List<ModIssue>();

        foreach (var modId in enabledOrder)
        {
            if (!byId.TryGetValue(modId, out var mod)) continue;

            foreach (var dep in mod.DependsOn)
            {
                if (!enabledSet.Contains(dep))
                {
                    issues.Add(new ModIssue(mod.Id, IssueType.MissingDependency, dep,
                        $"缺少依赖模组：{dep}"));
                    continue;
                }

                // 依赖应当排在被依赖项之前；若依赖位置更靠后，记为顺序冲突。
                if (index.TryGetValue(dep, out var depIdx) && depIdx > index[mod.Id])
                {
                    issues.Add(new ModIssue(mod.Id, IssueType.OrderConflict, dep,
                        $"依赖 {dep} 排在了本模组之后，建议上移"));
                }
            }
        }

        // 版本校验：支持逐段通配符（如 v1.3.4.*、v1.3.*），空要求视为不校验。
        foreach (var group in groups)
        {
            foreach (var member in group.Members.Where(m => m.Enabled && !string.IsNullOrWhiteSpace(m.RequiredVersion)))
            {
                if (!byId.TryGetValue(member.ModId, out var mod)) continue;
                if (!ModVersion.MatchesPattern(member.RequiredVersion, mod.VersionString))
                {
                    issues.Add(new ModIssue(mod.Id, IssueType.VersionMismatch, member.RequiredVersion,
                        $"版本不符：要求 {member.RequiredVersion}，当前 {mod.VersionString}"));
                }
            }
        }

        return issues;
    }
}
