using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Media;
using Skua.Core.Interfaces;
using Skua.Core.Models;
using Skua.Core.Models.Quests;

namespace Skua.Plugin.EventTracker;

public sealed record TrackedQuestStep(int QuestId, string QuestName, int Slot, int Value);

public sealed record TrackedChapterDefinition(
    int Slot,
    string ChapterName,
    int MaxQuestId,
    List<TrackedQuestStep> Steps,
    string ScriptFullPath,
    string ScriptFileName);

public sealed record EventChapterProgress(
    int Slot,
    string ChapterName,
    int MaxQuestId,
    int CompletedCount,
    int TotalCount,
    bool IsNewestChapter,
    List<TrackedQuestStep> MissingSteps,
    string ScriptFullPath,
    string ScriptFileName)
{
    private static readonly IBrush _completeBrush = new SolidColorBrush(Color.Parse("#15803D"));
    private static readonly IBrush _newestIncompleteBrush = new SolidColorBrush(Color.Parse("#EA580C"));
    private static readonly IBrush _incompleteBrush = new SolidColorBrush(Color.Parse("#B45309"));

    public int RemainingCount => Math.Max(0, TotalCount - CompletedCount);
    public bool IsComplete => TotalCount > 0 && RemainingCount == 0;
    public bool ShowNewTag => IsNewestChapter && !IsComplete;
    public bool HasScript => !string.IsNullOrEmpty(ScriptFullPath);
    public string ScriptLabel => string.IsNullOrEmpty(ScriptFileName) ? string.Empty : $"Script: {ScriptFileName}";

    public string StatusLabel => IsComplete
        ? $"SELESAI ({CompletedCount}/{TotalCount})"
        : $"KURANG {RemainingCount} ({CompletedCount}/{TotalCount})";

    public IBrush StatusBrush => IsComplete
        ? _completeBrush
        : (IsNewestChapter ? _newestIncompleteBrush : _incompleteBrush);

    public bool HasMissingSummary => MissingSteps.Count > 0;

    public string MissingSummaryText
    {
        get
        {
            if (MissingSteps.Count == 0)
                return string.Empty;

            const int maxShown = 6;
            IEnumerable<string> preview = MissingSteps
                .Take(maxShown)
                .Select(s => $"[{s.QuestId}] {s.QuestName}");

            string joined = string.Join(", ", preview);
            int extra = MissingSteps.Count - maxShown;
            return extra > 0
                ? $"Kurang: {joined} (+{extra} quest lainnya)"
                : $"Kurang: {joined}";
        }
    }
}

public sealed record EventProgressSnapshot(
    bool IsLoggedIn,
    int TotalQuests,
    int CompletedQuests,
    int TotalChapters,
    int CompletedChapters,
    bool HasNewChapterUpdate,
    List<EventChapterProgress> Chapters);

internal sealed record QuestLookupEntry(string Name, int Slot, int Value);

internal sealed record ExtractedQuestOrigin(
    string Hint,
    string RawMethodName,
    string SourceFilePath,
    bool IsCoreFile);

internal static partial class EventProgressService
{
    private static readonly object _lookupLock = new();
    private static Dictionary<int, QuestLookupEntry>? _cachedLookup;

