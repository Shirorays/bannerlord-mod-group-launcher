using System;
using System.IO;
using BannerlordGroupLauncher.Models;

namespace BannerlordGroupLauncher.Services;

/// <summary>界面布局状态本地 JSON 存取（ui-state.json）。读取 / 写入均做 IO 容错。</summary>
public sealed class UiStateRepository
{
    private readonly string _path;

    public UiStateRepository(string? path = null)
    {
        _path = path ?? AppPaths.UiStateFilePath;
        TryCreateDirectory(Path.GetDirectoryName(_path));
    }

    /// <summary>读取界面布局；文件不存在 / 损坏 / 不可读返回空状态。</summary>
    public UiState Load() =>
        PersistentJson.Read(_path, static () => new UiState());

    /// <summary>保存界面布局（原子写入）。</summary>
    public void Save(UiState state) => PersistentJson.Write(_path, state);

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
