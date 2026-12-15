use std::ptr::null;
use std::sync::OnceLock;

use windows_sys::Win32::Foundation::{
    CloseHandle, HANDLE, INVALID_HANDLE_VALUE, WAIT_ABANDONED, WAIT_OBJECT_0,
};
use windows_sys::Win32::System::Memory::{
    CreateFileMappingW, MapViewOfFile, FILE_MAP_ALL_ACCESS, PAGE_READWRITE,
};
use windows_sys::Win32::System::Threading::{
    CreateMutexW, GetExitCodeProcess, OpenProcess, ReleaseMutex, WaitForSingleObject,
    PROCESS_QUERY_LIMITED_INFORMATION,
};

const SHM_MAGIC: u64 = 0x4B4B_5255_5354_5633; // "KKRUSTV3"
const SHM_VERSION: u32 = 3;
const STILL_ACTIVE: u32 = 259;

const MAX_MEMBERS: usize = 24;
const MAX_MEMBER_JSON: usize = 32768;
const MAX_CONFIG_JSON: usize = 524288;
const MAX_BROADCAST_JSON: usize = 65536;
const MAX_TARGET_CMD_JSON: usize = 65536;
const MAX_LOG_ENTRIES: usize = 80;
const MAX_LOG_LINE: usize = 512;
const MAX_TAB_USER: usize = 64;
const MAX_TAB_LOC_JSON: usize = 2048;

#[repr(C)]
struct ShmTabLocationSlot {
    pid: u32,
    active: u32,
    logged_in: u32,
    user_len: u32,
    updated_ms: i64,
    json_len: u32,
    _pad: u32,
    user_buf: [u8; MAX_TAB_USER],
    json_buf: [u8; MAX_TAB_LOC_JSON],
}

#[repr(C)]
struct ShmMemberSlot {
    pid: u32,
    active: u32,
    heartbeat_ms: i64,
    json_len: u32,
    _pad: u32,
    json_buf: [u8; MAX_MEMBER_JSON],
}

#[repr(C)]
struct ShmBroadcastCmdSlot {
    last_seq: i64,
    json_len: u32,
    _pad: u32,
    json_buf: [u8; MAX_BROADCAST_JSON],
}

#[repr(C)]
struct ShmTargetCmdSlot {
    pid: u32,
    active: u32,
    last_seq: i64,
    json_len: u32,
    _pad: u32,
    json_buf: [u8; MAX_TARGET_CMD_JSON],
}

#[repr(C)]
struct ArmyShmRegion {
    magic: u64,
    version: u32,
    _pad0: u32,
    total_reads: u64,
    total_writes: u64,

    config_seeded: u32,
    config_len: u32,
    config_buf: [u8; MAX_CONFIG_JSON],

    members: [ShmMemberSlot; MAX_MEMBERS],
    broadcast_cmd: ShmBroadcastCmdSlot,
    target_cmds: [ShmTargetCmdSlot; MAX_MEMBERS],

    log_count: u32,
    log_head: u32,
    log_lens: [u16; MAX_LOG_ENTRIES],
    log_entries: [[u8; MAX_LOG_LINE]; MAX_LOG_ENTRIES],

    tab_locations: [ShmTabLocationSlot; MAX_MEMBERS],
}

struct ShmHandle {
    _mapping: HANDLE,
    mutex: HANDLE,
    ptr: *mut ArmyShmRegion,
}

// SAFETY: Access to `ptr` is always serialized through the cross-process Win32 Named Mutex.
unsafe impl Send for ShmHandle {}
unsafe impl Sync for ShmHandle {}

static SHM: OnceLock<Option<ShmHandle>> = OnceLock::new();

fn to_wide_null(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(std::iter::once(0)).collect()
}

fn is_win32_process_alive(pid: u32) -> bool {
    if pid == 0 {
        return false;
    }
    unsafe {
        let h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, 0, pid);
        if h.is_null() {
            return false;
        }
        let mut exit_code: u32 = 0;
        let ok = GetExitCodeProcess(h, &mut exit_code);
        CloseHandle(h);
        ok != 0 && exit_code == STILL_ACTIVE
    }
}

