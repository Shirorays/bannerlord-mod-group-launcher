using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using BannerlordGroupLauncher.Models;

namespace BannerlordGroupLauncher.Services;

/// <summary>一条有序模组记录：Id + 是否启用。</summary>
public sealed record ModOrderEntry(string Id, bool Enabled);

/// <summary>
/// 把当前加载顺序与启用状态写回官方 LauncherData.xml。
/// 真实配置位于「我的文档\Mount and Blade II Bannerlord\Configs\LauncherData.xml」，
/// 节点结构：UserData / SingleplayerData / ModDatas / UserModData(Id, IsSelected)，
/// ModDatas 下 UserModData 的排列顺序即游戏加载顺序；另保留 MultiplayerData、DLLCheckData 等原有节点。
/// </summary>
public sealed class LauncherDataWriter
{
    /// <summary>写回游戏真实配置文件（先备份为 .bak，再替换单人模组列表，其余节点原样保留）。</summary>
    public void WriteReal(IList<ModOrderEntry> entries)
    {
        var path = AppPaths.LauncherDataFilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        if (File.Exists(path))
        {
            // 备份上一次的模组组合，便于回滚。
            File.Copy(path, path + ".bak", overwrite: true);
            var doc = new XmlDocument();
            doc.Load(path);
            ReplaceSingleplayerMods(doc, entries);
            Save(doc, path);
        }
        else
        {
            var doc = BuildNewDocument(entries);
            Save(doc, path);
        }
    }

    /// <summary>导出到指定路径（兼容旧的“导出 XML”按钮，仅写单人模组列表）。</summary>
    public void Write(string path, IList<ModOrderEntry> entries)
    {
        var doc = BuildNewDocument(entries);
        Save(doc, path);
    }

    private static void ReplaceSingleplayerMods(XmlDocument doc, IList<ModOrderEntry> entries)
    {
        var root = doc.DocumentElement;
        var singleplayer = root?.SelectSingleNode("SingleplayerData");
        if (singleplayer is null)
        {
            singleplayer = doc.CreateElement("SingleplayerData");
            root!.AppendChild(singleplayer);
        }

        var modDatas = singleplayer.SelectSingleNode("ModDatas");
        if (modDatas is null)
        {
            modDatas = doc.CreateElement("ModDatas");
            singleplayer.AppendChild(modDatas);
        }

        // 收集原有条目 Id，写回时把“未纳入当前顺序”的条目以未启用状态垫底保留，避免丢失 mod 记录。
        var existingIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (XmlNode child in modDatas.ChildNodes)
        {
            if (child.Name != "UserModData") continue;
            var id = child.SelectSingleNode("Id")?.InnerText;
            if (!string.IsNullOrWhiteSpace(id)) existingIds.Add(id);
        }

        var ourIds = new HashSet<string>(
            entries.Select(e => e.Id), StringComparer.OrdinalIgnoreCase);

        // 清掉原有单人模组条目，再按当前顺序重新写入。
        var toRemove = modDatas.ChildNodes.Cast<XmlNode>()
            .Where(n => n.Name == "UserModData").ToList();
        foreach (var node in toRemove) modDatas.RemoveChild(node);

        foreach (var entry in entries)
            modDatas.AppendChild(CreateUserModData(doc, entry));

        // 原有但当前顺序未管理的条目，追加到末尾并记为未启用。
        foreach (var leftover in existingIds.Where(id => !ourIds.Contains(id)))
            modDatas.AppendChild(CreateUserModData(doc, new ModOrderEntry(leftover, false)));
    }

    private static XmlDocument BuildNewDocument(IList<ModOrderEntry> entries)
    {
        var doc = new XmlDocument();
        doc.AppendChild(doc.CreateXmlDeclaration("1.0", "utf-8", null));

        var root = doc.CreateElement("UserData");
        root.SetAttribute("xmlns:xsd", "http://www.w3.org/2001/XMLSchema");
        root.SetAttribute("xmlns:xsi", "http://www.w3.org/2001/XMLSchema-instance");
        doc.AppendChild(root);

        var gameType = doc.CreateElement("GameType");
        gameType.InnerText = "Singleplayer";
        root.AppendChild(gameType);

        var singleplayer = doc.CreateElement("SingleplayerData");
        var modDatas = doc.CreateElement("ModDatas");
        foreach (var entry in entries)
            modDatas.AppendChild(CreateUserModData(doc, entry));
        singleplayer.AppendChild(modDatas);
        root.AppendChild(singleplayer);

        var multiplayer = doc.CreateElement("MultiplayerData");
        multiplayer.AppendChild(doc.CreateElement("ModDatas"));
        root.AppendChild(multiplayer);

        return doc;
    }

    private static XmlElement CreateUserModData(XmlDocument doc, ModOrderEntry entry)
    {
        var node = doc.CreateElement("UserModData");
        var id = doc.CreateElement("Id");
        id.InnerText = entry.Id ?? string.Empty;
        var selected = doc.CreateElement("IsSelected");
        selected.InnerText = entry.Enabled ? "true" : "false";
        node.AppendChild(id);
        node.AppendChild(selected);
        return node;
    }

    private static void Save(XmlDocument doc, string path)
    {
        var settings = new XmlWriterSettings
        {
            Indent = true,
            Encoding = new UTF8Encoding(true), // 原文件带 BOM，保持一致
        };
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var xml = XmlWriter.Create(stream, settings);
        doc.WriteTo(xml);
    }
}
