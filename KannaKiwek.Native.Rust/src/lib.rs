mod scanner;
mod shm;

use std::ptr::null_mut;
use std::slice;

const VERSION_STR: &str = "KannaKiwek Rust Core v1.2.0 (x86_64-msvc • Rayon + Zero-Disk SharedMemory v3)";

unsafe fn alloc_return_buf(bytes: Vec<u8>, out_len: *mut usize) -> *mut u8 {
    if out_len.is_null() {
        return null_mut();
    }
    if bytes.is_empty() {
        *out_len = 0;
        return null_mut();
    }
    let boxed: Box<[u8]> = bytes.into_boxed_slice();
    *out_len = boxed.len();
    Box::into_raw(boxed) as *mut u8
}

unsafe fn slice_from_raw<'a>(ptr: *const u8, len: usize) -> &'a [u8] {
    if ptr.is_null() || len == 0 {
        &[]
    } else {
        slice::from_raw_parts(ptr, len)
    }
}

#[no_mangle]
pub unsafe extern "C" fn kk_free_buffer(ptr: *mut u8, len: usize) {
    if !ptr.is_null() && len > 0 {
        let _ = Box::from_raw(std::ptr::slice_from_raw_parts_mut(ptr, len));
    }
}

#[no_mangle]
pub unsafe extern "C" fn kk_version(out_len: *mut usize) -> *mut u8 {
    alloc_return_buf(VERSION_STR.as_bytes().to_vec(), out_len)
}

#[no_mangle]
pub unsafe extern "C" fn kk_shm_write_telemetry(
    pid: u32,
    json_ptr: *const u8,
    json_len: usize,
    heartbeat_ms: i64,
) -> i32 {
    let bytes = slice_from_raw(json_ptr, json_len);
    if shm::write_telemetry(pid, bytes, heartbeat_ms) {
        1
    } else {
        0
    }
}

#[no_mangle]
pub unsafe extern "C" fn kk_shm_remove_telemetry(pid: u32) -> i32 {
    if shm::remove_telemetry(pid) {
        1
    } else {
        0
    }
}

#[no_mangle]
pub unsafe extern "C" fn kk_shm_read_live_members(
    now_ms: i64,
    stale_ms: i64,
    out_len: *mut usize,
) -> *mut u8 {
    match shm::read_live_members(now_ms, stale_ms) {
        Some(bytes) => alloc_return_buf(bytes, out_len),
        None => {
            if !out_len.is_null() {
                *out_len = 0;
            }
            null_mut()
        }
    }
}

#[no_mangle]
pub unsafe extern "C" fn kk_shm_read_config(out_len: *mut usize) -> *mut u8 {
    match shm::read_config() {
        Some(bytes) => alloc_return_buf(bytes, out_len),
        None => {
            if !out_len.is_null() {
                *out_len = 0;
            }
            null_mut()
        }
    }
}

#[no_mangle]
pub unsafe extern "C" fn kk_shm_write_config(json_ptr: *const u8, json_len: usize) -> i32 {
    let bytes = slice_from_raw(json_ptr, json_len);
    if shm::write_config(bytes) {
        1
    } else {
        0
    }
}

#[no_mangle]
pub unsafe extern "C" fn kk_shm_get_cmd_seq(target_pid: u32) -> i64 {
    shm::get_cmd_seq(target_pid).unwrap_or(-1)
}

#[no_mangle]
pub unsafe extern "C" fn kk_shm_read_cmd_queue(target_pid: u32, out_len: *mut usize) -> *mut u8 {
    match shm::read_cmd_queue(target_pid) {
        Some(bytes) => alloc_return_buf(bytes, out_len),
        None => {
            if !out_len.is_null() {
                *out_len = 0;
            }
            null_mut()
        }
    }
}

#[no_mangle]
pub unsafe extern "C" fn kk_shm_write_cmd_queue(
    target_pid: u32,
    last_seq: i64,
    json_ptr: *const u8,
    json_len: usize,
) -> i32 {
    let bytes = slice_from_raw(json_ptr, json_len);
    if shm::write_cmd_queue(target_pid, last_seq, bytes) {
        1
    } else {
        0
    }
}

#[no_mangle]
pub unsafe extern "C" fn kk_shm_append_log(line_ptr: *const u8, line_len: usize) -> i32 {
    let bytes = slice_from_raw(line_ptr, line_len);
    if shm::append_log(bytes) {
        1
    } else {
        0
    }
}

