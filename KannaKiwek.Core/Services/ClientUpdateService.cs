using Newtonsoft.Json.Linq;
using Skua.Core.Interfaces;
using Skua.Core.Utils;

namespace Skua.Core.Services;

/// <summary>
/// KannaKiwek Patch Guard update service.
/// Prevents raw Velopack releases from overwriting custom KannaKiwek Ultra-Lean binaries,
/// while still checking upstream NinjaXz/VibeSkua main for newer commits.
/// </summary>
public class ClientUpdateService : IClientUpdateService
{
    private const string UpstreamCommitApi = "https://api.github.com/repos/NinjaXz/VibeSkua/commits/main";
    private readonly IDialogService _dialogService;
    private readonly ISettingsService _settingsService;
    private string? _latestCommitSha;
    private bool _updateAvailable;

    public ClientUpdateService(IDialogService dialogService, ISettingsService settingsService)
    {
        _dialogService = dialogService;
        _settingsService = settingsService;
    }

    public string? LatestVersion => _latestCommitSha;

    public bool UpdateAvailable => _updateAvailable;

    public bool UsingNightlyChannel => _settingsService.Get("UseNightlyBuilds", false);

    public async Task CheckForUpdateAsync()
    {
        try
        {
            string headFile = Path.Combine(AppContext.BaseDirectory, "upstream_head.txt");
            if (!File.Exists(headFile))
            {
                _updateAvailable = false;
                return;
            }

            string localHead = File.ReadAllText(headFile).Trim();
            using HttpRequestMessage req = new(HttpMethod.Get, UpstreamCommitApi);
            req.Headers.UserAgent.ParseAdd("KannaKiwek-PatchGuard/2.1.6");
            using HttpResponseMessage resp = await HttpClients.Default.SendAsync(req).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return;

            string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            JObject obj = JObject.Parse(json);
            string? remoteSha = obj["sha"]?.ToString();
            if (!string.IsNullOrWhiteSpace(remoteSha) && !string.Equals(localHead, remoteSha, StringComparison.OrdinalIgnoreCase))
            {
                _latestCommitSha = remoteSha[..Math.Min(7, remoteSha.Length)];
                _updateAvailable = true;
            }
            else
            {
                _latestCommitSha = null;
                _updateAvailable = false;
            }
        }
        catch
        {
            _updateAvailable = false;
        }
    }

    public Task DownloadUpdateAsync(IProgress<string>? progress)
    {
        progress?.Report("Patch Guard: Use KannaKiwek Manager -> Updater to sync & rebuild safely.");
        _dialogService.ShowMessageBox(
            "KannaKiwek Patch Guard blocked direct Velopack overwrite so your Ultra-Lean customizations are preserved.\n\n" +
            "Open KannaKiwek Manager -> Updater tab and click 'Sync, Rebuild & Apply' to merge upstream updates safely.",
            "KannaKiwek Patch Guard");
        return Task.CompletedTask;
    }
}
