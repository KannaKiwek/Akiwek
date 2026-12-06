using System.IO;
using System;

namespace Skua.Manager.Avalonia.Services;

internal static class SkuaExecutableLocator
{
    public static string ExecutablePath { get; } = Resolve();

    public static string WorkingDirectory =>
        Path.GetDirectoryName(ExecutablePath) ?? AppContext.BaseDirectory;

    private static string Resolve()
    {
        string kiwekPath = Path.Combine(AppContext.BaseDirectory, "KannaKiwek.exe");
        if (File.Exists(kiwekPath))
            return kiwekPath;

        string kannaPath = Path.Combine(AppContext.BaseDirectory, "KannaSkua.exe");
        if (File.Exists(kannaPath))
            return kannaPath;

        string vibePath = Path.Combine(AppContext.BaseDirectory, "VibeSkua.exe");
        if (File.Exists(vibePath))
            return vibePath;

        string deployedPath = Path.Combine(AppContext.BaseDirectory, "Skua.exe");
        if (File.Exists(deployedPath))
            return deployedPath;

        string repositoryRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        string[] candidates =
        [
            Path.Combine(repositoryRoot, "Build", "KannaKiwek.exe"),
            Path.Combine(repositoryRoot, "KannaKiwek.App.Avalonia", "bin", "Release", "net9.0-windows", "KannaKiwek.exe"),
            Path.Combine(repositoryRoot, "KannaKiwek.App.Avalonia", "bin", "Release", "net9.0-windows", "win-x64", "KannaKiwek.exe"),
            Path.Combine(repositoryRoot, "KannaKiwek.App.Avalonia", "bin", "Debug", "net9.0-windows", "KannaKiwek.exe"),
            Path.Combine(repositoryRoot, "KannaKiwek.App.Avalonia", "bin", "Debug", "net9.0-windows", "win-x64", "KannaKiwek.exe")
        ];

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
                return candidate;
        }

        return File.Exists(kiwekPath) ? kiwekPath : (File.Exists(kannaPath) ? kannaPath : (File.Exists(vibePath) ? vibePath : deployedPath));
    }
}