fn init_shm() -> Option<ShmHandle> {
    unsafe {
        let mutex_name = to_wide_null("Local\\KannaKiwek.RustArmyBus.Lock");
        let mutex = CreateMutexW(null(), 0, mutex_name.as_ptr());
        if mutex.is_null() {
            return None;
        }

        let size = std::mem::size_of::<ArmyShmRegion>();
        let size_high = ((size as u64) >> 32) as u32;
        let size_low = (size as u64 & 0xFFFF_FFFF) as u32;
        let map_name = to_wide_null("Local\\KannaKiwek.RustArmyBus.v3");

        let mapping = CreateFileMappingW(
            INVALID_HANDLE_VALUE,
            null(),
            PAGE_READWRITE,
            size_high,
            size_low,
            map_name.as_ptr(),
        );
        if mapping.is_null() {
            CloseHandle(mutex);
            return None;
        }

        let view = MapViewOfFile(mapping, FILE_MAP_ALL_ACCESS, 0, 0, size);
        if view.Value.is_null() {
            CloseHandle(mapping);
            CloseHandle(mutex);
            return None;
        }

        let ptr = view.Value as *mut ArmyShmRegion;
        let handle = ShmHandle {
            _mapping: mapping,
            mutex,
            ptr,
        };

        // Initialize header once under mutex
        let wait = WaitForSingleObject(handle.mutex, 2000);
        if wait == WAIT_OBJECT_0 || wait == WAIT_ABANDONED {
            let reg = &mut *handle.ptr;
            if reg.magic != SHM_MAGIC || reg.version != SHM_VERSION {
                std::ptr::write_bytes(handle.ptr as *mut u8, 0, size);
                reg.magic = SHM_MAGIC;
                reg.version = SHM_VERSION;
            }
            ReleaseMutex(handle.mutex);
        }

        Some(handle)
    }
}

fn with_shm<R, F: FnOnce(&mut ArmyShmRegion) -> R>(f: F) -> Option<R> {
    let handle = SHM.get_or_init(init_shm).as_ref()?;
    unsafe {
        let wait = WaitForSingleObject(handle.mutex, 1500);
        if wait != WAIT_OBJECT_0 && wait != WAIT_ABANDONED {
            return None;
        }
        let reg = &mut *handle.ptr;
        let res = f(reg);
        ReleaseMutex(handle.mutex);
        Some(res)
    }
}

pub fn write_telemetry(pid: u32, json: &[u8], heartbeat_ms: i64) -> bool {
    if pid == 0 || json.is_empty() || json.len() > MAX_MEMBER_JSON {
        return false;
    }
    with_shm(|reg| {
        // Find existing slot for PID or first free/oldest slot
        let mut target_idx: Option<usize> = None;
        let mut free_idx: Option<usize> = None;
        let mut oldest_idx: usize = 0;
        let mut oldest_hb: i64 = i64::MAX;

        for i in 0..MAX_MEMBERS {
            let slot = &reg.members[i];
            if slot.active != 0 && slot.pid == pid {
                target_idx = Some(i);
                break;
            }
            if slot.active == 0 && free_idx.is_none() {
                free_idx = Some(i);
            }
            if slot.active != 0 && slot.heartbeat_ms < oldest_hb {
                oldest_hb = slot.heartbeat_ms;
                oldest_idx = i;
            }
        }

        let idx = target_idx.or(free_idx).unwrap_or(oldest_idx);
        let slot = &mut reg.members[idx];
        slot.pid = pid;
        slot.active = 1;
        slot.heartbeat_ms = heartbeat_ms;
        slot.json_len = json.len() as u32;
        slot.json_buf[..json.len()].copy_from_slice(json);
        reg.total_writes = reg.total_writes.saturating_add(1);
        true
    })
    .unwrap_or(false)
}

