using System.Collections.ObjectModel;
using BannerlordGroupLauncher.Models;

namespace BannerlordGroupLauncher.Services;

/// <summary>
/// 依赖自动排序方案：把块与独立项分两层做拓扑排序。
/// 第一层「块内」：同一成员块内部，按依赖关系理顺成员先后，成员不跨块移动；
/// 第二层「块级」：把每个块视为不可分割整体，与独立项一起按跨块依赖排先后。
/// 官方本体不特殊固定前置；未勾选（禁用）的模组同样参与排序。
/// </summary>
public sealed class DependencyTopoSorter
{
    /// <summary>块级顺序中的一个占位条目（块或独立项）。</summary>
    public sealed record PlanEntry(EntryKind Kind, string RefKey);

    /// <summary>单个块排序后的成员 Id 顺序。</summary>
    public sealed record SortedBlock(string Key, List<string> MemberIds);

    /// <summary>整体排序结果：块内顺序 + 块级穿插顺序。</summary>
    public sealed record SortedPlan(List<SortedBlock> Blocks, List<PlanEntry> Order);

    private static readonly StringComparer IdComparer = StringComparer.OrdinalIgnoreCase;

    /// <summary>
    /// 依据依赖关系对当前块与顺序做两层拓扑排序。
    /// </summary>
    /// <param name="allMods">扫描得到的全部模组（用于查依赖声明）。</param>
    /// <param name="groups">当前模组块。</param>
    /// <param name="order">当前加载顺序条目。</param>
    public SortedPlan Sort(IReadOnlyList<ModInfo> allMods, IReadOnlyList<ModGroup> groups, IReadOnlyList<LoadOrderEntry> order)
    {
        var byId = new Dictionary<string, ModInfo>(IdComparer);
        foreach (var mod in allMods)
        {
            if (!string.IsNullOrWhiteSpace(mod.Id)) byId[mod.Id] = mod;
        }

        // 已加入右侧的模组 Id 集合（块成员 + 独立项），缺失 / 未加入的依赖不参与建边。
        var activeIds = new HashSet<string>(IdComparer);
        foreach (var group in groups)
        {
            foreach (var member in group.Members) activeIds.Add(member.ModId);
        }
        foreach (var entry in order)
        {
            if (entry.Kind == EntryKind.Standalone) activeIds.Add(entry.RefKey);
        }

        // 第一层：块内成员拓扑排序。
        var sortedBlocks = new List<SortedBlock>();
        foreach (var group in groups)
        {
            var members = group.Members.Select(m => m.ModId).ToList();
            var ordered = TopoWithin(members, byId, activeIds);
            sortedBlocks.Add(new SortedBlock(group.Key, ordered));
        }

        // 第二层：块级拓扑排序。节点为「块」(G:<key>) 与「独立项」(S:<modId>)。
        // 模组 Id -> 所属节点；独立项节点用其自身 Id。
        var nodeOfMod = new Dictionary<string, string>(IdComparer);
        foreach (var group in groups)
        {
            foreach (var member in group.Members) nodeOfMod[member.ModId] = "G:" + group.Key;
        }
        foreach (var entry in order)
        {
            if (entry.Kind == EntryKind.Standalone) nodeOfMod[entry.RefKey] = "S:" + entry.RefKey;
        }

        var nodes = new HashSet<string>();
        var edges = new Dictionary<string, HashSet<string>>();
        var indegree = new Dictionary<string, int>();

        foreach (var entry in order)
        {
            if (entry.Kind == EntryKind.Group) nodes.Add("G:" + entry.RefKey);
            else nodes.Add("S:" + entry.RefKey);
        }

        void AddEdge(string from, string to)
        {
            if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) return;
            if (!nodes.Contains(from) || !nodes.Contains(to)) return;
            edges.TryGetValue(from, out var next);
            if (next is null) edges[from] = next = new HashSet<string>(IdComparer);
            if (next.Add(to)) indegree[to] = indegree.GetValueOrDefault(to) + 1;
        }

        foreach (var modId in activeIds)
        {
            if (!byId.TryGetValue(modId, out var info)) continue;
            if (!nodeOfMod.TryGetValue(modId, out var node)) continue;

            // 硬依赖 DependedModules：本模组依赖 dep，dep 必须在前，边 dep→this。
            foreach (var dep in info.DependsOn)
            {
                if (!activeIds.Contains(dep)) continue;               // 缺失 / 未加入，跳过边
                if (!nodeOfMod.TryGetValue(dep, out var depNode)) continue;
                AddEdge(depNode, node);
            }

            // 后置声明 ModulesToLoadAfterThis：列出的 after 在本模组之后加载，本模组在前，边 this→after。
            foreach (var after in info.LoadAfterThis)
            {
                if (!activeIds.Contains(after)) continue;
                if (!nodeOfMod.TryGetValue(after, out var afterNode)) continue;
                AddEdge(node, afterNode);
            }
        }

