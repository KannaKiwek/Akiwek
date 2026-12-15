using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace Skua.Core.Models.Native;

public sealed class RustDiscoveredChapter
{
    [JsonPropertyName("Name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("RelativeScriptPath")]
    public string RelativeScriptPath { get; set; } = string.Empty;

    [JsonPropertyName("FullScriptPath")]
    public string FullScriptPath { get; set; } = string.Empty;

    [JsonPropertyName("CheckSlot")]
    public int CheckSlot { get; set; }

    [JsonPropertyName("CheckValue")]
    public int CheckValue { get; set; }

    [JsonPropertyName("MatchedQuestsCount")]
    public int MatchedQuestsCount { get; set; }
}

/// <summary>
/// P/Invoke bridge to the native x86_64 Rust Core library (kannakiwek_rust.dll):
/// - Zero-Disk Win32 Named Shared-Memory IPC Bus (Local\KannaKiwek.RustArmyBus.v1)
/// - Multi-Core Rayon + DFA Regex Chapter/Quest &amp; Vault Snapshot Scanner
/// Falls back transparently to pure C# if the native DLL is not present.
/// </summary>
public static class KannaKiwekRustBridge
{
    private const string DllName = "kannakiwek_rust";
    private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = false };
    private static readonly Mutex _cmdWriteMutex = new(false, @"Local\KannaKiwek.RustArmyBus.CmdWrite");

    public static bool IsAvailable { get; }
    public static string EngineVersion { get; }

    static KannaKiwekRustBridge()
    {
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(KannaKiwekRustBridge).Assembly, ResolveNativeLibrary);
            if (OperatingSystem.IsWindows() && Environment.Is64BitProcess)
            {
                IntPtr ptr = kk_version(out nuint len);
                string? ver = TakeUtf8String(ptr, len);
                if (!string.IsNullOrWhiteSpace(ver))
                {
                    IsAvailable = true;
                    EngineVersion = ver;
                    return;
                }
            }
        }
        catch
        {
            // Graceful fallback to pure C# path
        }

