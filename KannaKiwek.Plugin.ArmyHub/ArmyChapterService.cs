using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Skua.Core.Models;
using Skua.Core.Models.Native;

namespace Skua.Plugin.ArmyHub;

public sealed record ArmyChapterEntry(
    string Name,
    string RelativeScriptPath,
    string FullScriptPath,
    int CheckSlot,
    int CheckValue,
    int QuestCount);

public static partial class ArmyChapterService
{
    private sealed record QuestSlotInfo(int Slot, int Value);

    private static readonly object _lookupLock = new();
    private static Dictionary<int, QuestSlotInfo>? _questLookup;

    [GeneratedRegex(@"Story\.(?:KillQuest|MapItemQuest|BuyQuest|ChainQuest|QuestProgression)\s*\(\s*(\d+)", RegexOptions.Compiled)]
    private static partial Regex PrimaryQuestRegex();

    [GeneratedRegex(@"Story\.LegacyQuestManager\s*\([^)]*?new\s*(?:int\s*)?\[\s*\]\s*\{([^}]+)\}", RegexOptions.Singleline | RegexOptions.Compiled)]
    private static partial Regex LegacyQuestRegex();

    [GeneratedRegex(@"(?:Core\.isCompletedBefore|Core\.EnsureAccept|Bot\.Quests\.UpdateQuest)\s*\(\s*(\d+)", RegexOptions.Compiled)]
    private static partial Regex SecondaryQuestRegex();

    [GeneratedRegex(@"\b(\d+)\b", RegexOptions.Compiled)]
    private static partial Regex NumberRegex();

    [GeneratedRegex(@"(?:public|private|internal)\s+(?:static\s+)?void\s+([A-Za-z0-9_]+)\s*\(", RegexOptions.Compiled)]
    private static partial Regex MethodDeclRegex();

    [GeneratedRegex(@"\.([A-Za-z0-9_]+)\s*\(", RegexOptions.Compiled)]
    private static partial Regex MemberCallRegex();

    [GeneratedRegex(@"(?:isCompletedBefore|QuestProgression)\s*\(\s*(\d+)\s*\)", RegexOptions.Compiled)]
    private static partial Regex CompletionGateRegex();

    [GeneratedRegex(@"(\d+)", RegexOptions.Compiled)]
    private static partial Regex SortNumberRegex();

    private static IReadOnlyDictionary<int, QuestSlotInfo> GetQuestLookup()
    {
        lock (_lookupLock)
        {
            if (_questLookup is { Count: > 0 })
                return _questLookup;

            Dictionary<int, QuestSlotInfo> dict = new();
            string[] candidates =
            [
                ClientFileSources.SkuaQuestsFile,
                Path.Combine(AppContext.BaseDirectory, "QuestData.json")
            ];

            foreach (string path in candidates)
            {
                if (!File.Exists(path))
                    continue;

                try
                {
                    using FileStream fs = File.OpenRead(path);
                    using JsonDocument doc = JsonDocument.Parse(fs);
                    if (doc.RootElement.ValueKind != JsonValueKind.Array)
                        continue;

                    foreach (JsonElement el in doc.RootElement.EnumerateArray())
                    {
                        int id = el.TryGetProperty("ID", out var idP) && idP.TryGetInt32(out int pid) ? pid : 0;
                        int slot = el.TryGetProperty("Slot", out var slP) && slP.TryGetInt32(out int psl) ? psl : 0;
                        int val = el.TryGetProperty("Value", out var vlP) && vlP.TryGetInt32(out int pvl) ? pvl : 0;
                        if (id > 0 && slot > 0 && val > 0)
                            dict[id] = new QuestSlotInfo(slot, val);
                    }

                    if (dict.Count > 0)
                        break;
                }
                catch { }
            }

            if (dict.Count > 0)
                _questLookup = dict;

            return dict;
        }
    }

