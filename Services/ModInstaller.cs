using System.IO;
using System.Xml;
using SharpCompress.Archives;
using BannerlordGroupLauncher.Models;

namespace BannerlordGroupLauncher.Services;

/// <summary>压缩包安装结果：成功安装的模组、按 Id 跳过的重复项、警告与错误信息。</summary>
public sealed class InstallResult
{
    /// <summary>本次成功安装的模组 Id。</summary>
    public List<string> Installed { get; } = new();

    /// <summary>因 Id 已存在 / 目标目录已存在而跳过的模组 Id。</summary>
    public List<string> Duplicates { get; } = new();

    /// <summary>解析失败或被跳过的模组目录名（非致命）。</summary>
    public List<string> Warnings { get; } = new();

    /// <summary>致命错误信息；为空表示流程完成。</summary>
    public string? Error { get; set; }
}

/// <summary>
/// 把模组压缩包（ZIP / 7Z / RAR）解压并安装到游戏 Modules 目录。
/// 只落地文件到左侧 Modules，不改动右侧加载顺序；重复 Id / 同名目录跳过，不覆盖已有模组。
/// </summary>
public sealed class ModInstaller
{
    /// <summary>
    /// 安装压缩包。
    /// </summary>
    /// <param name="archivePath">压缩包完整路径。</param>
    /// <param name="modulesDirectory">游戏 Modules 目录。</param>
    /// <param name="installedIds">当前已安装模组 Id 集合（忽略大小写），会随新安装项就地追加。</param>
    public InstallResult Install(string archivePath, string modulesDirectory, ISet<string> installedIds)
    {
        var result = new InstallResult();

        if (string.IsNullOrWhiteSpace(archivePath) || !File.Exists(archivePath))
        {
            result.Error = "压缩包不存在。";
            return result;
        }
        if (string.IsNullOrWhiteSpace(modulesDirectory) || !Directory.Exists(modulesDirectory))
        {
            result.Error = "Modules 目录不存在，请先选择游戏目录。";
            return result;
        }

        var temp = Path.Combine(Path.GetTempPath(), "BLA_Install_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            Extract(archivePath, temp);

            string[] xmls;
            try
            {
                xmls = Directory.GetFiles(temp, "SubModule.xml", SearchOption.AllDirectories);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
            {
                result.Error = $"解压后扫描模组失败：{ex.Message}";
                return result;
            }

            if (xmls.Length == 0)
            {
                result.Error = "压缩包内未找到 SubModule.xml，不是有效的骑砍 2 模组包。";
                return result;
            }

            var roots = xmls
                .Select(x => Path.GetDirectoryName(x)!)
                .Where(d => !string.IsNullOrEmpty(d))
                .Distinct(StringComparer.OrdinalIgnoreCase);

            foreach (var root in roots)
            {
                var id = ReadModuleId(Path.Combine(root, "SubModule.xml"));
                if (string.IsNullOrWhiteSpace(id))
                {
                    result.Warnings.Add(Path.GetFileName(root));
                    continue;
                }

                if (installedIds.Contains(id, StringComparer.OrdinalIgnoreCase))
                {
                    result.Duplicates.Add(id);
                    continue;
                }

                var folderName = Path.GetFileName(root);
                // 压缩包根目录无外层文件夹时，用压缩包名作为模组目录名。
                if (string.Equals(root, temp, StringComparison.OrdinalIgnoreCase))
                    folderName = Path.GetFileNameWithoutExtension(archivePath);

                var target = Path.Combine(modulesDirectory, folderName);
                if (Directory.Exists(target))
                {
                    result.Duplicates.Add(id);
                    continue;
                }

                CopyDirectory(root, target);
                installedIds.Add(id);
                result.Installed.Add(id);
            }

            return result;
        }
        catch (Exception ex)
        {
            CrashLogger.Log(ex, "安装压缩包失败");
            result.Error = $"安装失败：{ex.Message}";
            return result;
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
            {
                CrashLogger.Log(ex, "清理安装临时目录失败");
            }
        }
    }

    /// <summary>用 SharpCompress 解压到临时目录，并过滤路径越界条目。</summary>
    private static void Extract(string archivePath, string temp)
    {
        using var archive = ArchiveFactory.OpenArchive(archivePath);
        var tempFull = Path.GetFullPath(temp);
        var prefix = tempFull.EndsWith(Path.DirectorySeparatorChar)
            ? tempFull
            : tempFull + Path.DirectorySeparatorChar;

        foreach (var entry in archive.Entries)
        {
            if (entry.IsDirectory || string.IsNullOrWhiteSpace(entry.Key)) continue;
            if (entry.Key.EndsWith('/') || entry.Key.EndsWith(Path.DirectorySeparatorChar)) continue;

            var rel = entry.Key.Replace('/', Path.DirectorySeparatorChar);
            var full = Path.GetFullPath(Path.Combine(tempFull, rel));
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue; // 拒绝 `..` 逃逸

            var parent = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

            using var src = entry.OpenEntryStream();
            using var dst = File.Create(full);
            src.CopyTo(dst);
        }
    }

    /// <summary>递归拷贝目录。</summary>
    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);

        foreach (var dir in Directory.GetDirectories(source))
            CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
    }

    /// <summary>从 SubModule.xml 读取模组 Id；解析失败返回空串。</summary>
    private static string ReadModuleId(string xmlPath)
    {
        try
        {
            var doc = new XmlDocument();
            doc.Load(xmlPath);
            var id = doc.SelectSingleNode("Module/Id")?.Attributes?["value"]?.InnerText;
            return (id ?? string.Empty).Trim();
        }
        catch (XmlException) { return string.Empty; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            CrashLogger.Log(ex, $"读取模组 Id 失败：{xmlPath}");
            return string.Empty;
        }
    }
}