        IsAvailable = false;
        EngineVersion = "C# Fallback (Native Rust DLL not loaded)";
    }

    private static IntPtr ResolveNativeLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, DllName, StringComparison.OrdinalIgnoreCase))
            return IntPtr.Zero;

        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        [
            Path.Combine(baseDir, "kannakiwek_rust.dll"),
            Path.Combine(baseDir, "Assemblies", "kannakiwek_rust.dll"),
            Path.Combine(Path.GetDirectoryName(assembly.Location) ?? baseDir, "kannakiwek_rust.dll")
        ];

        foreach (string path in candidates)
        {
            if (File.Exists(path) && NativeLibrary.TryLoad(path, out IntPtr handle))
                return handle;
        }

        return IntPtr.Zero;
    }

    private static string? TakeUtf8String(IntPtr ptr, nuint len)
    {
        if (ptr == IntPtr.Zero || len == 0)
            return null;
        try
        {
            int byteLen = checked((int)len);
            byte[] buf = new byte[byteLen];
            Marshal.Copy(ptr, buf, 0, byteLen);
            return Encoding.UTF8.GetString(buf);
        }
        finally
        {
            kk_free_buffer(ptr, len);
        }
    }

    private static byte[]? TakeBytes(IntPtr ptr, nuint len)
    {
        if (ptr == IntPtr.Zero || len == 0)
            return null;
        try
        {
            int byteLen = checked((int)len);
            byte[] buf = new byte[byteLen];
            Marshal.Copy(ptr, buf, 0, byteLen);
            return buf;
        }
        finally
        {
            kk_free_buffer(ptr, len);
        }
    }

    public static bool TryGetStats(out uint activeTabs, out ulong totalReads, out ulong totalWrites)
    {
        activeTabs = 0;
        totalReads = 0;
        totalWrites = 0;
        if (!IsAvailable)
            return false;
        try
        {
            return kk_shm_get_stats(out activeTabs, out totalReads, out totalWrites) != 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryWriteTelemetry(int pid, ArmyMemberTelemetry telemetry)
    {
        if (!IsAvailable || pid <= 0)
            return false;
        try
        {
            byte[] utf8 = JsonSerializer.SerializeToUtf8Bytes(telemetry, _jsonOptions);
            long hbMs = new DateTimeOffset(telemetry.LastHeartbeatUtc == default
                ? DateTime.UtcNow
                : DateTime.SpecifyKind(telemetry.LastHeartbeatUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
            return kk_shm_write_telemetry((uint)pid, utf8, (nuint)utf8.Length, hbMs) != 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryRemoveTelemetry(int pid)
    {
        if (!IsAvailable || pid <= 0)
            return false;
        try
        {
            return kk_shm_remove_telemetry((uint)pid) != 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryReadLiveMembers(TimeSpan staleThreshold, out List<ArmyMemberTelemetry> members)
    {
        members = [];
        if (!IsAvailable)
            return false;
        try
        {
            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long staleMs = Math.Max(1000L, (long)staleThreshold.TotalMilliseconds);
            IntPtr ptr = kk_shm_read_live_members(nowMs, staleMs, out nuint len);
            byte[]? raw = TakeBytes(ptr, len);
            if (raw == null || raw.Length == 0)
                return true;

            List<ArmyMemberTelemetry>? parsed = JsonSerializer.Deserialize<List<ArmyMemberTelemetry>>(raw, _jsonOptions);
            if (parsed != null)
                members = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryLoadConfig(string diskFallbackPath, out ArmySharedConfig config)
    {
        config = new ArmySharedConfig();
        if (!IsAvailable)
            return false;
        try
        {
            IntPtr ptr = kk_shm_read_config(out nuint len);
            byte[]? raw = TakeBytes(ptr, len);
            if (raw != null && raw.Length > 0)
            {
                ArmySharedConfig? parsed = JsonSerializer.Deserialize<ArmySharedConfig>(raw, _jsonOptions);
                if (parsed != null)
                {
                    config = parsed;
                    return true;
                }
            }

            // Shared memory not seeded yet on this boot: seed once from disk backup if available
            if (!string.IsNullOrWhiteSpace(diskFallbackPath) && File.Exists(diskFallbackPath))
            {
                try
                {
                    byte[] diskBytes = File.ReadAllBytes(diskFallbackPath);
                    ArmySharedConfig? fromDisk = JsonSerializer.Deserialize<ArmySharedConfig>(diskBytes, _jsonOptions);
                    if (fromDisk != null)
                    {
                        config = fromDisk;
                        kk_shm_write_config(diskBytes, (nuint)diskBytes.Length);
                        return true;
                    }
                }
                catch { }
            }

            byte[] defBytes = JsonSerializer.SerializeToUtf8Bytes(config, _jsonOptions);
            kk_shm_write_config(defBytes, (nuint)defBytes.Length);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TrySaveConfig(ArmySharedConfig config)
    {
        if (!IsAvailable)
            return false;
        try
        {
            byte[] utf8 = JsonSerializer.SerializeToUtf8Bytes(config, _jsonOptions);
            return kk_shm_write_config(utf8, (nuint)utf8.Length) != 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryGetCommandSeq(int targetPid, out long seq)
    {
        seq = 0;
        if (!IsAvailable)
            return false;
        try
        {
            long res = kk_shm_get_cmd_seq(targetPid > 0 ? (uint)targetPid : 0u);
            if (res < 0)
                return false;
            seq = res;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryReadCommandQueue(int targetPid, out ArmyCommandQueue queue)
    {
        queue = new ArmyCommandQueue();
        if (!IsAvailable)
            return false;
        try
        {
            IntPtr ptr = kk_shm_read_cmd_queue(targetPid > 0 ? (uint)targetPid : 0u, out nuint len);
            byte[]? raw = TakeBytes(ptr, len);
            if (raw == null || raw.Length == 0)
                return true;

            ArmyCommandQueue? parsed = JsonSerializer.Deserialize<ArmyCommandQueue>(raw, _jsonOptions);
            if (parsed != null)
                queue = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TrySendCommand(int targetPid, string action, Dictionary<string, string>? parameters = null)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(action))
            return false;

        bool acquired = false;
        try
        {
            try { acquired = _cmdWriteMutex.WaitOne(1500); }
            catch (AbandonedMutexException) { acquired = true; }

            if (!TryReadCommandQueue(targetPid, out ArmyCommandQueue queue))
                return false;

            long nextSeq = queue.LastSeq + 1;
            queue.LastSeq = nextSeq;
            queue.Commands.Add(new ArmyCommandEnvelope
            {
                Seq = nextSeq,
                CreatedUtc = DateTime.UtcNow,
                Action = action,
                Params = parameters != null
                    ? new Dictionary<string, string>(parameters, StringComparer.OrdinalIgnoreCase)
                    : new(StringComparer.OrdinalIgnoreCase)
            });

            if (queue.Commands.Count > 16)
                queue.Commands = queue.Commands.Skip(queue.Commands.Count - 16).ToList();

            byte[] utf8 = JsonSerializer.SerializeToUtf8Bytes(queue, _jsonOptions);
            return kk_shm_write_cmd_queue(targetPid > 0 ? (uint)targetPid : 0u, nextSeq, utf8, (nuint)utf8.Length) != 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (acquired)
            {
                try { _cmdWriteMutex.ReleaseMutex(); } catch { }
            }
        }
    }

    public static bool TryAppendActivityLog(string formattedLine)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(formattedLine))
            return false;
        try
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(formattedLine);
            return kk_shm_append_log(utf8, (nuint)utf8.Length) != 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryReadActivityLogs(out List<string> logs)
    {
        logs = [];
        if (!IsAvailable)
            return false;
        try
        {
            IntPtr ptr = kk_shm_read_logs(out nuint len);
            byte[]? raw = TakeBytes(ptr, len);
            if (raw == null || raw.Length == 0)
                return true;

            List<string>? parsed = JsonSerializer.Deserialize<List<string>>(raw, _jsonOptions);
            if (parsed != null)
                logs = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryDiscoverChapters(
        string scriptsRoot,
        string relativeFolder,
        string questDataPath,
        bool includeMember,
        out List<RustDiscoveredChapter> chapters)
    {
        chapters = [];
        if (!IsAvailable || string.IsNullOrWhiteSpace(scriptsRoot) || string.IsNullOrWhiteSpace(relativeFolder))
            return false;
        try
        {
            byte[] rootBytes = Encoding.UTF8.GetBytes(scriptsRoot);
            byte[] folderBytes = Encoding.UTF8.GetBytes(relativeFolder);
            byte[] questBytes = Encoding.UTF8.GetBytes(questDataPath ?? string.Empty);

            IntPtr ptr = kk_discover_chapters(
                rootBytes, (nuint)rootBytes.Length,
                folderBytes, (nuint)folderBytes.Length,
                questBytes, (nuint)questBytes.Length,
                includeMember ? 1 : 0,
                out nuint len);

            byte[]? raw = TakeBytes(ptr, len);
            if (raw == null || raw.Length == 0)
                return true;

            List<RustDiscoveredChapter>? parsed = JsonSerializer.Deserialize<List<RustDiscoveredChapter>>(raw, _jsonOptions);
            if (parsed != null)
                chapters = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryLoadVaultSnapshots(string vaultDir, out List<AccountVaultSnapshot> snapshots)
    {
        snapshots = [];
        if (!IsAvailable || string.IsNullOrWhiteSpace(vaultDir) || !Directory.Exists(vaultDir))
            return false;
        try
        {
            byte[] dirBytes = Encoding.UTF8.GetBytes(vaultDir);
            IntPtr ptr = kk_load_vault_snapshots(dirBytes, (nuint)dirBytes.Length, out nuint len);
            byte[]? raw = TakeBytes(ptr, len);
            if (raw == null || raw.Length == 0)
                return true;

            List<AccountVaultSnapshot>? parsed = JsonSerializer.Deserialize<List<AccountVaultSnapshot>>(raw, _jsonOptions);
            if (parsed != null)
                snapshots = parsed.Where(s => s != null && !string.IsNullOrWhiteSpace(s.Username)).ToList();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryWriteTabLocation(int pid, bool loggedIn, string username, string locationJson)
    {
        if (!IsAvailable || pid <= 0)
            return false;
        try
        {
            byte[] userBytes = Encoding.UTF8.GetBytes(username ?? string.Empty);
            byte[] jsonBytes = Encoding.UTF8.GetBytes(locationJson ?? string.Empty);
            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            return kk_shm_write_tab_location((uint)pid, loggedIn ? 1 : 0, userBytes, (nuint)userBytes.Length, jsonBytes, (nuint)jsonBytes.Length, nowMs) != 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryReadTabLocation(int pid, out bool loggedIn, out string? locationJson)
    {
        loggedIn = false;
        locationJson = null;
        if (!IsAvailable || pid <= 0)
            return false;
        try
        {
            IntPtr ptr = kk_shm_read_tab_location((uint)pid, out int li, out nuint len);
            if (li < 0)
                return false;
            loggedIn = li != 0;
            locationJson = TakeUtf8String(ptr, len);
            return !string.IsNullOrWhiteSpace(locationJson);
        }
        catch
        {
            return false;
        }
    }

    public static bool TryReadTabUsername(int pid, out bool loggedIn, out string? username)
    {
        loggedIn = false;
        username = null;
        if (!IsAvailable || pid <= 0)
            return false;
        try
        {
            IntPtr ptr = kk_shm_read_tab_username((uint)pid, out int li, out nuint len);
            if (li < 0)
                return false;
            loggedIn = li != 0;
            username = TakeUtf8String(ptr, len);
            return !string.IsNullOrWhiteSpace(username);
        }
        catch
        {
            return false;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void kk_free_buffer(IntPtr ptr, nuint len);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr kk_version(out nuint outLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int kk_shm_write_telemetry(uint pid, byte[] jsonPtr, nuint jsonLen, long heartbeatMs);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int kk_shm_remove_telemetry(uint pid);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr kk_shm_read_live_members(long nowMs, long staleMs, out nuint outLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr kk_shm_read_config(out nuint outLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int kk_shm_write_config(byte[] jsonPtr, nuint jsonLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern long kk_shm_get_cmd_seq(uint targetPid);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr kk_shm_read_cmd_queue(uint targetPid, out nuint outLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int kk_shm_write_cmd_queue(uint targetPid, long lastSeq, byte[] jsonPtr, nuint jsonLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int kk_shm_append_log(byte[] linePtr, nuint lineLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr kk_shm_read_logs(out nuint outLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int kk_shm_get_stats(out uint outActiveTabs, out ulong outReads, out ulong outWrites);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr kk_discover_chapters(
        byte[] scriptsRootPtr, nuint scriptsRootLen,
        byte[] relFolderPtr, nuint relFolderLen,
        byte[] questJsonPtr, nuint questJsonLen,
        int includeMember,
        out nuint outLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr kk_load_vault_snapshots(byte[] vaultDirPtr, nuint vaultDirLen, out nuint outLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int kk_shm_write_tab_location(uint pid, int loggedIn, byte[] userPtr, nuint userLen, byte[] jsonPtr, nuint jsonLen, long updatedMs);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr kk_shm_read_tab_location(uint pid, out int outLoggedIn, out nuint outLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr kk_shm_read_tab_username(uint pid, out int outLoggedIn, out nuint outLen);
}