    public static List<ArmyChapterEntry> DiscoverChapters(string relativeFolder, bool includeMember = false)
    {
        if (string.IsNullOrWhiteSpace(relativeFolder))
            return [];

        string root = Path.GetFullPath(ClientFileSources.SkuaScriptsDIR);
        string folderPath = Path.GetFullPath(Path.Combine(root, relativeFolder));
        if (!Directory.Exists(folderPath))
            return [];

        string questFile = File.Exists(ClientFileSources.SkuaQuestsFile)
            ? ClientFileSources.SkuaQuestsFile
            : Path.Combine(AppContext.BaseDirectory, "QuestData.json");

        if (KannaKiwekRustBridge.TryDiscoverChapters(root, relativeFolder, questFile, includeMember, out List<RustDiscoveredChapter> rustChapters))
        {
            return rustChapters
                .Select(c => new ArmyChapterEntry(c.Name, c.RelativeScriptPath, c.FullScriptPath, c.CheckSlot, c.CheckValue, c.MatchedQuestsCount))
                .ToList();
        }

        IReadOnlyDictionary<int, QuestSlotInfo> lookup = GetQuestLookup();

        // Always index Core*.cs from the entire folderPath
        List<(string FullPath, string FileName, string Content)> coreFiles = [];
        foreach (string f in Directory.GetFiles(folderPath, "Core*.cs", SearchOption.AllDirectories))
        {
            try { coreFiles.Add((f, Path.GetFileName(f), File.ReadAllText(f))); }
            catch { }
        }

        // Scope chapter discovery to Story\ subfolder when present (e.g. Seasonal\Frostvale\Story)
        string scanPath = folderPath;
        string storySubDir = Path.Combine(folderPath, "Story");
        if (Directory.Exists(storySubDir))
        {
            bool hasStoryScripts = Directory.GetFiles(storySubDir, "*.cs", SearchOption.AllDirectories)
                .Any(f => !Path.GetFileName(f).StartsWith("Core", StringComparison.OrdinalIgnoreCase));
            if (hasStoryScripts)
                scanPath = storySubDir;
        }

        string[] files = Directory.GetFiles(scanPath, "*.cs", SearchOption.AllDirectories);
        List<(string FullPath, string FileName, string RelPath, string Content)> chapterFiles = [];

        foreach (string f in files)
        {
            string name = Path.GetFileName(f);
            string rel = Path.GetRelativePath(root, f);
            if (name.StartsWith("Core", StringComparison.OrdinalIgnoreCase))
                continue;

            if (IsWrapperExcluded(name))
                continue;

            if (!includeMember && IsMemberOnlyPath(rel))
                continue;

            string content;
            try { content = File.ReadAllText(f); }
            catch { continue; }

            if (content.Contains("CoreArmyLite", StringComparison.OrdinalIgnoreCase)
                || content.Contains("doForAllAccountDetails", StringComparison.OrdinalIgnoreCase))
                continue;

            chapterFiles.Add((f, name, rel, content));
        }

        // Index Core methods -> (gate quest IDs, all quest IDs)
        Dictionary<string, (HashSet<int> Gates, HashSet<int> All)> coreMethodQuests = new(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, _, content) in coreFiles)
        {
            var decls = MethodDeclRegex().Matches(content);
            for (int i = 0; i < decls.Count; i++)
            {
                string mName = decls[i].Groups[1].Value;
                if (string.Equals(mName, "ScriptMain", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mName, "DoAll", StringComparison.OrdinalIgnoreCase))
                    continue;

                int start = decls[i].Index;
                int end = (i + 1 < decls.Count) ? decls[i + 1].Index : content.Length;
                string body = content.Substring(start, end - start);
                HashSet<int> gates = ExtractGateQuestIds(body);
                HashSet<int> qIds = ExtractQuestIds(body);
                foreach (int g in gates)
                    qIds.Add(g);
                if (qIds.Count > 0 || gates.Count > 0)
                    coreMethodQuests[mName] = (gates, qIds);
            }
        }