pub fn remove_telemetry(pid: u32) -> bool {
    if pid == 0 {
        return false;
    }
    with_shm(|reg| {
        for i in 0..MAX_MEMBERS {
            if reg.members[i].active != 0 && reg.members[i].pid == pid {
                reg.members[i].active = 0;
                reg.members[i].pid = 0;
                reg.members[i].json_len = 0;
            }
            if reg.target_cmds[i].active != 0 && reg.target_cmds[i].pid == pid {
                reg.target_cmds[i].active = 0;
                reg.target_cmds[i].pid = 0;
                reg.target_cmds[i].json_len = 0;
            }
            if reg.tab_locations[i].active != 0 && reg.tab_locations[i].pid == pid {
                reg.tab_locations[i].active = 0;
                reg.tab_locations[i].pid = 0;
                reg.tab_locations[i].json_len = 0;
                reg.tab_locations[i].user_len = 0;
            }
        }
        reg.total_writes = reg.total_writes.saturating_add(1);
        true
    })
    .unwrap_or(false)
}

pub fn read_live_members(now_ms: i64, stale_ms: i64) -> Option<Vec<u8>> {
    with_shm(|reg| {
        let mut out = Vec::with_capacity(4096);
        out.push(b'[');
        let mut first = true;

        for i in 0..MAX_MEMBERS {
            let slot = &mut reg.members[i];
            if slot.active == 0 {
                continue;
            }
            let age = now_ms.saturating_sub(slot.heartbeat_ms);
            if age > stale_ms || !is_win32_process_alive(slot.pid) {
                slot.active = 0;
                slot.pid = 0;
                slot.json_len = 0;
                continue;
            }
            let len = (slot.json_len as usize).min(MAX_MEMBER_JSON);
            if len == 0 {
                continue;
            }
            if !first {
                out.push(b',');
            }
            first = false;
            out.extend_from_slice(&slot.json_buf[..len]);
        }

        out.push(b']');
        reg.total_reads = reg.total_reads.saturating_add(1);
        out
    })
}

pub fn read_config() -> Option<Vec<u8>> {
    with_shm(|reg| {
        reg.total_reads = reg.total_reads.saturating_add(1);
        if reg.config_seeded == 0 || reg.config_len == 0 {
            return Vec::new();
        }
        let len = (reg.config_len as usize).min(MAX_CONFIG_JSON);
        reg.config_buf[..len].to_vec()
    })
}

pub fn write_config(json: &[u8]) -> bool {
    if json.is_empty() {
        return false;
    }
    if json.len() > MAX_CONFIG_JSON {
        let _ = with_shm(|reg| {
            reg.config_seeded = 0;
            reg.config_len = 0;
            reg.total_writes = reg.total_writes.saturating_add(1);
        });
        return false;
    }
    with_shm(|reg| {
        reg.config_buf[..json.len()].copy_from_slice(json);
        reg.config_len = json.len() as u32;
        reg.config_seeded = 1;
        reg.total_writes = reg.total_writes.saturating_add(1);
        true
    })
    .unwrap_or(false)
}

pub fn get_cmd_seq(target_pid: u32) -> Option<i64> {
    with_shm(|reg| {
        reg.total_reads = reg.total_reads.saturating_add(1);
        if target_pid == 0 {
            return reg.broadcast_cmd.last_seq;
        }
        for i in 0..MAX_MEMBERS {
            let slot = &reg.target_cmds[i];
            if slot.active != 0 && slot.pid == target_pid {
                return slot.last_seq;
            }
        }
        0
    })
}

pub fn read_cmd_queue(target_pid: u32) -> Option<Vec<u8>> {
    with_shm(|reg| {
        reg.total_reads = reg.total_reads.saturating_add(1);
        if target_pid == 0 {
            let len = (reg.broadcast_cmd.json_len as usize).min(MAX_BROADCAST_JSON);
            return if len > 0 {
                reg.broadcast_cmd.json_buf[..len].to_vec()
            } else {
                Vec::new()
            };
        }

        for i in 0..MAX_MEMBERS {
            let slot = &reg.target_cmds[i];
            if slot.active != 0 && slot.pid == target_pid {
                let len = (slot.json_len as usize).min(MAX_TARGET_CMD_JSON);
                return if len > 0 {
                    slot.json_buf[..len].to_vec()
                } else {
                    Vec::new()
                };
            }
        }
        Vec::new()
    })
}

