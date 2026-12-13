using System;
using System.IO;
using System.Runtime.InteropServices;
using Velopack.Locators;
#if WINDOWS || NET6_0_OR_GREATER
using Velopack.Windows;
#endif

namespace Skua.Shared.Avalonia.Utils;

public static class AppShortcutHelper
{
    public static bool IsInstalled()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        try
        {
            string appDir = AppContext.BaseDirectory;
            if (File.Exists(Path.Combine(appDir, "..", "Update.exe")) ||
                File.Exists(Path.Combine(appDir, "sq.version")))
            {
                return true;
            }
        }
        catch
        {
        }

        try
        {
            if (VelopackLocator.Current?.CurrentlyInstalledVersion != null)
                return true;
        }
        catch
        {
        }

        return false;
    }

    public static void CreateOrUpdateShortcuts(bool createIfMissing = true)
    {
        if (!OperatingSystem.IsWindows())
            return;

        try
        {
            string appDir = AppContext.BaseDirectory;
            string clientExe = Path.Combine(appDir, "KannaKiwek.exe");
            if (!File.Exists(clientExe)) clientExe = Path.Combine(appDir, "KannaSkua.exe");
            if (!File.Exists(clientExe)) clientExe = Path.Combine(appDir, "VibeSkua.exe");
            string managerExe = Path.Combine(appDir, "KannaKiwek.Manager.exe");
            if (!File.Exists(managerExe)) managerExe = Path.Combine(appDir, "KannaSkua.Manager.exe");
            if (!File.Exists(managerExe)) managerExe = Path.Combine(appDir, "VibeSkua.Manager.exe");

            if (!File.Exists(clientExe) && !File.Exists(managerExe))
                return;

            string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            string startMenuDir = Environment.GetFolderPath(Environment.SpecialFolder.Programs);

            string[] targetDirs = new[] { desktopDir, startMenuDir };

            foreach (string dir in targetDirs)
            {
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                    continue;

                string clientLnk = Path.Combine(dir, "KannaKiwek.lnk");
                string managerLnk = Path.Combine(dir, "KannaKiwek Manager.lnk");

                // 1. Client shortcut (KannaKiwek.lnk -> KannaKiwek.exe)
                if (File.Exists(clientExe))
                {
                    bool needCreateClient = false;
                    if (File.Exists(clientLnk))
                    {
                        try
                        {
                            using var existingLink = new ShellLink(clientLnk);
                            string? target = existingLink.Target;
                            string? iconPath = existingLink.IconPath;
                            bool badTarget = string.IsNullOrEmpty(target)
                                || !File.Exists(target)
                                || target.Contains("Manager", StringComparison.OrdinalIgnoreCase);
                            bool badIcon = string.IsNullOrEmpty(iconPath)
                                || !File.Exists(iconPath)
                                || !string.Equals(Path.GetFullPath(iconPath), Path.GetFullPath(clientExe), StringComparison.OrdinalIgnoreCase);
                            if (badTarget || badIcon)
                            {
                                existingLink.Target = clientExe;
                                existingLink.WorkingDirectory = appDir;
                                existingLink.Description = "KannaKiwek - AQW Client";
                                existingLink.IconPath = clientExe;
                                existingLink.IconIndex = 0;
                                existingLink.Save();
                            }
                        }
                        catch
                        {
                            if (createIfMissing)
                                needCreateClient = true;
                        }
                    }
                    else if (createIfMissing)
                    {
                        needCreateClient = true;
                    }

                    if (needCreateClient)
                    {
                        try
                        {
                            using var clientLink = new ShellLink();
                            clientLink.Target = clientExe;
                            clientLink.WorkingDirectory = appDir;
                            clientLink.Description = "KannaKiwek - AQW Client";
                            clientLink.IconPath = clientExe;
                            clientLink.IconIndex = 0;
                            clientLink.Save(clientLnk);
                        }
                        catch
                        {
                        }
                    }
                }

                // 2. Manager shortcut (KannaKiwek Manager.lnk -> KannaKiwek.Manager.exe)
                if (File.Exists(managerExe))
                {
                    bool needCreateMgr = false;
                    if (File.Exists(managerLnk))
                    {
                        try
                        {
                            using var existingMgr = new ShellLink(managerLnk);
                            string? target = existingMgr.Target;
                            string? iconPath = existingMgr.IconPath;
                            bool badTarget = string.IsNullOrEmpty(target) || !File.Exists(target);
                            bool badIcon = string.IsNullOrEmpty(iconPath)
                                || !File.Exists(iconPath)
                                || !string.Equals(Path.GetFullPath(iconPath), Path.GetFullPath(managerExe), StringComparison.OrdinalIgnoreCase);
                            if (badTarget || badIcon)
                            {
                                existingMgr.Target = managerExe;
                                existingMgr.WorkingDirectory = appDir;
                                existingMgr.Description = "KannaKiwek Manager";
                                existingMgr.IconPath = managerExe;
                                existingMgr.IconIndex = 0;
                                existingMgr.Save();
                            }
                        }
                        catch
                        {
                            if (createIfMissing)
                                needCreateMgr = true;
                        }
                    }
                    else if (createIfMissing)
                    {
                        needCreateMgr = true;
                    }

                    if (needCreateMgr)
                    {
                        try
                        {
                            using var mgrLink = new ShellLink();
                            mgrLink.Target = managerExe;
                            mgrLink.WorkingDirectory = appDir;
                            mgrLink.Description = "KannaKiwek Manager";
                            mgrLink.IconPath = managerExe;
                            mgrLink.IconIndex = 0;
                            mgrLink.Save(managerLnk);
                        }
                        catch
                        {
                        }
                    }
                }
            }
            RefreshShellIconCache();
        }
        catch
        {
        }
    }

    private const uint WM_SETICON = 0x0080;
    private static readonly IntPtr ICON_SMALL = new(0);
    private static readonly IntPtr ICON_BIG = new(1);
    private const int SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string AppID);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconExW(string lpszFile, int nIconIndex, out IntPtr phiconLarge, out IntPtr phiconSmall, uint nIcons);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    public static void SetProcessAppId(string appId)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(appId))
            return;
        try { SetCurrentProcessExplicitAppUserModelID(appId); } catch { }
    }

    public static void ApplyNativeWindowIcon(IntPtr hwnd, string? appId = null)
    {
        if (!OperatingSystem.IsWindows() || hwnd == IntPtr.Zero)
            return;

        if (!string.IsNullOrWhiteSpace(appId))
            SetProcessAppId(appId);

        try
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                return;

            if (ExtractIconExW(exePath, 0, out IntPtr largeIcon, out IntPtr smallIcon, 1) > 0)
            {
                if (largeIcon != IntPtr.Zero)
                    SendMessage(hwnd, WM_SETICON, ICON_BIG, largeIcon);
                if (smallIcon != IntPtr.Zero)
                    SendMessage(hwnd, WM_SETICON, ICON_SMALL, smallIcon);
                else if (largeIcon != IntPtr.Zero)
                    SendMessage(hwnd, WM_SETICON, ICON_SMALL, largeIcon);
            }
        }
        catch { }
    }

    public static void RefreshShellIconCache()
    {
        if (!OperatingSystem.IsWindows())
            return;
        try { SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero); } catch { }
    }

    public static void RemoveClientShortcuts()
    {
        if (!OperatingSystem.IsWindows())
            return;

        try
        {
            string appDir = AppContext.BaseDirectory;
            string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            string startMenuDir = Environment.GetFolderPath(Environment.SpecialFolder.Programs);

            foreach (string dir in new[] { desktopDir, startMenuDir })
            {
                if (string.IsNullOrWhiteSpace(dir))
                    continue;

                foreach (string name in new[] { "KannaKiwek.lnk", "KannaSkua.lnk", "VibeSkua.lnk" })
                {
                    string clientLnk = Path.Combine(dir, name);
                    if (File.Exists(clientLnk))
                    {
                        try
                        {
                            using var link = new ShellLink(clientLnk);
                            string? target = link.Target;
                            if (target != null && (target.StartsWith(appDir, StringComparison.OrdinalIgnoreCase) || target.Contains("Skua", StringComparison.OrdinalIgnoreCase)))
                            {
                                File.Delete(clientLnk);
                            }
                        }
                        catch
                        {
                        }
                    }
                }
            }
            RefreshShellIconCache();
        }
        catch
        {
        }
    }
}
