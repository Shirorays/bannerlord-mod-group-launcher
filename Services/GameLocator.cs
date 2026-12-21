using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace BannerlordGroupLauncher.Services;

/// <summary>
/// 自动识别骑砍 2 游戏安装目录。来源依次为：
/// Steam 注册表主路径 → libraryfolders.vdf 中的其他库 → 固定盘符下常见 Steam 目录兜底；
/// 候选目录必须含 <c>Modules\Native\SubModule.xml</c> 才判定有效。
/// </summary>
public static class GameLocator
{
    /// <summary>游戏根目录固定文件夹名。</summary>
    private const string GameFolderName = "Mount & Blade II Bannerlord";

    /// <summary>在候选目录中定位一个有效游戏根目录；找不到返回空串。</summary>
    public static string FindGameDirectory()
    {
        foreach (var candidate in EnumerateCandidates())
        {
            if (IsValidGameDirectory(candidate)) return candidate;
        }
        return string.Empty;
    }

    /// <summary>校验目录是否为有效游戏根目录（存在 Modules 且官方本体模组就位）。</summary>
    public static bool IsValidGameDirectory(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return false;
        try
        {
            if (!Directory.Exists(directory)) return false;
            var nativeModule = Path.Combine(directory, "Modules", "Native", "SubModule.xml");
            return File.Exists(nativeModule);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or DirectoryNotFoundException or NotSupportedException or ArgumentException)
        {
            CrashLogger.Log(ex, "校验游戏目录失败");
            return false;
        }
    }

    private static IEnumerable<string> EnumerateCandidates()
    {
        var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var steamPath = ReadSteamPath();
        if (!string.IsNullOrWhiteSpace(steamPath))
        {
            libraries.Add(steamPath);
            foreach (var lib in ParseLibraryFolders(steamPath))
                libraries.Add(lib);
        }

        // 注册表 / vdf 解析出的 Steam 库。
        foreach (var lib in libraries)
        {
            yield return Path.Combine(lib, "steamapps", "common", GameFolderName);
        }

        // 固定盘符兜底：每个驱动器根目录及常见二级 Steam 目录。
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed) continue;
            var root = drive.RootDirectory.FullName;
            yield return Path.Combine(root, "steamapps", "common", GameFolderName);
            yield return Path.Combine(root, "Steam", "steamapps", "common", GameFolderName);
            yield return Path.Combine(root, "SteamLibrary", "steamapps", "common", GameFolderName);
            yield return Path.Combine(root, "Program Files (x86)", "Steam", "steamapps", "common", GameFolderName);
        }
    }

    /// <summary>读 HKCU\Software\Valve\Steam 的 SteamPath（Steam 安装根，即主库）。</summary>
    private static string? ReadSteamPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            var raw = key?.GetValue("SteamPath") as string;
            if (string.IsNullOrWhiteSpace(raw)) return null;
            return Path.GetFullPath(raw);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or SecurityException or NotSupportedException or ArgumentException)
        {
            CrashLogger.Log(ex, "读取 Steam 注册表失败");
            return null;
        }
    }

    /// <summary>解析 libraryfolders.vdf 中所有 "path" 库路径；文件缺失 / 损坏时返回空序列。</summary>
    private static IEnumerable<string> ParseLibraryFolders(string steamPath)
    {
        var text = ReadVdfText(steamPath);
        if (text is null) yield break;

        // vdf 路径里反斜杠被写成双反斜杠，先还原成普通路径分隔符。
        foreach (Match match in Regex.Matches(text, @"""path""\s*""(?<p>[^""]+)"""))
        {
            var raw = match.Groups["p"].Value.Replace(@"\\", @"\");
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string full;
            try
            {
                full = Path.GetFullPath(raw);
            }
            catch (ArgumentException)
            {
                continue; // 路径非法，跳过该库。
            }
            yield return full;
        }
    }

    private static string? ReadVdfText(string steamPath)
    {
        var vdf = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
        try
        {
            if (!File.Exists(vdf)) return null;
            return File.ReadAllText(vdf);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            CrashLogger.Log(ex, "读取 Steam 库清单失败");
            return null;
        }
    }
}