pub fn write_cmd_queue(target_pid: u32, last_seq: i64, json: &[u8]) -> bool {
    if json.is_empty() {
        return false;
    }
    with_shm(|reg| {
        if target_pid == 0 {
            if json.len() > MAX_BROADCAST_JSON {
                return false;
            }
            reg.broadcast_cmd.last_seq = last_seq;
            reg.broadcast_cmd.json_len = json.len() as u32;
            reg.broadcast_cmd.json_buf[..json.len()].copy_from_slice(json);
            reg.total_writes = reg.total_writes.saturating_add(1);
            return true;
        }

        if json.len() > MAX_TARGET_CMD_JSON {
            return false;
        }

        let mut target_idx: Option<usize> = None;
        let mut free_idx: Option<usize> = None;
        let mut dead_idx: Option<usize> = None;

        for i in 0..MAX_MEMBERS {
            let slot = &reg.target_cmds[i];
            if slot.active != 0 && slot.pid == target_pid {
                target_idx = Some(i);
                break;
            }
            if slot.active == 0 && free_idx.is_none() {
                free_idx = Some(i);
            } else if slot.active != 0 && dead_idx.is_none() && !is_win32_process_alive(slot.pid) {
                dead_idx = Some(i);
            }
        }

        let idx = target_idx.or(free_idx).or(dead_idx).unwrap_or(0);
        let slot = &mut reg.target_cmds[idx];
        slot.pid = target_pid;
        slot.active = 1;
        slot.last_seq = last_seq;
        slot.json_len = json.len() as u32;
        slot.json_buf[..json.len()].copy_from_slice(json);
        reg.total_writes = reg.total_writes.saturating_add(1);
        true
    })
    .unwrap_or(false)
}

pub fn append_log(line: &[u8]) -> bool {
    if line.is_empty() {
        return false;
    }
    with_shm(|reg| {
        let len = line.len().min(MAX_LOG_LINE);
        let pos = (reg.log_head as usize) % MAX_LOG_ENTRIES;
        reg.log_entries[pos][..len].copy_from_slice(&line[..len]);
        reg.log_lens[pos] = len as u16;
        reg.log_head = ((pos + 1) % MAX_LOG_ENTRIES) as u32;
        if (reg.log_count as usize) < MAX_LOG_ENTRIES {
            reg.log_count += 1;
        }
        reg.total_writes = reg.total_writes.saturating_add(1);
        true
    })
    .unwrap_or(false)
}

pub fn read_logs() -> Option<Vec<u8>> {
    with_shm(|reg| {
        reg.total_reads = reg.total_reads.saturating_add(1);
        let count = (reg.log_count as usize).min(MAX_LOG_ENTRIES);
        let mut lines: Vec<String> = Vec::with_capacity(count);
        if count > 0 {
            let start = if count < MAX_LOG_ENTRIES {
                0
            } else {
                (reg.log_head as usize) % MAX_LOG_ENTRIES
            };
            for i in 0..count {
                let idx = (start + i) % MAX_LOG_ENTRIES;
                let len = (reg.log_lens[idx] as usize).min(MAX_LOG_LINE);
                if len > 0 {
                    lines.push(String::from_utf8_lossy(&reg.log_entries[idx][..len]).into_owned());
                }
            }
        }
        serde_json::to_vec(&lines).unwrap_or_else(|_| b"[]".to_vec())
    })
}

