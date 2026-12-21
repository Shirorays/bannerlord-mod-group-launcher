namespace BannerlordGroupLauncher.Models;

/// <summary>
/// 骑砍2模组版本号，形如 v2.4.3.251（前缀字母 + 主.次.修订[.变更集]）。
/// 骨架提供宽松解析、比较与逐段通配符匹配（如 v1.3.4.*、v1.3.*）。
/// </summary>
public readonly struct ModVersion : IEquatable<ModVersion>, IComparable<ModVersion>
{
    public int Major { get; }
    public int Minor { get; }
    public int Revision { get; }
    public int ChangeSet { get; }

    public ModVersion(int major, int minor, int revision, int changeSet)
    {
        Major = major;
        Minor = minor;
        Revision = revision;
        ChangeSet = changeSet;
    }

    public static ModVersion Empty { get; } = new(-1, -1, -1, -1);

    /// <summary>解析版本字符串；失败返回 <see cref="Empty"/>。</summary>
    public static ModVersion Parse(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return Empty;
        var parts = input.Trim().Split('.');
        if (parts.Length < 3) return Empty;

        string first = parts[0];
        if (first.Length > 0 && !char.IsDigit(first[0])) first = first[1..];

        if (!int.TryParse(first, out var major)) return Empty;
        if (!int.TryParse(parts[1], out var minor)) return Empty;
        if (!int.TryParse(parts[2], out var revision)) return Empty;
        int changeSet = parts.Length > 3 && int.TryParse(parts[3], out var cs) ? cs : 0;
        return new ModVersion(major, minor, revision, changeSet);
    }

    public bool IsEmpty => Major < 0;

    public bool Equals(ModVersion other) =>
        Major == other.Major && Minor == other.Minor &&
        Revision == other.Revision && ChangeSet == other.ChangeSet;

    public override bool Equals(object? obj) => obj is ModVersion other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Major, Minor, Revision, ChangeSet);

    public int CompareTo(ModVersion other)
    {
        var c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        if (c != 0) return c;
        c = Revision.CompareTo(other.Revision);
        if (c != 0) return c;
        return ChangeSet.CompareTo(other.ChangeSet);
    }

    public static bool operator ==(ModVersion a, ModVersion b) => a.Equals(b);
    public static bool operator !=(ModVersion a, ModVersion b) => !a.Equals(b);
    public static bool operator <(ModVersion a, ModVersion b) => a.CompareTo(b) < 0;
    public static bool operator >(ModVersion a, ModVersion b) => a.CompareTo(b) > 0;

    /// <summary>
    /// 按版本模式匹配实际版本。模式按点分段，段内 <c>*</c> 表示该段及之后任意：
    /// <list type="bullet">
    /// <item><c>v1.3.4.*</c>：主.次.修订固定，变更集任意；</item>
    /// <item><c>v1.3.*</c>：主.次固定，其后任意；</item>
    /// <item>空模式视为不校验，直接匹配通过。</item>
    /// </list>
    /// </summary>
    public static bool MatchesPattern(string? pattern, string? actual)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return true;
        if (string.IsNullOrWhiteSpace(actual)) return false;

        var reqParts = pattern.Trim().Split('.');
        var actParts = actual.Trim().Split('.');

        for (var i = 0; i < reqParts.Length; i++)
        {
            var req = reqParts[i].Trim();
            // 该段为空或 * 都视为通配，后续任意。
            if (req == "*" || req == string.Empty) return true;

            if (i >= actParts.Length) return false; // 模式要求具体值，实际版本缺段

            var act = actParts[i].Trim();
            if (i == 0)
            {
                req = StripPrefix(req);
                act = StripPrefix(act);
            }

            if (!int.TryParse(req, out var reqNum) || !int.TryParse(act, out var actNum))
            {
                if (!string.Equals(req, act, StringComparison.OrdinalIgnoreCase)) return false;
            }
            else if (reqNum != actNum)
            {
                return false;
            }
        }

        return true;
    }

    private static string StripPrefix(string segment) =>
        segment.Length > 0 && !char.IsDigit(segment[0]) ? segment[1..] : segment;
}