        List<ArmyChapterEntry> entries = [];
        foreach (var (fullPath, fileName, relPath, content) in chapterFiles)
        {
            HashSet<int> gateIds = ExtractGateQuestIds(content);
            HashSet<int> qIds = ExtractQuestIds(content);
            foreach (int g in gateIds)
                qIds.Add(g);

            foreach (Match mc in MemberCallRegex().Matches(content))
            {
                if (coreMethodQuests.TryGetValue(mc.Groups[1].Value, out var coreQ))
                {
                    foreach (int g in coreQ.Gates)
                        gateIds.Add(g);
                    foreach (int q in coreQ.All)
                        qIds.Add(q);
                }
            }

            int bestSlot = 0;
            int bestVal = 0;
            int matchedCount = 0;

            var bySlot = gateIds
                .Where(lookup.ContainsKey)
                .Select(q => lookup[q])
                .GroupBy(info => info.Slot)
                .OrderByDescending(g => g.Count())
                .ThenByDescending(g => g.Max(x => x.Value))
                .FirstOrDefault()
                ?? qIds
                .Where(lookup.ContainsKey)
                .Select(q => lookup[q])
                .GroupBy(info => info.Slot)
                .OrderByDescending(g => g.Count())
                .ThenByDescending(g => g.Max(x => x.Value))
                .FirstOrDefault();

            if (bySlot != null)
            {
                bestSlot = bySlot.Key;
                bestVal = bySlot.Max(x => x.Value);
                matchedCount = bySlot.Count();
            }

            string cleanName = Path.GetFileNameWithoutExtension(fileName);
            entries.Add(new ArmyChapterEntry(cleanName, relPath, fullPath, bestSlot, bestVal, matchedCount));
        }

        return entries
            .OrderBy(e => NaturalSortKey(Path.GetDirectoryName(e.RelativeScriptPath) ?? string.Empty))
            .ThenBy(e => NaturalSortKey(e.Name))
            .ToList();
    }

    private static bool IsMemberOnlyPath(string relativePath)
    {
        return relativePath.Contains("[mem]", StringComparison.OrdinalIgnoreCase)
            || relativePath.Contains("[member]", StringComparison.OrdinalIgnoreCase)
            || relativePath.Contains("[upholder]", StringComparison.OrdinalIgnoreCase)
            || relativePath.Contains("(mem)", StringComparison.OrdinalIgnoreCase);
    }

    private static HashSet<int> ExtractGateQuestIds(string text)
    {
        HashSet<int> ids = [];
        foreach (Match m in CompletionGateRegex().Matches(text))
        {
            if (int.TryParse(m.Groups[1].Value, out int q))
                ids.Add(q);
        }
        return ids;
    }

    private static bool IsWrapperExcluded(string fileName)
    {
        if (fileName.Contains("Merge", StringComparison.OrdinalIgnoreCase)
            || fileName.Contains("[Place Holder]", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith("Shop.cs", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith("Shops.cs", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith("Badges.cs", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith("Template.cs", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "CheckForDonatedACs.cs", StringComparison.OrdinalIgnoreCase))
            return true;

        return fileName.StartsWith("00DoAll", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("0DoAll", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("00Complete", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("0Complete", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("0All", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("All", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("00Seven", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("100", StringComparison.OrdinalIgnoreCase);
    }

    private static HashSet<int> ExtractQuestIds(string code)
    {
        HashSet<int> ids = [];
        foreach (Match m in PrimaryQuestRegex().Matches(code))
        {
            if (int.TryParse(m.Groups[1].Value, out int q))
                ids.Add(q);
        }
        foreach (Match m in LegacyQuestRegex().Matches(code))
        {
            foreach (Match n in NumberRegex().Matches(m.Groups[1].Value))
            {
                if (int.TryParse(n.Groups[1].Value, out int q) && q > 100)
                    ids.Add(q);
            }
        }
        foreach (Match m in SecondaryQuestRegex().Matches(code))
        {
            if (int.TryParse(m.Groups[1].Value, out int q))
                ids.Add(q);
        }
        return ids;
    }

    private static string NaturalSortKey(string input)
    {
        return SortNumberRegex().Replace(input ?? string.Empty, m => m.Value.PadLeft(6, '0')).ToLowerInvariant();
    }
}