    private static readonly HashSet<string> _genericMethodNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "ScriptMain", "Main", "DoAll", "DoAllStories", "StoryLine", "CompleteAll", "Run", "Execute"
    };

    private static readonly HashSet<string> _ignoredWrapperCalls = new(StringComparer.OrdinalIgnoreCase)
    {
        "SetOptions", "Logger", "Sleep", "Join", "EnsureAccept", "EnsureComplete", "PreLoad", "Dispose", "ToString"
    };

    [GeneratedRegex(@"Story\.(?:KillQuest|MapItemQuest|BuyQuest|ChainQuest|QuestProgression)\s*\(\s*(\d+)", RegexOptions.Compiled)]
    private static partial Regex PrimaryStoryQuestRegex();

    [GeneratedRegex(@"Story\.LegacyQuestManager\s*\([^)]*?new\s*(?:int\s*)?\[\s*\]\s*\{([^}]+)\}", RegexOptions.Singleline | RegexOptions.Compiled)]
    private static partial Regex LegacyQuestManagerRegex();

    [GeneratedRegex(@"(?:Core\.isCompletedBefore|Core\.EnsureAccept|Bot\.Quests\.UpdateQuest)\s*\(\s*(\d+)", RegexOptions.Compiled)]
    private static partial Regex SecondaryQuestRegex();

    [GeneratedRegex(@"\b(\d+)\b", RegexOptions.Compiled)]
    private static partial Regex NumberRegex();

    [GeneratedRegex(@"(?:public|private|internal)\s+(?:static\s+)?void\s+([A-Za-z0-9_]+)\s*\(", RegexOptions.Compiled)]
    private static partial Regex MethodDeclRegex();

    [GeneratedRegex(@"\.([A-Za-z0-9_]+)\s*\(", RegexOptions.Compiled)]
    private static partial Regex MemberCallRegex();

    public static IReadOnlyDictionary<int, QuestLookupEntry> LoadQuestLookup(IScriptInterface? bot)
    {
        lock (_lookupLock)
        {
            if (_cachedLookup is { Count: > 0 })
                return _cachedLookup;

            Dictionary<int, QuestLookupEntry> lookup = new();

            try
            {
                if (bot != null)
                {
                    bot.Quests.LoadCachedQuests();
                    foreach ((int id, QuestData q) in bot.Quests.CachedDictionary)
                    {
                        if (q.Slot > 0 && q.Value > 0)
                        {
                            string name = string.IsNullOrWhiteSpace(q.Name) ? $"Quest {id}" : q.Name.Trim();
                            lookup[id] = new QuestLookupEntry(name, q.Slot, q.Value);
                        }
                    }
                }
            }
            catch
            {
                // Fallback to direct QuestData.json parse below.
            }

            if (lookup.Count == 0)
            {
                foreach (string candidatePath in GetQuestDataCandidatePaths())
                {
                    if (!File.Exists(candidatePath))
                        continue;

                    try
                    {
                        using FileStream fs = File.OpenRead(candidatePath);
                        using JsonDocument doc = JsonDocument.Parse(fs);
                        if (doc.RootElement.ValueKind != JsonValueKind.Array)
                            continue;

                        foreach (JsonElement el in doc.RootElement.EnumerateArray())
                        {
                            int id = el.TryGetProperty("ID", out JsonElement idProp) && idProp.TryGetInt32(out int parsedId) ? parsedId : 0;
                            int slot = el.TryGetProperty("Slot", out JsonElement slotProp) && slotProp.TryGetInt32(out int parsedSlot) ? parsedSlot : 0;
                            int val = el.TryGetProperty("Value", out JsonElement valProp) && valProp.TryGetInt32(out int parsedVal) ? parsedVal : 0;
                            if (id <= 0 || slot <= 0 || val <= 0)
                                continue;

                            string rawName = el.TryGetProperty("Name", out JsonElement nameProp) ? (nameProp.GetString() ?? "") : "";
                            string name = string.IsNullOrWhiteSpace(rawName) ? $"Quest {id}" : rawName.Trim();
                            lookup[id] = new QuestLookupEntry(name, slot, val);
                        }

                        if (lookup.Count > 0)
                            break;
                    }
                    catch
                    {
                        // Ignore malformed candidate and try next path.
                    }
                }
            }

            if (lookup.Count > 0)
                _cachedLookup = lookup;

            return lookup;
        }
    }

    private static IEnumerable<string> GetQuestDataCandidatePaths()
    {
        yield return ClientFileSources.SkuaQuestsFile;
        yield return Path.Combine(AppContext.BaseDirectory, "QuestData.json");
    }

    public static List<TrackedChapterDefinition> DiscoverChapters(
        AqwEventDefinition def,
        IReadOnlyDictionary<int, QuestLookupEntry> questLookup,
        string primaryScriptFullPath = "")
    {
        string rootDir = Path.GetFullPath(ClientFileSources.SkuaScriptsDIR);
        string folderPath = Path.GetFullPath(Path.Combine(rootDir, def.ScriptFolder));
        if (!Directory.Exists(folderPath) || questLookup.Count == 0)
            return [];

        string[] files = Directory.GetFiles(folderPath, "*.cs", SearchOption.AllDirectories);
        Dictionary<string, string> methodToWrapperScript = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> normalizedFileToScript = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<int, ExtractedQuestOrigin> extractedIds = new();
        Dictionary<int, ExtractedQuestOrigin> fallbackIds = new();

        List<(string FullPath, string Content)> loadedFiles = new(files.Length);
        foreach (string fullPath in files)
        {
            try
            {
                loadedFiles.Add((fullPath, File.ReadAllText(fullPath)));
            }
            catch
            {
                // Skip unreadable script file.
            }
        }

        // Index runnable single-chapter wrapper scripts first (shortest first so dedicated chapter wrappers win).
        foreach ((string fullPath, string content) in loadedFiles
                     .OrderBy(x => x.FullPath.Contains("Merge", StringComparison.OrdinalIgnoreCase))
                     .ThenBy(x => x.Content.Length))
        {
            string fileName = Path.GetFileName(fullPath);
            if (IsAggregateOrCoreFile(fileName))
                continue;

            RegisterNormalizedFileKeys(normalizedFileToScript, fullPath);

            foreach (Match m in MemberCallRegex().Matches(content))
            {
                string called = m.Groups[1].Value;
                if (_genericMethodNames.Contains(called) || _ignoredWrapperCalls.Contains(called))
                    continue;

                methodToWrapperScript.TryAdd(called, fullPath);
            }
        }

        foreach ((string fullPath, string content) in loadedFiles)
        {
            string fileName = Path.GetFileName(fullPath);
            bool isCoreFile = fileName.StartsWith("Core", StringComparison.OrdinalIgnoreCase);
            string cleanFileName = CleanScriptFileName(fullPath);
            int[] lineStarts = BuildLineStartOffsets(content);
            List<(int LineIndex, string MethodName)> methods = ExtractMethodPositions(content, lineStarts);

            foreach (Match m in PrimaryStoryQuestRegex().Matches(content))
            {
                if (int.TryParse(m.Groups[1].Value, out int qid) && questLookup.ContainsKey(qid))
                {
                    (string hint, string rawMethod) = ResolveChapterOrigin(m.Index, lineStarts, methods, cleanFileName);
                    RegisterQuestOrigin(extractedIds, qid, new ExtractedQuestOrigin(hint, rawMethod, fullPath, isCoreFile));
                }
            }

            foreach (Match m in LegacyQuestManagerRegex().Matches(content))
            {
                (string hint, string rawMethod) = ResolveChapterOrigin(m.Index, lineStarts, methods, cleanFileName);
                foreach (Match num in NumberRegex().Matches(m.Groups[1].Value))
                {
                    if (int.TryParse(num.Value, out int qid) && questLookup.ContainsKey(qid))
                        RegisterQuestOrigin(extractedIds, qid, new ExtractedQuestOrigin(hint, rawMethod, fullPath, isCoreFile));
                }
            }

            if (extractedIds.Count == 0)
            {
                foreach (Match m in SecondaryQuestRegex().Matches(content))
                {
                    if (int.TryParse(m.Groups[1].Value, out int qid) && questLookup.ContainsKey(qid))
                    {
                        (string hint, string rawMethod) = ResolveChapterOrigin(m.Index, lineStarts, methods, cleanFileName);
                        RegisterQuestOrigin(fallbackIds, qid, new ExtractedQuestOrigin(hint, rawMethod, fullPath, isCoreFile));
                    }
                }
            }
        }

        Dictionary<int, ExtractedQuestOrigin> source = extractedIds.Count > 0 ? extractedIds : fallbackIds;
        if (source.Count == 0)
            return [];

        Dictionary<int, List<(TrackedQuestStep Step, ExtractedQuestOrigin Origin)>> bySlot = new();
        foreach ((int qid, ExtractedQuestOrigin origin) in source)
        {
            if (!questLookup.TryGetValue(qid, out QuestLookupEntry? entry))
                continue;

            if (!bySlot.TryGetValue(entry.Slot, out List<(TrackedQuestStep, ExtractedQuestOrigin)>? list))
            {
                list = [];
                bySlot[entry.Slot] = list;
            }
            list.Add((new TrackedQuestStep(qid, entry.Name, entry.Slot, entry.Value), origin));
        }

        List<TrackedChapterDefinition> chapters = [];
        foreach ((int slot, List<(TrackedQuestStep Step, ExtractedQuestOrigin Origin)> rawSteps) in bySlot)
        {
            List<(TrackedQuestStep Step, ExtractedQuestOrigin Origin)> deduped = rawSteps
                .GroupBy(x => x.Step.Value)
                .Select(g => g.OrderBy(x => x.Step.QuestId).First())
                .OrderBy(x => x.Step.Value)
                .ThenBy(x => x.Step.QuestId)
                .ToList();

            List<TrackedQuestStep> steps = deduped.Select(x => x.Step).ToList();
            int maxId = steps.Max(s => s.QuestId);

            string? chapterName = deduped
                .Select(x => x.Origin.Hint)
                .FirstOrDefault(h => !string.IsNullOrWhiteSpace(h));

            if (string.IsNullOrWhiteSpace(chapterName))
            {
                chapterName = steps.Count == 1
                    ? steps[0].QuestName
                    : $"{steps[0].QuestName} → {steps[^1].QuestName}";
            }

            string scriptFullPath = ResolveChapterScriptPath(
                deduped.Select(x => x.Origin),
                chapterName,
                methodToWrapperScript,
                normalizedFileToScript,
                primaryScriptFullPath);
            string scriptFileName = string.IsNullOrEmpty(scriptFullPath) ? string.Empty : Path.GetFileName(scriptFullPath);

            chapters.Add(new TrackedChapterDefinition(slot, chapterName, maxId, steps, scriptFullPath, scriptFileName));
        }

        return chapters
            .OrderByDescending(c => c.MaxQuestId)
            .ToList();
    }

    public static EventProgressSnapshot EvaluateProgress(
        IScriptInterface? bot,
        List<TrackedChapterDefinition> chapters,
        Dictionary<int, int> sharedSlotCache)
    {
        if (chapters.Count == 0)
            return new EventProgressSnapshot(bot?.Player.Playing ?? false, 0, 0, 0, 0, false, []);

        bool isLoggedIn = false;
        try
        {
            isLoggedIn = bot != null && bot.Player.Playing;
        }
        catch
        {
            isLoggedIn = false;
        }

        int totalQuests = chapters.Sum(c => c.Steps.Count);
        int newestMaxId = chapters.Max(c => c.MaxQuestId);

        if (!isLoggedIn)
        {
            List<EventChapterProgress> offlineChapters = chapters
                .Select(c => new EventChapterProgress(
                    c.Slot,
                    c.ChapterName,
                    c.MaxQuestId,
                    0,
                    c.Steps.Count,
                    c.MaxQuestId == newestMaxId,
                    [],
                    c.ScriptFullPath,
                    c.ScriptFileName))
                .ToList();

            return new EventProgressSnapshot(false, totalQuests, 0, chapters.Count, 0, false, offlineChapters);
        }

        int completedQuests = 0;
        int completedChapters = 0;
        bool hasNewestIncomplete = false;
        List<EventChapterProgress> evaluated = new(chapters.Count);

        foreach (TrackedChapterDefinition chapter in chapters)
        {
            int slotValue = GetSlotValue(bot!, chapter.Slot, sharedSlotCache);
            List<TrackedQuestStep> missing = chapter.Steps.Where(s => slotValue < s.Value).ToList();
            int done = chapter.Steps.Count - missing.Count;

            completedQuests += done;
            if (missing.Count == 0)
                completedChapters++;
            else if (chapter.MaxQuestId == newestMaxId)
                hasNewestIncomplete = true;

            evaluated.Add(new EventChapterProgress(
                chapter.Slot,
                chapter.ChapterName,
                chapter.MaxQuestId,
                done,
                chapter.Steps.Count,
                chapter.MaxQuestId == newestMaxId,
                missing,
                chapter.ScriptFullPath,
                chapter.ScriptFileName));
        }

        List<EventChapterProgress> ordered = evaluated
            .OrderBy(c => c.IsComplete)
            .ThenByDescending(c => c.MaxQuestId)
            .ToList();

        bool hasNewChapterUpdate = completedChapters > 0 && hasNewestIncomplete && completedQuests < totalQuests;

        return new EventProgressSnapshot(
            true,
            totalQuests,
            completedQuests,
            chapters.Count,
            completedChapters,
            hasNewChapterUpdate,
            ordered);
    }

    private static bool IsAggregateOrCoreFile(string fileName)
    {
        return fileName.StartsWith("Core", StringComparison.OrdinalIgnoreCase)
            || fileName.Contains("00DoAll", StringComparison.OrdinalIgnoreCase)
            || fileName.Contains("0DoAll", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("00Complete", StringComparison.OrdinalIgnoreCase);
    }

    private static void RegisterNormalizedFileKeys(Dictionary<string, string> map, string fullPath)
    {
        string stem = Path.GetFileNameWithoutExtension(fullPath);
        string key = NormalizeMatchKey(stem);
        if (string.IsNullOrEmpty(key))
            return;

        map.TryAdd(key, fullPath);
        if (key.EndsWith("story", StringComparison.Ordinal) && key.Length > 5)
            map.TryAdd(key[..^5], fullPath);
    }

    private static string ResolveChapterScriptPath(
        IEnumerable<ExtractedQuestOrigin> origins,
        string chapterName,
        IReadOnlyDictionary<string, string> methodToWrapperScript,
        IReadOnlyDictionary<string, string> normalizedFileToScript,
        string primaryScriptFullPath)
    {
        List<ExtractedQuestOrigin> list = origins.ToList();

        string? directRunnable = list
            .Where(o => !o.IsCoreFile && File.Exists(o.SourceFilePath))
            .Select(o => o.SourceFilePath)
            .FirstOrDefault();
        if (!string.IsNullOrEmpty(directRunnable))
            return directRunnable;

        foreach (ExtractedQuestOrigin origin in list)
        {
            if (!string.IsNullOrWhiteSpace(origin.RawMethodName)
                && methodToWrapperScript.TryGetValue(origin.RawMethodName, out string? wrapped))
            {
                return wrapped;
            }
        }

        foreach (ExtractedQuestOrigin origin in list)
        {
            string methodKey = NormalizeMatchKey(origin.RawMethodName);
            if (!string.IsNullOrEmpty(methodKey) && normalizedFileToScript.TryGetValue(methodKey, out string? matched))
                return matched;
        }

        string chapterKey = NormalizeMatchKey(chapterName);
        if (!string.IsNullOrEmpty(chapterKey) && normalizedFileToScript.TryGetValue(chapterKey, out string? byChapter))
            return byChapter;

        return !string.IsNullOrEmpty(primaryScriptFullPath) && File.Exists(primaryScriptFullPath)
            ? primaryScriptFullPath
            : string.Empty;
    }

    private static string NormalizeMatchKey(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        string stripped = Regex.Replace(value, @"\[[^\]]*\]", string.Empty);
        stripped = Regex.Replace(stripped, @"^\d+", string.Empty);
        return Regex.Replace(stripped, @"[^A-Za-z0-9]", string.Empty).ToLowerInvariant();
    }

    private static int GetSlotValue(IScriptInterface bot, int slot, Dictionary<int, int> cache)
    {
        if (cache.TryGetValue(slot, out int cached))
            return cached;

        int value = 0;
        try
        {
            value = bot.Flash.CallGameFunction<int>("world.getQuestValue", slot);
        }
        catch
        {
            value = 0;
        }

        cache[slot] = value;
        return value;
    }

    private static void RegisterQuestOrigin(Dictionary<int, ExtractedQuestOrigin> map, int qid, ExtractedQuestOrigin origin)
    {
        if (!map.TryGetValue(qid, out ExtractedQuestOrigin? existing)
            || (existing.IsCoreFile && !origin.IsCoreFile)
            || string.IsNullOrWhiteSpace(existing.Hint))
        {
            map[qid] = origin;
        }
    }

    private static (string Hint, string RawMethodName) ResolveChapterOrigin(
        int charIndex,
        int[] lineStarts,
        List<(int LineIndex, string MethodName)> methods,
        string fallbackFileName)
    {
        int line = FindLineIndex(lineStarts, charIndex);
        string rawMethod = string.Empty;
        for (int i = methods.Count - 1; i >= 0; i--)
        {
            if (methods[i].LineIndex <= line)
            {
                rawMethod = methods[i].MethodName;
                break;
            }
        }

        string hint = !string.IsNullOrWhiteSpace(rawMethod) && !_genericMethodNames.Contains(rawMethod)
            ? FormatIdentifier(rawMethod)
            : fallbackFileName;

        return (hint, rawMethod);
    }

    private static List<(int LineIndex, string MethodName)> ExtractMethodPositions(string content, int[] lineStarts)
    {
        List<(int LineIndex, string MethodName)> result = [];
        foreach (Match m in MethodDeclRegex().Matches(content))
        {
            int line = FindLineIndex(lineStarts, m.Index);
            result.Add((line, m.Groups[1].Value));
        }
        return result;
    }

    private static int[] BuildLineStartOffsets(string content)
    {
        List<int> starts = [0];
        for (int i = 0; i < content.Length; i++)
        {
            if (content[i] == '\n')
                starts.Add(i + 1);
        }
        return starts.ToArray();
    }

    private static int FindLineIndex(int[] lineStarts, int charIndex)
    {
        int idx = Array.BinarySearch(lineStarts, charIndex);
        return idx >= 0 ? idx : Math.Max(0, ~idx - 1);
    }

    private static string CleanScriptFileName(string fullPath)
    {
        string raw = Path.GetFileNameWithoutExtension(fullPath);
        if (IsAggregateOrCoreFile(raw))
            return string.Empty;

        raw = Regex.Replace(raw, @"^\d+", string.Empty);
        return FormatIdentifier(raw);
    }

    private static string FormatIdentifier(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        string spaced = Regex.Replace(name.Replace('_', ' '), @"(?<=[a-z0-9])(?=[A-Z])", " ");
        StringBuilder sb = new(spaced.Length);
        bool prevSpace = false;
        foreach (char c in spaced.Trim())
        {
            if (char.IsWhiteSpace(c))
            {
                if (!prevSpace)
                    sb.Append(' ');
                prevSpace = true;
            }
            else
            {
                sb.Append(c);
                prevSpace = false;
            }
        }
        return sb.ToString();
    }
}
