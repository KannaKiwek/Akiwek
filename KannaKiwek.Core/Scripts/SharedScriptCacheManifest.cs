using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Skua.Core.Scripts;

public sealed class ScriptIncludeCacheEntry
{
    public string FilePath { get; set; } = string.Empty;
    public long LastWriteTicks { get; set; }
    public long Length { get; set; }
    public string IncludeName { get; set; } = string.Empty;
    public string DllPath { get; set; } = string.Empty;
}

public sealed class ScriptCacheManifest
{
    public Guid SkuaCoreMvid { get; set; }
    public string MainScriptPath { get; set; } = string.Empty;
    public long MainLastWriteTicks { get; set; }
    public long MainLength { get; set; }
    public string MainDllPath { get; set; } = string.Empty;
    public List<ScriptIncludeCacheEntry> Includes { get; set; } = new();
    public List<string> ExtraRefs { get; set; } = new();
}

/// <summary>
/// Cross-process lock-free script compilation manifest cache.
/// When a script and all its transitive includes are unchanged, tabs 2..N load the
/// precompiled main and include DLLs directly without initializing Roslyn.
/// </summary>
public static class SharedScriptCacheManifest
{
    private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = false };

    public static string ComputeManifestKey(string fullScriptPath, long lastWriteTicks, long fileLength, Guid skuaCoreMvid)
    {
        string normalized = Path.GetFullPath(fullScriptPath);
        string input = $"{normalized.ToLowerInvariant()}|{lastWriteTicks}|{fileLength}|{skuaCoreMvid:N}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(hash.AsSpan(0, 16)).ToLowerInvariant();
    }

    public static string GetManifestPath(string cacheDir, string manifestKey)
        => Path.Combine(cacheDir, "manifests", $"{manifestKey}.json");

    public static bool TryLoadValidManifest(string cacheDir, string manifestKey, Guid currentCoreMvid, out ScriptCacheManifest? manifest)
    {
        manifest = null;
        try
        {
            string path = GetManifestPath(cacheDir, manifestKey);
            if (!File.Exists(path))
                return false;

            string json;
            using (FileStream fs = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (StreamReader sr = new(fs, Encoding.UTF8))
            {
                json = sr.ReadToEnd();
            }

            ScriptCacheManifest? candidate = JsonSerializer.Deserialize<ScriptCacheManifest>(json, _jsonOptions);
            if (candidate is null || candidate.SkuaCoreMvid != currentCoreMvid)
                return false;

            if (!Compiler.FastVerifyAssembly(candidate.MainDllPath))
                return false;

            foreach (ScriptIncludeCacheEntry inc in candidate.Includes)
            {
                if (string.IsNullOrEmpty(inc.FilePath) || string.IsNullOrEmpty(inc.DllPath))
                    return false;

                FileInfo fi = new(inc.FilePath);
                if (!fi.Exists || fi.LastWriteTimeUtc.Ticks != inc.LastWriteTicks || fi.Length != inc.Length)
                    return false;

                if (!Compiler.FastVerifyAssembly(inc.DllPath))
                    return false;
            }

            foreach (string extraRef in candidate.ExtraRefs)
            {
                if (!File.Exists(extraRef))
                    return false;
            }

            manifest = candidate;
            return true;
        }
        catch
        {
            manifest = null;
            return false;
        }
    }

    public static void SaveManifestAtomic(string cacheDir, string manifestKey, ScriptCacheManifest manifest)
    {
        try
        {
            string manifestsDir = Path.Combine(cacheDir, "manifests");
            if (!Directory.Exists(manifestsDir))
                Directory.CreateDirectory(manifestsDir);

            string targetPath = GetManifestPath(cacheDir, manifestKey);
            string tmpPath = $"{targetPath}.{Environment.ProcessId}.tmp";
            string json = JsonSerializer.Serialize(manifest, _jsonOptions);
            File.WriteAllText(tmpPath, json, Encoding.UTF8);
            File.Move(tmpPath, targetPath, overwrite: true);
        }
        catch
        {
            // Non-fatal: cache miss fallback will recompile on next run.
        }
    }
}
