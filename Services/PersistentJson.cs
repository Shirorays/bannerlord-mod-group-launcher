using System;
using System.IO;
using System.Text.Json;

namespace BannerlordGroupLauncher.Services;

/// <summary>
/// JSON 本地持久化辅助：统一序列化选项、容错读取与原子写入。
/// 读取覆盖文件缺失 / 损坏 / IO 占用 / 权限不足等异常；写入先落临时文件再替换目标，
/// 避免写到一半崩溃留下半截 JSON。持久化层异常只记录日志，不直接闪退。
/// </summary>
public static class PersistentJson
{
    /// <summary>共享序列化选项（缩进输出、属性名忽略大小写）。</summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>读取并反序列化；文件缺失 / 损坏 / IO 异常时返回工厂提供的空实例。</summary>
    public static T Read<T>(string path, Func<T> factory)
    {
        try
        {
            if (!File.Exists(path)) return factory();
            var json = File.ReadAllText(path);
            return string.IsNullOrWhiteSpace(json) ? factory() : Deserialize<T>(json, factory);
        }
        catch (Exception ex) when (IsIoOrJson(ex))
        {
            CrashLogger.Log(ex, $"读取文件失败：{path}");
            return factory();
        }
    }

    private static T Deserialize<T>(string json, Func<T> factory)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, Options) ?? factory();
        }
        catch (JsonException ex)
        {
            CrashLogger.Log(ex, "JSON 解析失败");
            return factory();
        }
    }

    /// <summary>原子写入：先写临时文件，再替换目标文件；写失败记录日志且不抛出。</summary>
    public static void Write(string path, object data)
    {
        string? tmp = null;
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(data, Options);
            tmp = Path.Combine(dir ?? ".", $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
            File.WriteAllText(tmp, json);

            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
        catch (Exception ex) when (IsIoOrJson(ex))
        {
            CrashLogger.Log(ex, $"写入文件失败：{path}");
            TryCleanupTemp(dir: Path.GetDirectoryName(path), path: path, tmp);
        }
    }

    private static void TryCleanupTemp(string? dir, string path, string? tmp)
    {
        try
        {
            if (tmp is not null && File.Exists(tmp)) File.Delete(tmp);
            if (string.IsNullOrEmpty(dir)) return;
            foreach (var leftover in Directory.EnumerateFiles(dir, $".{Path.GetFileName(path)}.*.tmp"))
                File.Delete(leftover);
        }
        catch
        {
            // 清理临时文件失败忽略。
        }
    }

    /// <summary>清洗文件名：null / 空白回退“未命名”，非法字符替换为下划线并去首尾空白。</summary>
    public static string SanitizeFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "未命名";
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name.Trim();
    }

    /// <summary>判断异常是否属于持久化可容忍的 IO / JSON 类。</summary>
    private static bool IsIoOrJson(Exception ex) =>
        ex is JsonException
            or IOException
            or UnauthorizedAccessException
            or DirectoryNotFoundException
            or FileNotFoundException
            or NotSupportedException
            or ArgumentException
            or System.Security.SecurityException;
}