        // 块级稳定顺序：沿用当前 Order 条目先后，作为环兜底与同分依据。
        var stableNodeOrder = order
            .Select(e => e.Kind == EntryKind.Group ? "G:" + e.RefKey : "S:" + e.RefKey)
            .ToList();

        var orderedNodes = Kahn(nodes, edges, indegree, stableNodeOrder);

        var planOrder = new List<PlanEntry>();
        foreach (var node in orderedNodes)
        {
            if (node.StartsWith("G:", StringComparison.OrdinalIgnoreCase))
                planOrder.Add(new PlanEntry(EntryKind.Group, node.Substring(2)));
            else
                planOrder.Add(new PlanEntry(EntryKind.Standalone, node.Substring(2)));
        }

        return new SortedPlan(sortedBlocks, planOrder);
    }

    /// <summary>块内成员拓扑排序：边只在同块成员之间；环内剩余按原块内顺序兜底。</summary>
    private static List<string> TopoWithin(List<string> members, Dictionary<string, ModInfo> byId, HashSet<string> activeIds)
    {
        var nodes = new HashSet<string>(members, IdComparer);
        var edges = new Dictionary<string, HashSet<string>>();
        var indegree = new Dictionary<string, int>();

        void AddEdge(string from, string to)
        {
            if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) return;
            if (!nodes.Contains(from) || !nodes.Contains(to)) return;
            edges.TryGetValue(from, out var next);
            if (next is null) edges[from] = next = new HashSet<string>(IdComparer);
            if (next.Add(to)) indegree[to] = indegree.GetValueOrDefault(to) + 1;
        }

        foreach (var modId in members)
        {
            if (!byId.TryGetValue(modId, out var info)) continue;
            // 硬依赖：dep 在前，边 dep→this。
            foreach (var dep in info.DependsOn)
            {
                if (nodes.Contains(dep)) AddEdge(dep, modId);
            }
            // 后置声明：after 在 this 之后，边 this→after。
            foreach (var after in info.LoadAfterThis)
            {
                if (nodes.Contains(after)) AddEdge(modId, after);
            }
        }

        return Kahn(nodes, edges, indegree, members);
    }

    /// <summary>
    /// Kahn 拓扑排序；入度为 0 的节点先出队，同层按稳定顺序升序以保证可重复。
    /// 成环时队列耗尽，剩余节点按稳定顺序追加，避免死锁或丢模组。
    /// </summary>
    private static List<string> Kahn(HashSet<string> nodes, Dictionary<string, HashSet<string>> edges,
        Dictionary<string, int> indegree, List<string> stableOrder)
    {
        var stableIndex = new Dictionary<string, int>(IdComparer);
        for (var i = 0; i < stableOrder.Count; i++) stableIndex[stableOrder[i]] = i;

        var queue = new SortedSet<string>(Comparer<string>.Create((a, b) =>
        {
            var ia = stableIndex.TryGetValue(a, out var sa) ? sa : int.MaxValue;
            var ib = stableIndex.TryGetValue(b, out var sb) ? sb : int.MaxValue;
            return ia == ib ? string.Compare(a, b, StringComparison.OrdinalIgnoreCase) : ia.CompareTo(ib);
        }));

        var remaining = new HashSet<string>(nodes, IdComparer);
        foreach (var node in nodes)
        {
            if (indegree.GetValueOrDefault(node) == 0) queue.Add(node);
        }

        var result = new List<string>();
        while (queue.Count > 0)
        {
            var current = queue.Min!;
            queue.Remove(current);
            remaining.Remove(current);
            result.Add(current);

            if (edges.TryGetValue(current, out var nexts))
            {
                foreach (var next in nexts)
                {
                    indegree[next] = indegree.GetValueOrDefault(next) - 1;
                    if (indegree[next] == 0 && remaining.Contains(next)) queue.Add(next);
                }
            }
        }

        // 环兜底：剩余节点按稳定顺序追加。
        if (remaining.Count > 0)
        {
            var leftover = remaining.OrderBy(n => stableIndex.TryGetValue(n, out var si) ? si : int.MaxValue).ToList();
            result.AddRange(leftover);
        }

        return result;
    }
}
