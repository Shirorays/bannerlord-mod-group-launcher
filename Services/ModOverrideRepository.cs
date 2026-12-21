using System;
using System.IO;
using BannerlordGroupLauncher.Models;

namespace BannerlordGroupLauncher.Services;

/// <summary>
/// 模组本地定制（类型覆盖 / 备注）的 JSON 存取（mod-overrides.json），
/// 按模组 Id 跨扫描、跨重启保留。读取 / 写入均做 IO 容错。
/// </summary>
public sealed class ModOverrideRepository
{
    private readonly string _path;

    public ModOverrideRepository(string? path = null)
    {
        _path = path ?? AppPaths.ModOverrideFilePath;
        TryCreateDirectory(Path.GetDirectoryName(_path));
    }

    /// <summary>读取定制集合；文件不存在 / 损坏 / 不可读返回空集合。</summary>
    public ModOverrideSet Load() =>
        PersistentJson.Read(_path, static () => new ModOverrideSet());

    /// <summary>整体写回定制集合（原子写入）。</summary>
    public void Save(ModOverrideSet set) => PersistentJson.Write(_path, set);

    private static void TryCreateDirectory(string? directory)
    {
        if (string.IsNullOrEmpty(directory)) return;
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
