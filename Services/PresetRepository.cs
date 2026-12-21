using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BannerlordGroupLauncher.Models;

namespace BannerlordGroupLauncher.Services;

/// <summary>
/// 预设的本地 JSON 存取。预设文件存放在 AppData 下的 presets 文件夹，可复制分享。
/// 读取 / 写入 / 枚举目录均做 IO 容错，异常记录到日志而不闪退。
/// </summary>
public sealed class PresetRepository
{
    private readonly string _directory;

    public PresetRepository(string? directory = null)
    {
        _directory = directory ?? AppPaths.PresetDirectory;
        TryCreateDirectory(_directory);
    }

    /// <summary>列出所有预设文件名（不含扩展名）；目录不可读时返回空列表。</summary>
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
            CrashLogger.Log(ex, $"枚举预设目录失败：{_directory}");
            return new List<string>();
        }
    }

    /// <summary>保存预设（同名覆盖，原子写入）。</summary>
    public void Save(ModPreset preset)
    {
        var path = Path.Combine(_directory, PersistentJson.SanitizeFileName(preset.Name) + ".json");
        PersistentJson.Write(path, preset);
    }

    /// <summary>按名称读取预设；不存在 / 损坏 / 不可读返回 null。</summary>
    public ModPreset? Load(string name)
    {
        var path = Path.Combine(_directory, PersistentJson.SanitizeFileName(name) + ".json");
        return PersistentJson.Read(path, static () => (ModPreset?)null);
    }

    /// <summary>按名称删除预设；不存在或删除失败则忽略并记录日志。</summary>
    public void Delete(string name)
    {
        var path = Path.Combine(_directory, PersistentJson.SanitizeFileName(name) + ".json");
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            CrashLogger.Log(ex, $"删除预设文件失败：{path}");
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
