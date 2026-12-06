using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Skua.Core.Interfaces;
using Skua.Core.Models;
using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Skua.Manager.Avalonia.ViewModels;

public partial class AppUpdaterViewModel : ObservableObject
{
    private readonly IDispatcherService _dispatcherService;
    private readonly ISettingsService _settingsService;
    private readonly IDialogService _dialogService;

    public AppUpdaterViewModel(
        IDispatcherService dispatcherService,
        ISettingsService settingsService,
        IDialogService dialogService)
    {
        _dispatcherService = dispatcherService;
        _settingsService = settingsService;
        _dialogService = dialogService;
        _sourceRepoPath = ResolveInitialRepoPath();
        RefreshLocalInfo();
    }

    [ObservableProperty]
    private string _sourceRepoPath = @"D:\KannaSkua-Source";

    [ObservableProperty]
    private string _currentVersionText = $"KannaKiwek V{ClientFileSources.DisplayVersion} (Patch Guard Active)";

    [ObservableProperty]
    private string _updateStatus = "Patch Guard active. Click 'Check Upstream' to check for new updates.";

    [ObservableProperty]
    private bool _isChecking;

    [ObservableProperty]
    private bool _updateAvailable;

    [ObservableProperty]
    private int _progressValue;

    [ObservableProperty]
    private string _buildLogText = string.Empty;

    public ObservableCollection<string> PendingCommits { get; } = new();