pub fn get_stats() -> Option<(u32, u64, u64)> {
    with_shm(|reg| {
        let mut active: u32 = 0;
        for i in 0..MAX_MEMBERS {
            if reg.members[i].active != 0 && is_win32_process_alive(reg.members[i].pid) {
                active += 1;
            }
        }
        (active, reg.total_reads, reg.total_writes)
    })
}

pub fn write_tab_location(pid: u32, logged_in: bool, user: &[u8], json: &[u8], updated_ms: i64) -> bool {
    if pid == 0 || json.len() > MAX_TAB_LOC_JSON {
        return false;
    }
    with_shm(|reg| {
        let mut target_idx: Option<usize> = None;
        let mut free_idx: Option<usize> = None;
        let mut dead_idx: Option<usize> = None;
        let mut oldest_idx: usize = 0;
        let mut oldest_ts: i64 = i64::MAX;

        for i in 0..MAX_MEMBERS {
            let slot = &reg.tab_locations[i];
            if slot.active != 0 && slot.pid == pid {
                target_idx = Some(i);
                break;
            }
            if slot.active == 0 && free_idx.is_none() {
                free_idx = Some(i);
            } else if slot.active != 0 {
                if dead_idx.is_none() && !is_win32_process_alive(slot.pid) {
                    dead_idx = Some(i);
                }
                if slot.updated_ms < oldest_ts {
                    oldest_ts = slot.updated_ms;
                    oldest_idx = i;
                }
            }
        }

        let idx = target_idx.or(free_idx).or(dead_idx).unwrap_or(oldest_idx);
        let slot = &mut reg.tab_locations[idx];
        slot.pid = pid;
        slot.active = 1;
        slot.logged_in = if logged_in { 1 } else { 0 };
        slot.updated_ms = updated_ms;

        let ulen = user.len().min(MAX_TAB_USER);
        slot.user_len = ulen as u32;
        if ulen > 0 {
            slot.user_buf[..ulen].copy_from_slice(&user[..ulen]);
        }

        let jlen = json.len().min(MAX_TAB_LOC_JSON);
        slot.json_len = jlen as u32;
        if jlen > 0 {
            slot.json_buf[..jlen].copy_from_slice(&json[..jlen]);
        }

        reg.total_writes = reg.total_writes.saturating_add(1);
        true
    })
    .unwrap_or(false)
}

pub fn read_tab_location(pid: u32) -> Option<(bool, Vec<u8>)> {
    if pid == 0 {
        return None;
    }
    with_shm(|reg| {
        reg.total_reads = reg.total_reads.saturating_add(1);
        for i in 0..MAX_MEMBERS {
            let slot = &mut reg.tab_locations[i];
            if slot.active != 0 && slot.pid == pid {
                if !is_win32_process_alive(pid) {
                    slot.active = 0;
                    slot.pid = 0;
                    slot.json_len = 0;
                    slot.user_len = 0;
                    return None;
                }
                let jlen = (slot.json_len as usize).min(MAX_TAB_LOC_JSON);
                let data = if jlen > 0 {
                    slot.json_buf[..jlen].to_vec()
                } else {
                    Vec::new()
                };
                return Some((slot.logged_in != 0, data));
            }
        }
        None
    })
    .flatten()
}

pub fn read_tab_username(pid: u32) -> Option<(bool, Vec<u8>)> {
    if pid == 0 {
        return None;
    }
    with_shm(|reg| {
        reg.total_reads = reg.total_reads.saturating_add(1);
        for i in 0..MAX_MEMBERS {
            let slot = &mut reg.tab_locations[i];
            if slot.active != 0 && slot.pid == pid {
                if !is_win32_process_alive(pid) {
                    slot.active = 0;
                    slot.pid = 0;
                    slot.json_len = 0;
                    slot.user_len = 0;
                    return None;
                }
                let ulen = (slot.user_len as usize).min(MAX_TAB_USER);
                let data = if ulen > 0 {
                    slot.user_buf[..ulen].to_vec()
                } else {
                    Vec::new()
                };
                return Some((slot.logged_in != 0, data));
            }
        }
        None
    })
    .flatten()
}
