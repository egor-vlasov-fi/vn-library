using System.Text.Json;
using System.Text.Json.Serialization;

namespace VNLibrary.Core.Storage;

/// <summary>Atomic JSON read/write with a one-generation backup.</summary>
public static class JsonFile
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(fs, value, Options);
            fs.Flush(flushToDisk: true);
        }
        if (File.Exists(path))
            File.Replace(tmp, path, path + ".bak", ignoreMetadataErrors: true);
        else
            File.Move(tmp, path);
    }

    /// <summary>v1.44 the same atomic write (temporary file flushed to disk, then replaced with a one-generation backup) for bytes
    /// already serialized with <see cref="Options"/>.</summary>
    public static void WriteBytes(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(bytes);
            fs.Flush(flushToDisk: true);
        }
        if (File.Exists(path))
            File.Replace(tmp, path, path + ".bak", ignoreMetadataErrors: true);
        else
            File.Move(tmp, path);
    }

    /// <summary>Raw form of <see cref="Read{T}"/> (same backup fallback), for merging before deserializing.</summary>
    public static System.Text.Json.Nodes.JsonNode? ReadNode(string path)
    {
        foreach (var candidate in new[] { path, path + ".bak" })
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                using var fs = new FileStream(candidate, FileMode.Open, FileAccess.Read, FileShare.Read);
                var node = System.Text.Json.Nodes.JsonNode.Parse(fs, documentOptions: new JsonDocumentOptions
                    { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                if (node is System.Text.Json.Nodes.JsonObject) return node;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                Log.Error($"Could not read {candidate}", ex);
                if (candidate == path)
                {
                    try { File.Copy(path, path + $".corrupt-{DateTime.Now:yyyyMMddHHmmss}", true); } catch { }
                }
            }
        }
        return null;
    }

    public static void WriteNode(string path, System.Text.Json.Nodes.JsonNode node) => Write(path, node);

    /// <summary>Reads the file, falling back to the backup. A corrupt file is copied aside rather than lost.</summary>
    public static T? Read<T>(string path) where T : class
    {
        foreach (var candidate in new[] { path, path + ".bak" })
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                using var fs = new FileStream(candidate, FileMode.Open, FileAccess.Read, FileShare.Read);
                var value = JsonSerializer.Deserialize<T>(fs, Options);
                if (value is not null) return value;
            }
            catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException or UnauthorizedAccessException)
            {
                Log.Error($"Could not read {candidate}", ex);
                if (candidate == path)
                {
                    try { File.Copy(path, path + $".corrupt-{DateTime.Now:yyyyMMddHHmmss}", true); } catch { }
                }
            }
        }
        return null;
    }
}