    partial void OnSourceRepoPathChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            _settingsService.Set("KannaSourceRepoPath", value.Trim());
        RefreshLocalInfo();
    }

    private string ResolveInitialRepoPath()
    {
        string saved = _settingsService.Get("KannaSourceRepoPath", string.Empty);
        if (!string.IsNullOrWhiteSpace(saved) && Directory.Exists(Path.Combine(saved, ".git")))
            return saved;

        string[] candidates =
        [
            @"D:\KannaSkua-Source",
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "KannaSkua-Source"))
        ];
        foreach (string c in candidates)
        {
            if (Directory.Exists(Path.Combine(c, ".git")))
                return c;
        }
        return @"D:\KannaSkua-Source";
    }

    private void RefreshLocalInfo()
    {
        string headFile = Path.Combine(AppContext.BaseDirectory, "upstream_head.txt");
        string upstreamHead = File.Exists(headFile) ? File.ReadAllText(headFile).Trim() : "unknown";
        if (upstreamHead.Length > 7)
            upstreamHead = upstreamHead[..7];

        CurrentVersionText = $"KannaKiwek V{ClientFileSources.DisplayVersion} • Upstream Base: {upstreamHead} • Patch Guard Active";
    }

    private void AppendLog(string line)
    {
        _dispatcherService.Invoke(() =>
        {
            BuildLogText = string.IsNullOrEmpty(BuildLogText)
                ? line
                : BuildLogText + Environment.NewLine + line;
        });
    }

    [RelayCommand]
    private async Task CheckForUpdate() => await CheckForUpdateAsync();

    public async Task CheckForUpdateAsync()
    {
        string repo = SourceRepoPath.Trim();
        if (!Directory.Exists(Path.Combine(repo, ".git")))
        {
            UpdateStatus = $"Source git repository not found at '{repo}'.";
            UpdateAvailable = false;
            return;
        }

        _dispatcherService.Invoke(() =>
        {
            IsChecking = true;
            UpdateStatus = "Checking upstream update server...";
            ProgressValue = 15;
            PendingCommits.Clear();
            BuildLogText = string.Empty;
        });

        try
        {
            (int fetchCode, string fetchOut) = await RunCommandAsync("git", $"-C \"{repo}\" fetch origin main");
            if (fetchCode != 0)
            {
                _dispatcherService.Invoke(() =>
                {
                    UpdateStatus = $"Git fetch failed: {fetchOut}";
                    UpdateAvailable = false;
                    ProgressValue = 0;
                });
                return;
            }

            (int logCode, string logOut) = await RunCommandAsync("git", $"-C \"{repo}\" log HEAD..origin/main --oneline -n 30");
            string[] lines = logCode == 0
                ? logOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                : Array.Empty<string>();

            _dispatcherService.Invoke(() =>
            {
                foreach (string l in lines)
                    PendingCommits.Add(l);

                if (lines.Length == 0)
                {
                    UpdateStatus = "Your KannaKiwek build is already up to date with upstream main!";
                    UpdateAvailable = false;
                }
                else
                {
                    UpdateStatus = $"{lines.Length} upstream commit(s) available to merge & rebuild.";
                    UpdateAvailable = true;
                }
                ProgressValue = 100;
            });
        }
        catch (Exception ex)
        {
            _dispatcherService.Invoke(() =>
            {
                UpdateStatus = $"Error checking upstream: {ex.Message}";
                UpdateAvailable = false;
            });
        }
        finally
        {
            _dispatcherService.Invoke(() => IsChecking = false);
        }
    }

    [RelayCommand]
    private async Task DownloadAndInstall() => await DownloadAndInstallAsync();

    public async Task DownloadAndInstallAsync()
    {
        string repo = SourceRepoPath.Trim();
        if (!Directory.Exists(Path.Combine(repo, ".git")))
        {
            _dialogService.ShowMessageBox($"Source git repository not found: {repo}", "KannaKiwek Safe Updater");
            return;
        }

        if (Process.GetProcessesByName("KannaKiwek").Length > 0 || Process.GetProcessesByName("KannaSkua").Length > 0)
        {
            bool? proceed = _dialogService.ShowMessageBox(
                "One or more KannaKiwek client windows are currently running.\n\n" +
                "Applying the rebuilt binaries will close running KannaKiwek & Manager windows and relaunch Manager.\nContinue?",
                "KannaKiwek Safe Updater",
                yesAndNo: true);
            if (proceed != true)
                return;
        }

        _dispatcherService.Invoke(() =>
        {
            IsChecking = true;
            ProgressValue = 5;
            BuildLogText = string.Empty;
            UpdateStatus = "Creating pre-merge backup tag...";
        });

        try
        {
            string tag = $"backup-auto-{DateTime.Now:yyyyMMdd-HHmmss}";
            await RunCommandAsync("git", $"-C \"{repo}\" tag {tag}");
            AppendLog($"[1/6] Created backup tag: {tag}");

            _dispatcherService.Invoke(() => { ProgressValue = 20; UpdateStatus = "Merging latest updates..."; });
            (int mergeCode, string mergeOut) = await RunCommandAsync("git", $"-C \"{repo}\" merge origin/main --no-edit");
            AppendLog(mergeOut);
            if (mergeCode != 0)
            {
                await RunCommandAsync("git", $"-C \"{repo}\" merge --abort");
                _dispatcherService.Invoke(() => UpdateStatus = "Merge conflict detected! Aborted safely without altering installed files.");
                return;
            }

            // Ensure newly added upstream projects target net9.0 when .NET 10 SDK is absent
            (int sdkCode, string sdkOut) = await RunCommandAsync("dotnet", "--list-sdks");
            if (sdkCode == 0 && !sdkOut.Contains("10.0."))
            {
                int retargeted = RetargetNewProjectsToNet9(repo);
                if (retargeted > 0)
                    AppendLog($"[2/6] Retargeted {retargeted} project(s) to net9.0 for local SDK compatibility.");
            }

            _dispatcherService.Invoke(() => { ProgressValue = 40; UpdateStatus = "Restoring NuGet packages..."; });
            (int restoreCode, string restoreOut) = await RunCommandAsync("dotnet", $"restore \"{Path.Combine(repo, "KannaKiwek.sln")}\"");
            if (restoreCode != 0)
            {
                AppendLog(restoreOut);
                _dispatcherService.Invoke(() => UpdateStatus = "dotnet restore failed. See build log.");
                return;
            }

            string[] projects =
            [
                @"KannaKiwek.App.Avalonia\KannaKiwek.App.Avalonia.csproj",
                @"KannaKiwek.Manager.Avalonia\KannaKiwek.Manager.Avalonia.csproj",
                @"KannaKiwek.Plugin.DailyTracker\KannaKiwek.Plugin.DailyTracker.csproj",
                @"KannaKiwek.Plugin.ButlerV5\KannaKiwek.Plugin.ButlerV5.csproj",
                @"KannaKiwek.Plugin.Cosmetics\KannaKiwek.Plugin.Cosmetics.csproj",
                @"KannaKiwek.Plugin.Omniscope\KannaKiwek.Plugin.Omniscope.csproj",
                @"KannaKiwek.Plugin.EventTracker\KannaKiwek.Plugin.EventTracker.csproj",
                @"KannaKiwek.Plugin.ArmyHub\KannaKiwek.Plugin.ArmyHub.csproj"
            ];

            int step = 0;
            foreach (string proj in projects)
            {
                step++;
                _dispatcherService.Invoke(() =>
                {
                    ProgressValue = 40 + (step * 7);
                    UpdateStatus = $"Building {Path.GetFileNameWithoutExtension(proj)}...";
                });
                (int buildCode, string buildOut) = await RunCommandAsync("dotnet", $"build \"{Path.Combine(repo, proj)}\" -c Release --no-restore -v minimal");
                if (buildCode != 0)
                {
                    AppendLog(buildOut);
                    _dispatcherService.Invoke(() => UpdateStatus = $"Build failed on {proj}.");
                    return;
                }
                AppendLog($"[3/6] Built {proj}");
            }

            _dispatcherService.Invoke(() => { ProgressValue = 85; UpdateStatus = "Packaging AS3 & staging Build folder..."; });
            string pkgScript = Path.Combine(repo, "BuildTools", "package-build.ps1");
            (int pkgCode, string pkgOut) = await RunCommandAsync("powershell", $"-NoProfile -ExecutionPolicy Bypass -File \"{pkgScript}\" -RootDir \"{repo}\"");
            AppendLog(pkgOut);
            if (pkgCode != 0)
            {
                _dispatcherService.Invoke(() => UpdateStatus = "Packaging failed. See build log.");
                return;
            }

            string buildDir = Path.Combine(repo, "Build");
            if (!File.Exists(Path.Combine(buildDir, "KannaKiwek.exe")) || !File.Exists(Path.Combine(buildDir, "KannaKiwek.Manager.exe")))
            {
                _dispatcherService.Invoke(() => UpdateStatus = "Packaging completed without KannaKiwek binaries.");
                return;
            }

            (_, string originSha) = await RunCommandAsync("git", $"-C \"{repo}\" rev-parse origin/main");
            File.WriteAllText(Path.Combine(buildDir, "upstream_head.txt"), originSha.Trim(), Encoding.UTF8);

            await RunCommandAsync("git", $"-C \"{repo}\" add -A");
            await RunCommandAsync("git", $"-C \"{repo}\" -c user.name=\"KannaKiwek Updater\" -c user.email=\"kannakiwek@local\" commit -m \"chore: sync and rebuild after upstream merge\"");

            _dispatcherService.Invoke(() => { ProgressValue = 98; UpdateStatus = "Applying update & restarting KannaKiwek Manager..."; });
            LaunchApplyScriptAndExit(buildDir, AppContext.BaseDirectory);
        }
        catch (Exception ex)
        {
            AppendLog($"ERROR: {ex.Message}");
            _dispatcherService.Invoke(() => UpdateStatus = $"Error updating: {ex.Message}");
        }
        finally
        {
            _dispatcherService.Invoke(() => IsChecking = false);
        }
    }

    private static int RetargetNewProjectsToNet9(string repo)
    {
        int count = 0;
        foreach (string csproj in Directory.GetFiles(repo, "*.csproj", SearchOption.AllDirectories))
        {
            string txt = File.ReadAllText(csproj);
            if (txt.Contains("<TargetFramework>net10.0", StringComparison.Ordinal))
            {
                string updated = Regex.Replace(txt, "<TargetFramework>net10\\.0", "<TargetFramework>net9.0");
                File.WriteAllText(csproj, updated, Encoding.UTF8);
                count++;
            }
        }
        return count;
    }

    private static void LaunchApplyScriptAndExit(string buildDir, string installDir)
    {
        string cleanInstall = installDir.TrimEnd('\\', '/');
        string scriptPath = Path.Combine(Path.GetTempPath(), $"KannaKiwek_ApplyUpdate_{Environment.ProcessId}.ps1");
        string ps = $@"
$ErrorActionPreference = 'SilentlyContinue'
$mgrPid = {Environment.ProcessId}
Wait-Process -Id $mgrPid -Timeout 15
Get-Process -Name 'KannaKiwek','KannaKiwek.Manager','KannaSkua','KannaSkua.Manager' | Stop-Process -Force
Start-Sleep -Milliseconds 600
Get-ChildItem -Path '{buildDir}' -File | Copy-Item -Destination '{cleanInstall}' -Force
foreach ($sub in @('Assemblies','plugins','FFDec')) {{
    $srcSub = Join-Path '{buildDir}' $sub
    $dstSub = Join-Path '{cleanInstall}' $sub
    if (Test-Path $dstSub) {{ Remove-Item $dstSub -Recurse -Force }}
    if (Test-Path $srcSub) {{ Copy-Item $srcSub $dstSub -Recurse -Force }}
}}
Start-Process -FilePath '{Path.Combine(cleanInstall, "KannaKiwek.Manager.exe")}' -WorkingDirectory '{cleanInstall}'
Remove-Item -LiteralPath $MyInvocation.MyCommand.Path -Force
";
        File.WriteAllText(scriptPath, ps, Encoding.UTF8);
        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        });
        Environment.Exit(0);
    }

    private static async Task<(int ExitCode, string Output)> RunCommandAsync(string fileName, string arguments)
    {
        using Process proc = new()
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };

        StringBuilder sb = new();
        proc.Start();
        string stdOut = await proc.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        string stdErr = await proc.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await proc.WaitForExitAsync().ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(stdOut)) sb.AppendLine(stdOut.Trim());
        if (!string.IsNullOrWhiteSpace(stdErr)) sb.AppendLine(stdErr.Trim());
        return (proc.ExitCode, sb.ToString().Trim());
    }
}
