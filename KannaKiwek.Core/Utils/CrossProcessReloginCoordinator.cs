using Newtonsoft.Json;
using Skua.Core.Models.Servers;

namespace Skua.Core.Utils;

/// <summary>
/// Coordinates relogin timing and healthy server failover across multiple running KannaKiwek processes
/// to prevent simultaneous login bursts (rate limits) and regroup accounts onto a healthy server.
/// </summary>
public static class CrossProcessReloginCoordinator
{
    private const string ReloginGateMutexName = @"Global\KannaKiwek.ReloginGate";
    private const string FailoverMutexName = @"Global\KannaKiwek.FleetFailover";
    private const int LatencyCacheTtlSeconds = 60;
    private const int FleetFailoverTtlSeconds = 180;

    private sealed class ServerLatencyCacheEntry
    {
        public string Name { get; set; } = string.Empty;
        public long Ping { get; set; }
        public ServerLatencyStatus LatencyStatus { get; set; }
    }

    private sealed class ServerLatencyCacheFile
    {
        public DateTime UpdatedUtc { get; set; }
        public List<ServerLatencyCacheEntry> Servers { get; set; } = new();
    }

    private sealed class FleetFailoverRecord
    {
        public DateTime RecordedUtc { get; set; }
        public string FromServer { get; set; } = string.Empty;
        public string ChosenServer { get; set; } = string.Empty;
    }

