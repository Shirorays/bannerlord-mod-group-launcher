using System;
using System.IO;
using BannerlordGroupLauncher.Models;

namespace BannerlordGroupLauncher.Services;

/// <summary>
/// 会话状态本地 JSON 存取（session.json），记录最后生效的预设名。
/// 读取 / 写入均做 IO 容错，异常记录到日志而不闪退。
/// </summary>
public sealed class SessionRepository
{
    private readonly string _path;

    public SessionRepository(string? path = null)
    {
        _path = path ?? AppPaths.SessionFilePath;
        TryCreateDirectory(Path.GetDirectoryName(_path));
    }

    /// <summary>读取会话状态；文件不存在 / 损坏 / 不可读返回空状态。</summary>
    public SessionState Load() =>
        PersistentJson.Read(_path, static () => new SessionState());

    /// <summary>保存会话状态（原子写入）。</summary>
    public void Save(SessionState state) => PersistentJson.Write(_path, state);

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
