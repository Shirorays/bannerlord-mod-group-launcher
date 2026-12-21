using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BannerlordGroupLauncher.Models;

namespace BannerlordGroupLauncher.Services;

/// <summary>
/// 块模板（块预设）的本地 JSON 存取，存放在 AppData 的 group-presets 文件夹，可复制分享。
/// 读取 / 写入 / 枚举目录均做 IO 容错，异常记录到日志而不闪退。
/// </summary>
public sealed class GroupPresetRepository
{
    private readonly string _directory;

    public GroupPresetRepository(string? directory = null)
    {
        _directory = directory ?? AppPaths.GroupPresetDirectory;
        TryCreateDirectory(_directory);
    }

    /// <summary>是否已存在同名模板（忽略大小写）。</summary>
    public bool Exists(string name) =>
        ListNames().Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>列出所有模板名称（不含扩展名）；目录不可读时返回空列表。</summary>
    public List<string> ListNames()
    {
        try
        {
            return Directory.EnumerateFiles(_directory, "*.json")
                .Select(Path.GetFileNameWithoutExtension)
                .Where(n => n is not null)
                .Select(n => n!)
                .OrderBy(n => n)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            CrashLogger.Log(ex, $"枚举模板目录失败：{_directory}");
            return new List<string>();
        }
    }

    /// <summary>保存模板（同名覆盖，原子写入）。</summary>
    public void Save(GroupPreset preset)
    {
        var path = Path.Combine(_directory, PersistentJson.SanitizeFileName(preset.Name) + ".json");
        PersistentJson.Write(path, preset);
    }

    /// <summary>按名称读取模板；不存在 / 损坏 / 不可读返回 null。</summary>
    public GroupPreset? Load(string name)
    {
        var path = Path.Combine(_directory, PersistentJson.SanitizeFileName(name) + ".json");
        return PersistentJson.Read(path, static () => (GroupPreset?)null);
    }

    /// <summary>按名称删除模板；不存在或删除失败则忽略并记录日志。</summary>
    public void Delete(string name)
    {
        var path = Path.Combine(_directory, PersistentJson.SanitizeFileName(name) + ".json");
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            CrashLogger.Log(ex, $"删除模板文件失败：{path}");
        }
    }

    private static void TryCreateDirectory(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            CrashLogger.Log(ex, $"创建数据目录失败：{directory}");
        }
    }
}
