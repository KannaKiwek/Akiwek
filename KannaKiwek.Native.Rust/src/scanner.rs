use std::collections::{HashMap, HashSet};
use std::fs;
use std::path::{Path, PathBuf};
use std::sync::{Arc, Mutex, OnceLock};

use rayon::prelude::*;
use regex::Regex;
use serde::{Deserialize, Serialize};
use walkdir::WalkDir;

#[derive(Deserialize)]
struct RawQuestEntry {
    #[serde(rename = "ID", default)]
    id: i32,
    #[serde(rename = "Slot", default)]
    slot: i32,
    #[serde(rename = "Value", default)]
    value: i32,
}

#[derive(Serialize)]
pub struct DiscoveredChapter {
    #[serde(rename = "Name")]
    pub name: String,
    #[serde(rename = "RelativeScriptPath")]
    pub relative_script_path: String,
    #[serde(rename = "FullScriptPath")]
    pub full_script_path: String,
    #[serde(rename = "CheckSlot")]
    pub check_slot: i32,
    #[serde(rename = "CheckValue")]
    pub check_value: i32,
    #[serde(rename = "MatchedQuestsCount")]
    pub matched_quests_count: i32,
}

struct CachedQuestLookup {
    path: String,
    file_len: u64,
    map: Arc<HashMap<i32, (i32, i32)>>,
}

static QUEST_CACHE: OnceLock<Mutex<Option<CachedQuestLookup>>> = OnceLock::new();
static PRIMARY_QUEST_RE: OnceLock<Regex> = OnceLock::new();
static SECONDARY_QUEST_RE: OnceLock<Regex> = OnceLock::new();
static COMPLETION_GATE_RE: OnceLock<Regex> = OnceLock::new();
static METHOD_DECL_RE: OnceLock<Regex> = OnceLock::new();
static MEMBER_CALL_RE: OnceLock<Regex> = OnceLock::new();
static SORT_NUM_RE: OnceLock<Regex> = OnceLock::new();

fn primary_quest_re() -> &'static Regex {
    PRIMARY_QUEST_RE.get_or_init(|| {
        Regex::new(r"Story\.(?:KillQuest|MapItemQuest|BuyQuest|ChainQuest|QuestProgression)\s*\(\s*(\d+)").unwrap()
    })
}

fn secondary_quest_re() -> &'static Regex {
    SECONDARY_QUEST_RE.get_or_init(|| {
        Regex::new(r"(?:Core\.isCompletedBefore|Core\.EnsureAccept|Core\.EnsureComplete|Bot\.Quests\.UpdateQuest|Bot\.Quests\.EnsureAccept|Bot\.Quests\.EnsureComplete)\s*\(\s*(\d+)").unwrap()
    })
}

fn completion_gate_re() -> &'static Regex {
    COMPLETION_GATE_RE.get_or_init(|| {
        Regex::new(r"(?:isCompletedBefore|QuestProgression)\s*\(\s*(\d+)\s*\)").unwrap()
    })
}

fn method_decl_re() -> &'static Regex {
    METHOD_DECL_RE.get_or_init(|| {
        Regex::new(r"(?:public|private|internal)\s+(?:static\s+)?void\s+([A-Za-z0-9_]+)\s*\(").unwrap()
    })
}

fn member_call_re() -> &'static Regex {
    MEMBER_CALL_RE.get_or_init(|| Regex::new(r"\.([A-Za-z0-9_]+)\s*\(").unwrap())
}

fn sort_num_re() -> &'static Regex {
    SORT_NUM_RE.get_or_init(|| Regex::new(r"(\d+)").unwrap())
}

fn load_quest_lookup(quest_json_path: &str) -> Arc<HashMap<i32, (i32, i32)>> {
    let meta = match fs::metadata(quest_json_path) {
        Ok(m) => m,
        Err(_) => return Arc::new(HashMap::new()),
    };
    let file_len = meta.len();

    let cache_mutex = QUEST_CACHE.get_or_init(|| Mutex::new(None));
    if let Ok(guard) = cache_mutex.lock() {
        if let Some(cached) = guard.as_ref() {
            if cached.path.eq_ignore_ascii_case(quest_json_path) && cached.file_len == file_len {
                return Arc::clone(&cached.map);
            }
        }
    }

    let bytes = match fs::read(quest_json_path) {
        Ok(b) => b,
        Err(_) => return Arc::new(HashMap::new()),
    };

    let entries: Vec<RawQuestEntry> = serde_json::from_slice(&bytes).unwrap_or_default();
    let mut map = HashMap::with_capacity(entries.len());
    for e in entries {
        if e.id > 0 && e.slot > 0 && e.value > 0 {
            map.insert(e.id, (e.slot, e.value));
        }
    }

    let arc = Arc::new(map);
    if let Ok(mut guard) = cache_mutex.lock() {
        *guard = Some(CachedQuestLookup {
            path: quest_json_path.to_string(),
            file_len,
            map: Arc::clone(&arc),
        });
    }
    arc
}