#[no_mangle]
pub unsafe extern "C" fn kk_shm_read_logs(out_len: *mut usize) -> *mut u8 {
    match shm::read_logs() {
        Some(bytes) => alloc_return_buf(bytes, out_len),
        None => {
            if !out_len.is_null() {
                *out_len = 0;
            }
            null_mut()
        }
    }
}

#[no_mangle]
pub unsafe extern "C" fn kk_shm_get_stats(
    out_active_tabs: *mut u32,
    out_reads: *mut u64,
    out_writes: *mut u64,
) -> i32 {
    match shm::get_stats() {
        Some((active, reads, writes)) => {
            if !out_active_tabs.is_null() {
                *out_active_tabs = active;
            }
            if !out_reads.is_null() {
                *out_reads = reads;
            }
            if !out_writes.is_null() {
                *out_writes = writes;
            }
            1
        }
        None => 0,
    }
}

#[no_mangle]
pub unsafe extern "C" fn kk_discover_chapters(
    scripts_root_ptr: *const u8,
    scripts_root_len: usize,
    rel_folder_ptr: *const u8,
    rel_folder_len: usize,
    quest_json_ptr: *const u8,
    quest_json_len: usize,
    include_member: i32,
    out_len: *mut usize,
) -> *mut u8 {
    let scripts_root = std::str::from_utf8(slice_from_raw(scripts_root_ptr, scripts_root_len)).unwrap_or("");
    let rel_folder = std::str::from_utf8(slice_from_raw(rel_folder_ptr, rel_folder_len)).unwrap_or("");
    let quest_json = std::str::from_utf8(slice_from_raw(quest_json_ptr, quest_json_len)).unwrap_or("");
    let bytes = scanner::discover_chapters(scripts_root, rel_folder, quest_json, include_member != 0);
    alloc_return_buf(bytes, out_len)
}

#[no_mangle]
pub unsafe extern "C" fn kk_load_vault_snapshots(
    vault_dir_ptr: *const u8,
    vault_dir_len: usize,
    out_len: *mut usize,
) -> *mut u8 {
    let vault_dir = std::str::from_utf8(slice_from_raw(vault_dir_ptr, vault_dir_len)).unwrap_or("");
    let bytes = scanner::load_vault_snapshots(vault_dir);
    alloc_return_buf(bytes, out_len)
}

#[no_mangle]
pub unsafe extern "C" fn kk_shm_write_tab_location(
    pid: u32,
    logged_in: i32,
    user_ptr: *const u8,
    user_len: usize,
    json_ptr: *const u8,
    json_len: usize,
    updated_ms: i64,
) -> i32 {
    let user = slice_from_raw(user_ptr, user_len);
    let json = slice_from_raw(json_ptr, json_len);
    if shm::write_tab_location(pid, logged_in != 0, user, json, updated_ms) {
        1
    } else {
        0
    }
}

#[no_mangle]
pub unsafe extern "C" fn kk_shm_read_tab_location(
    pid: u32,
    out_logged_in: *mut i32,
    out_len: *mut usize,
) -> *mut u8 {
    match shm::read_tab_location(pid) {
        Some((logged_in, bytes)) => {
            if !out_logged_in.is_null() {
                *out_logged_in = if logged_in { 1 } else { 0 };
            }
            alloc_return_buf(bytes, out_len)
        }
        None => {
            if !out_logged_in.is_null() {
                *out_logged_in = -1;
            }
            if !out_len.is_null() {
                *out_len = 0;
            }
            null_mut()
        }
    }
}

#[no_mangle]
pub unsafe extern "C" fn kk_shm_read_tab_username(
    pid: u32,
    out_logged_in: *mut i32,
    out_len: *mut usize,
) -> *mut u8 {
    match shm::read_tab_username(pid) {
        Some((logged_in, bytes)) => {
            if !out_logged_in.is_null() {
                *out_logged_in = if logged_in { 1 } else { 0 };
            }
            alloc_return_buf(bytes, out_len)
        }
        None => {
            if !out_logged_in.is_null() {
                *out_logged_in = -1;
            }
            if !out_len.is_null() {
                *out_len = 0;
            }
            null_mut()
        }
    }
}
