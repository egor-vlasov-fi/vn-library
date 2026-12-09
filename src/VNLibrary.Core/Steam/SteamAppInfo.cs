using System.Text;

namespace VNLibrary.Core.Steam;

/// <summary>v1.39 what Steam itself records about one app: its type ("Game", "Demo", …) and, for a demo, the full game it belongs to.</summary>
public sealed record SteamAppKind(int AppId, string? Type, int? ParentAppId, string? Name)
{
    public bool IsDemo => string.Equals(Type, "demo", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// v1.39 reads Steam's local app cache (<c>appcache\appinfo.vdf</c>, binary VDF) for a few AppIDs: offline, read-only, no Steam
/// API or network request. Formats 27, 28 and 29 (29 keeps key names in a string table at the end of the file). Only the
/// <c>common</c> section's <c>type</c>, <c>parent</c> and <c>name</c> are taken; anything unreadable is skipped (the caller then
/// falls back to VNDB or the user's own choice).
/// </summary>
public static class SteamAppInfo
{
    private const uint V27 = 0x07564427, V28 = 0x07564428, V29 = 0x07564429;

    public static string PathFor(string steamRoot) => Path.Combine(steamRoot, "appcache", "appinfo.vdf");

    /// <summary>The apps asked for that the cache knows (others are simply missing from the result).</summary>
    public static Dictionary<int, SteamAppKind> Read(string steamRoot, IEnumerable<int> appIds)
    {
        var want = appIds.Where(a => a > 0).ToHashSet();
        var result = new Dictionary<int, SteamAppKind>();
        if (want.Count == 0) return result;
        var path = PathFor(steamRoot);
        if (!File.Exists(path)) return result;
        byte[] b;
        try { b = File.ReadAllBytes(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Steam app info: {path} not read: {ex.Message}"); return result; }
        try { Parse(b, want, result); }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or InvalidDataException or DecoderFallbackException) { Log.Warn($"Steam app info: {path} not understood: {ex.Message}"); }
        return result;
    }

    /// <summary>Parses the file's bytes (exposed for tests).</summary>
    public static void Parse(byte[] b, HashSet<int> want, Dictionary<int, SteamAppKind> result)
    {
        if (b.Length < 8) return;
        uint magic = BitConverter.ToUInt32(b, 0);
        if (magic is not (V27 or V28 or V29)) throw new InvalidDataException($"unknown appinfo format 0x{magic:X8}");
        int pos = 8;
        string[]? strings = null;
        long end = b.Length;
        if (magic == V29)
        {
            long tableAt = BitConverter.ToInt64(b, 8);
            pos = 16;
            if (tableAt <= 16 || tableAt >= b.Length) throw new InvalidDataException("bad string table offset");
            strings = ReadStringTable(b, (int)tableAt);
            end = tableAt;
        }
        int header = magic == V27 ? 40 : 60; // after appid + size: state, last update, token, sha1 (+ binary sha1 from 28)
        while (pos + 8 <= end)
        {
            int appId = BitConverter.ToInt32(b, pos);
            if (appId == 0) break;
            int size = BitConverter.ToInt32(b, pos + 4);
            int next = pos + 8 + size;
            if (size <= 0 || next > end) break;
            if (want.Contains(appId))
            {
                int p = pos + 8 + header;
                var root = ReadObject(b, ref p, next, strings);
                var common = Child(Child(root, "appinfo") ?? root, "common");
                if (common is not null)
                {
                    string? type = common.GetValueOrDefault("type") as string;
                    int? parent = common.GetValueOrDefault("parent") switch
                    {
                        string s when int.TryParse(s, out int v) && v > 0 => v,
                        int v when v > 0 => v,
                        _ => null,
                    };
                    result[appId] = new SteamAppKind(appId, type, parent, common.GetValueOrDefault("name") as string);
                }
                if (result.Count == want.Count) return;
            }
            pos = next;
        }
    }

    private static Dictionary<string, object>? Child(Dictionary<string, object>? o, string key) =>
        o is null ? null : o.FirstOrDefault(kv => string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)).Value as Dictionary<string, object>;

    private static string[] ReadStringTable(byte[] b, int at)
    {
        int n = BitConverter.ToInt32(b, at);
        if (n < 0 || n > 4_000_000) throw new InvalidDataException("bad string count");
        var list = new string[n];
        int p = at + 4;
        for (int i = 0; i < n; i++) list[i] = CString(b, ref p, b.Length);
        return list;
    }

    private static string CString(byte[] b, ref int p, long end)
    {
        int e = Array.IndexOf(b, (byte)0, p, (int)(end - p));
        if (e < 0) throw new InvalidDataException("unterminated string");
        var s = Encoding.UTF8.GetString(b, p, e - p);
        p = e + 1;
        return s;
    }

    private static Dictionary<string, object> ReadObject(byte[] b, ref int p, int end, string[]? strings)
    {
        var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        while (p < end)
        {
            byte t = b[p++];
            if (t == 8) return d; // end of object
            string key;
            if (strings is not null)
            {
                int i = BitConverter.ToInt32(b, p); p += 4;
                key = i >= 0 && i < strings.Length ? strings[i] : "";
            }
            else key = CString(b, ref p, end);
            switch (t)
            {
                case 0: d[key] = ReadObject(b, ref p, end, strings); break;
                case 1: d[key] = CString(b, ref p, end); break;
                case 2: d[key] = BitConverter.ToInt32(b, p); p += 4; break;
                case 3: d[key] = BitConverter.ToSingle(b, p); p += 4; break;
                case 7: d[key] = BitConverter.ToUInt64(b, p); p += 8; break;
                case 10: d[key] = BitConverter.ToInt64(b, p); p += 8; break;
                default: throw new InvalidDataException($"value type {t}");
            }
        }
        return d;
    }
}