fn extract_quests_and_gates(text: &str) -> (HashSet<i32>, HashSet<i32>) {
    let mut gates = HashSet::new();
    let mut all = HashSet::new();

    for cap in completion_gate_re().captures_iter(text) {
        if let Ok(q) = cap[1].parse::<i32>() {
            gates.insert(q);
            all.insert(q);
        }
    }
    for cap in primary_quest_re().captures_iter(text) {
        if let Ok(q) = cap[1].parse::<i32>() {
            all.insert(q);
        }
    }
    for cap in secondary_quest_re().captures_iter(text) {
        if let Ok(q) = cap[1].parse::<i32>() {
            all.insert(q);
        }
    }

    (gates, all)
}

fn is_file_excluded(file_name: &str) -> bool {
    let lower = file_name.to_ascii_lowercase();
    lower.starts_with("core")
        || lower.ends_with("template.cs")
        || lower.ends_with("shop.cs")
        || lower.ends_with("shops.cs")
        || lower.ends_with("badges.cs")
        || lower.contains("merge")
        || lower.contains("[place holder]")
        || lower == "checkfordonatedacs.cs"
        || lower.starts_with("00doall")
        || lower.starts_with("0doall")
        || lower.starts_with("00complete")
        || lower.starts_with("0complete")
        || lower.starts_with("0all")
        || lower.starts_with("all")
        || lower.starts_with("00seven")
        || lower.starts_with("100")
}

fn is_member_only_path(rel: &str) -> bool {
    let lower = rel.to_ascii_lowercase();
    lower.contains("[mem]")
        || lower.contains("[member]")
        || lower.contains("[upholder]")
        || lower.contains("(mem)")
}

fn is_unsafe_multi_account(content: &str) -> bool {
    let lower = content.to_ascii_lowercase();
    lower.contains("corearmylite") || lower.contains("doforallaccountdetails")
}

fn natural_sort_key(input: &str) -> String {
    sort_num_re()
        .replace_all(input, |caps: &regex::Captures| {
            format!("{:0>6}", &caps[1])
        })
        .to_ascii_lowercase()
}

fn pick_best_slot(ids: &HashSet<i32>, lookup: &HashMap<i32, (i32, i32)>) -> Option<(i32, i32, i32)> {
    let mut by_slot: HashMap<i32, (i32, i32)> = HashMap::new(); // slot -> (count, max_val)
    for id in ids {
        if let Some(&(slot, val)) = lookup.get(id) {
            let entry = by_slot.entry(slot).or_insert((0, 0));
            entry.0 += 1;
            if val > entry.1 {
                entry.1 = val;
            }
        }
    }

    by_slot
        .into_iter()
        .max_by(|a, b| a.1 .0.cmp(&b.1 .0).then_with(|| a.1 .1.cmp(&b.1 .1)))
        .map(|(slot, (cnt, max_val))| (slot, max_val, cnt))
}