    private static string TabsDir
    {
        get
        {
            string dir = Path.Combine(Path.GetTempPath(), "VibeSkuaTabs");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static async Task WaitStaggeredSlotAsync(int spacingMs, CancellationToken token)
    {
        if (spacingMs <= 0)
            return;

        long waitTicks = 0;
        using (Mutex gate = new(false, ReloginGateMutexName))
        {
            bool acquired = false;
            try
            {
                acquired = gate.WaitOne(TimeSpan.FromSeconds(5));
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }

            if (acquired)
            {
                try
                {
                    string slotFile = Path.Combine(TabsDir, "relogin_slot.txt");
                    long nowTicks = DateTime.UtcNow.Ticks;
                    long nextAllowed = nowTicks;

                    if (File.Exists(slotFile))
                    {
                        string raw = File.ReadAllText(slotFile).Trim();
                        if (long.TryParse(raw, out long parsed) && parsed > nowTicks && (parsed - nowTicks) < TimeSpan.FromSeconds(30).Ticks)
                            nextAllowed = parsed;
                    }

                    long mySlot = Math.Max(nowTicks, nextAllowed);
                    waitTicks = Math.Max(0, mySlot - nowTicks);
                    long updatedNext = mySlot + TimeSpan.FromMilliseconds(spacingMs).Ticks;
                    File.WriteAllText(slotFile, updatedNext.ToString());
                }
                catch
                {
                }
                finally
                {
                    try { gate.ReleaseMutex(); } catch { }
                }
            }
        }

        if (waitTicks > 0)
        {
            TimeSpan delay = TimeSpan.FromTicks(waitTicks);
            if (delay > TimeSpan.FromSeconds(15))
                delay = TimeSpan.FromSeconds(15);
            await Task.Delay(delay, token).ConfigureAwait(false);
        }
    }

    public static async Task GetOrMeasureHealthyServersAsync(List<Server> candidates, CancellationToken token)
    {
        if (candidates.Count == 0)
            return;

        string cachePath = Path.Combine(TabsDir, "server_latency_cache.json");
        try
        {
            if (File.Exists(cachePath))
            {
                string json = File.ReadAllText(cachePath);
                ServerLatencyCacheFile? cached = JsonConvert.DeserializeObject<ServerLatencyCacheFile>(json);
                if (cached != null && (DateTime.UtcNow - cached.UpdatedUtc).TotalSeconds < LatencyCacheTtlSeconds && cached.Servers.Count > 0)
                {
                    ApplyCachedLatencies(candidates, cached.Servers);
                    return;
                }
            }
        }
        catch
        {
        }

        try
        {
            await ServerLatencyTester.MeasureAsync(candidates, cancellationToken: token).ConfigureAwait(false);

            ServerLatencyCacheFile updated = new()
            {
                UpdatedUtc = DateTime.UtcNow,
                Servers = candidates.Select(s => new ServerLatencyCacheEntry
                {
                    Name = s.Name ?? string.Empty,
                    Ping = s.Ping,
                    LatencyStatus = s.LatencyStatus
                }).ToList()
            };
            string tmpPath = $"{cachePath}.{Environment.ProcessId}.tmp";
            File.WriteAllText(tmpPath, JsonConvert.SerializeObject(updated));
            File.Move(tmpPath, cachePath, overwrite: true);
        }
        catch
        {
        }
    }

    public static string? TryGetFleetFailoverServer(string? disconnectedFromServer)
    {
        if (string.IsNullOrWhiteSpace(disconnectedFromServer))
            return null;

        try
        {
            string path = Path.Combine(TabsDir, "fleet_failover.json");
            if (!File.Exists(path))
                return null;

            FleetFailoverRecord? rec = JsonConvert.DeserializeObject<FleetFailoverRecord>(File.ReadAllText(path));
            if (rec == null || (DateTime.UtcNow - rec.RecordedUtc).TotalSeconds > FleetFailoverTtlSeconds)
                return null;

            return string.Equals(rec.FromServer, disconnectedFromServer, StringComparison.OrdinalIgnoreCase)
                ? rec.ChosenServer
                : null;
        }
        catch
        {
            return null;
        }
    }

    public static void RecordFleetFailoverServer(string? disconnectedFromServer, string chosenServer)
    {
        if (string.IsNullOrWhiteSpace(disconnectedFromServer) || string.IsNullOrWhiteSpace(chosenServer))
            return;

        using Mutex mtx = new(false, FailoverMutexName);
        bool acquired = false;
        try
        {
            acquired = mtx.WaitOne(TimeSpan.FromSeconds(2));
        }
        catch (AbandonedMutexException)
        {
            acquired = true;
        }

        if (!acquired)
            return;

        try
        {
            string path = Path.Combine(TabsDir, "fleet_failover.json");
            if (File.Exists(path))
            {
                FleetFailoverRecord? existing = JsonConvert.DeserializeObject<FleetFailoverRecord>(File.ReadAllText(path));
                if (existing != null
                    && (DateTime.UtcNow - existing.RecordedUtc).TotalSeconds <= FleetFailoverTtlSeconds
                    && string.Equals(existing.FromServer, disconnectedFromServer, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            FleetFailoverRecord rec = new()
            {
                RecordedUtc = DateTime.UtcNow,
                FromServer = disconnectedFromServer,
                ChosenServer = chosenServer
            };
            string tmpPath = $"{path}.{Environment.ProcessId}.tmp";
            File.WriteAllText(tmpPath, JsonConvert.SerializeObject(rec));
            File.Move(tmpPath, path, overwrite: true);
        }
        catch
        {
        }
        finally
        {
            try { mtx.ReleaseMutex(); } catch { }
        }
    }

    private static void ApplyCachedLatencies(List<Server> candidates, List<ServerLatencyCacheEntry> entries)
    {
        Dictionary<string, ServerLatencyCacheEntry> map = new(StringComparer.OrdinalIgnoreCase);
        foreach (ServerLatencyCacheEntry e in entries)
        {
            if (!string.IsNullOrWhiteSpace(e.Name))
                map[e.Name] = e;
        }

        foreach (Server s in candidates)
        {
            if (!string.IsNullOrWhiteSpace(s.Name) && map.TryGetValue(s.Name, out ServerLatencyCacheEntry? hit))
            {
                s.Ping = hit.Ping;
                s.LatencyStatus = hit.LatencyStatus;
            }
        }
    }
}