pub fn discover_chapters(
    scripts_root: &str,
    relative_folder: &str,
    quest_json_path: &str,
    include_member: bool,
) -> Vec<u8> {
    let root = PathBuf::from(scripts_root);
    let folder = root.join(relative_folder);
    if !folder.is_dir() {
        return b"[]".to_vec();
    }

    let lookup = load_quest_lookup(quest_json_path);

    // 1. Collect all Core*.cs files across folderPath in parallel
    let core_paths: Vec<PathBuf> = WalkDir::new(&folder)
        .into_iter()
        .filter_map(|e| e.ok())
        .filter(|e| e.file_type().is_file())
        .map(|e| e.into_path())
        .filter(|p| {
            p.file_name()
                .and_then(|n| n.to_str())
                .map(|n| {
                    let l = n.to_ascii_lowercase();
                    l.starts_with("core") && l.ends_with(".cs")
                })
                .unwrap_or(false)
        })
        .collect();

    let core_maps: Vec<Vec<(String, HashSet<i32>, HashSet<i32>)>> = core_paths
        .par_iter()
        .map(|p| {
            let content = match fs::read_to_string(p) {
                Ok(c) => c,
                Err(_) => return Vec::new(),
            };
            let matches: Vec<_> = method_decl_re().captures_iter(&content).collect();
            let mut local = Vec::with_capacity(matches.len());
            for i in 0..matches.len() {
                let m_name = matches[i][1].to_string();
                if m_name.eq_ignore_ascii_case("ScriptMain") || m_name.eq_ignore_ascii_case("DoAll") {
                    continue;
                }
                let start = matches[i].get(0).unwrap().start();
                let end = if i + 1 < matches.len() {
                    matches[i + 1].get(0).unwrap().start()
                } else {
                    content.len()
                };
                let body = &content[start..end];
                let (gates, all) = extract_quests_and_gates(body);
                if !gates.is_empty() || !all.is_empty() {
                    local.push((m_name.to_ascii_lowercase(), gates, all));
                }
            }
            local
        })
        .collect();

    let mut core_method_quests: HashMap<String, (HashSet<i32>, HashSet<i32>)> = HashMap::new();
    for group in core_maps {
        for (name_lower, gates, all) in group {
            core_method_quests.insert(name_lower, (gates, all));
        }
    }

    // 2. Scope to Story\ subfolder when present and containing runnable chapters
    let story_sub = folder.join("Story");
    let scan_path = if story_sub.is_dir()
        && WalkDir::new(&story_sub)
            .into_iter()
            .filter_map(|e| e.ok())
            .any(|e| {
                e.file_type().is_file()
                    && e.file_name()
                        .to_str()
                        .map(|n| {
                            let l = n.to_ascii_lowercase();
                            l.ends_with(".cs") && !l.starts_with("core")
                        })
                        .unwrap_or(false)
            })
    {
        story_sub
    } else {
        folder
    };

    let candidate_files: Vec<PathBuf> = WalkDir::new(&scan_path)
        .into_iter()
        .filter_map(|e| e.ok())
        .filter(|e| e.file_type().is_file())
        .map(|e| e.into_path())
        .filter(|p| {
            p.extension()
                .and_then(|e| e.to_str())
                .map(|e| e.eq_ignore_ascii_case("cs"))
                .unwrap_or(false)
        })
        .collect();

    // 3. Parallel analyze all chapter files across CPU cores
    let mut chapters: Vec<DiscoveredChapter> = candidate_files
        .par_iter()
        .filter_map(|full_path| {
            let file_name = full_path.file_name()?.to_str()?;
            if is_file_excluded(file_name) {
                return None;
            }
            let rel_path = full_path
                .strip_prefix(&root)
                .unwrap_or(full_path.as_path())
                .to_string_lossy()
                .into_owned();

            if !include_member && is_member_only_path(&rel_path) {
                return None;
            }

            let content = fs::read_to_string(full_path).ok()?;
            if is_unsafe_multi_account(&content) {
                return None;
            }

            let (mut gates, mut all) = extract_quests_and_gates(&content);
            for cap in member_call_re().captures_iter(&content) {
                let called_lower = cap[1].to_ascii_lowercase();
                if let Some((cg, ca)) = core_method_quests.get(&called_lower) {
                    gates.extend(cg.iter().copied());
                    all.extend(ca.iter().copied());
                }
            }

            let (best_slot, best_val, matched_cnt) = pick_best_slot(&gates, &lookup)
                .or_else(|| pick_best_slot(&all, &lookup))
                .unwrap_or((0, 0, 0));

            let clean_name = full_path
                .file_stem()
                .and_then(|s| s.to_str())
                .unwrap_or(file_name)
                .to_string();

            Some(DiscoveredChapter {
                name: clean_name,
                relative_script_path: rel_path,
                full_script_path: full_path.to_string_lossy().into_owned(),
                check_slot: best_slot,
                check_value: best_val,
                matched_quests_count: matched_cnt,
            })
        })
        .collect();

    chapters.sort_by(|a, b| {
        let dir_a = Path::new(&a.relative_script_path)
            .parent()
            .map(|p| p.to_string_lossy().into_owned())
            .unwrap_or_default();
        let dir_b = Path::new(&b.relative_script_path)
            .parent()
            .map(|p| p.to_string_lossy().into_owned())
            .unwrap_or_default();
        natural_sort_key(&dir_a)
            .cmp(&natural_sort_key(&dir_b))
            .then_with(|| natural_sort_key(&a.name).cmp(&natural_sort_key(&b.name)))
    });

    serde_json::to_vec(&chapters).unwrap_or_else(|_| b"[]".to_vec())
}

pub fn load_vault_snapshots(vault_dir: &str) -> Vec<u8> {
    let dir = Path::new(vault_dir);
    if !dir.is_dir() {
        return b"[]".to_vec();
    }

    let files: Vec<PathBuf> = match fs::read_dir(dir) {
        Ok(rd) => rd
            .filter_map(|e| e.ok())
            .map(|e| e.path())
            .filter(|p| {
                p.is_file()
                    && p.extension()
                        .and_then(|e| e.to_str())
                        .map(|e| e.eq_ignore_ascii_case("json"))
                        .unwrap_or(false)
            })
            .collect(),
        Err(_) => return b"[]".to_vec(),
    };

    let raw_objects: Vec<Vec<u8>> = files
        .par_iter()
        .filter_map(|p| {
            let bytes = fs::read(p).ok()?;
            // Validate JSON object quickly before including in merged array
            let trimmed = bytes
                .iter()
                .position(|b| !b.is_ascii_whitespace())
                .map(|start| &bytes[start..])?;
            if trimmed.first() != Some(&b'{') {
                return None;
            }
            if serde_json::from_slice::<serde_json::Value>(trimmed).is_ok() {
                Some(trimmed.to_vec())
            } else {
                None
            }
        })
        .collect();

    let total_len: usize = raw_objects.iter().map(|b| b.len() + 1).sum::<usize>() + 2;
    let mut out = Vec::with_capacity(total_len);
    out.push(b'[');
    for (idx, obj) in raw_objects.into_iter().enumerate() {
        if idx > 0 {
            out.push(b',');
        }
        out.extend_from_slice(&obj);
    }
    out.push(b']');
    out
}
