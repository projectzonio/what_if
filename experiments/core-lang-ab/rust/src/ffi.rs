use std::ffi::c_void;
use std::ptr;

use crate::sim::{SECTOR_COUNT, SPHERE_COUNT, SectorData, SnapshotState, XorShift64Star};

#[link(name = "kernel32")]
unsafe extern "system" {
    fn OpenFileMappingW(dwDesiredAccess: u32, bInheritHandle: i32, lpName: *const u16) -> *mut c_void;
    fn MapViewOfFile(
        hFileMappingObject: *mut c_void,
        dwDesiredAccess: u32,
        dwFileOffsetHigh: u32,
        dwFileOffsetLow: u32,
        dwNumberOfBytesToMap: usize,
    ) -> *const c_void;
    fn UnmapViewOfFile(lpBaseAddress: *const c_void) -> i32;
    fn CloseHandle(hObject: *mut c_void) -> i32;
    fn GetCurrentProcess() -> *mut c_void;
    fn GetProcessAffinityMask(hProcess: *mut c_void, lpProcessAffinityMask: *mut usize, lpSystemAffinityMask: *mut usize) -> i32;
    fn GetPriorityClass(hProcess: *mut c_void) -> u32;
    fn K32GetProcessMemoryInfo(process: *mut c_void, ppsmemCounters: *mut ProcessMemoryCounters, cb: u32) -> i32;
}

#[repr(C)]
#[derive(Default)]
struct ProcessMemoryCounters {
    cb: u32, page_fault_count: u32, peak_working_set_size: usize, working_set_size: usize,
    quota_peak_paged: usize, quota_paged: usize, quota_peak_nonpaged: usize, quota_nonpaged: usize,
    pagefile: usize, peak_pagefile: usize,
}

const FILE_MAP_READ: u32 = 0x0004;
pub const SHM_BYTES: usize = 64 + SECTOR_COUNT * 8;

pub fn handle_proc_info(raw_handle: Option<usize>) -> (usize, u32, u64) {
    unsafe {
        let h = raw_handle.map_or_else(|| GetCurrentProcess(), |v| v as *mut c_void);
        let (mut proc_mask, mut sys_mask) = (0usize, 0usize);
        GetProcessAffinityMask(h, &mut proc_mask, &mut sys_mask);
        let mut pmc = ProcessMemoryCounters { cb: std::mem::size_of::<ProcessMemoryCounters>() as u32, ..Default::default() };
        K32GetProcessMemoryInfo(h, &mut pmc, pmc.cb);
        (proc_mask, GetPriorityClass(h), pmc.peak_working_set_size as u64)
    }
}

pub struct ShmSectorReader {
    handle: *mut c_void,
    ptr: *const u8,
    pub gen_affinity: usize,
    pub gen_priority: u32,
}

impl ShmSectorReader {
    pub fn open(name: &str) -> Result<Self, String> {
        let wide: Vec<u16> = name.encode_utf16().chain(std::iter::once(0)).collect();
        unsafe {
            let handle = OpenFileMappingW(FILE_MAP_READ, 0, wide.as_ptr());
            if handle.is_null() {
                return Err(format!("OpenFileMappingW failed for {name}"));
            }
            let ptr = MapViewOfFile(handle, FILE_MAP_READ, 0, 0, SHM_BYTES) as *const u8;
            if ptr.is_null() {
                CloseHandle(handle);
                return Err(format!("MapViewOfFile failed for {name}"));
            }
            let off = 48 + SECTOR_COUNT * 8;
            let gen_affinity = ptr::read_unaligned(ptr.add(off) as *const i64) as usize;
            let gen_priority = ptr::read_unaligned(ptr.add(off + 8) as *const u32);
            Ok(Self { handle, ptr, gen_affinity, gen_priority })
        }
    }

    pub fn read_sector(&self, out: &mut SectorData) {
        unsafe {
            out.version = ptr::read_unaligned(self.ptr as *const u64);
            out.hash = ptr::read_unaligned(self.ptr.add(8) as *const u64);
            out.x0 = ptr::read_unaligned(self.ptr.add(16) as *const f64);
            out.z0 = ptr::read_unaligned(self.ptr.add(24) as *const f64);
            out.inv_dx = ptr::read_unaligned(self.ptr.add(32) as *const f64);
            out.inv_dz = ptr::read_unaligned(self.ptr.add(40) as *const f64);
            if out.heights.len() != SECTOR_COUNT {
                out.heights.resize(SECTOR_COUNT, 0.0);
            }
            ptr::copy_nonoverlapping(
                self.ptr.add(48) as *const f64,
                out.heights.as_mut_ptr(),
                SECTOR_COUNT,
            );
        }
    }
}

impl Drop for ShmSectorReader {
    fn drop(&mut self) {
        unsafe {
            if !self.ptr.is_null() {
                UnmapViewOfFile(self.ptr as *const c_void);
            }
            if !self.handle.is_null() {
                CloseHandle(self.handle);
            }
        }
    }
}

pub struct SnapshotHandle {
    states: Vec<SnapshotState>,
}

#[unsafe(no_mangle)]
pub extern "C" fn ab_snapshot_create(seed: u64) -> *mut SnapshotHandle {
    let mut rng = XorShift64Star::new(seed);
    let mut states = Vec::with_capacity(SPHERE_COUNT);
    for _ in 0..SPHERE_COUNT {
        states.push(SnapshotState {
            px: (rng.next_f64() * 300.0) as f32,
            py: (rng.next_f64() * 50.0) as f32,
            pz: (rng.next_f64() * 300.0) as f32,
            rx: (rng.next_f64() - 0.5) as f32,
            ry: (rng.next_f64() - 0.5) as f32,
            rz: (rng.next_f64() - 0.5) as f32,
            rw: 1.0,
        });
    }
    Box::into_raw(Box::new(SnapshotHandle { states }))
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ab_snapshot_destroy(handle: *mut SnapshotHandle) {
    if !handle.is_null() {
        unsafe {
            drop(Box::from_raw(handle));
        }
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ab_snapshot_read_batch(
    handle: *const SnapshotHandle,
    out_pos: *mut f32,
    out_rot: *mut f32,
    count: i32,
) -> i32 {
    if handle.is_null() || out_pos.is_null() || out_rot.is_null() || count <= 0 {
        return 1;
    }
    let h = unsafe { &*handle };
    let n = (count as usize).min(h.states.len());
    for i in 0..n {
        let s = h.states[i];
        unsafe {
            let p = out_pos.add(i * 3);
            *p = s.px;
            *p.add(1) = s.py;
            *p.add(2) = s.pz;
            let r = out_rot.add(i * 4);
            *r = s.rx;
            *r.add(1) = s.ry;
            *r.add(2) = s.rz;
            *r.add(3) = s.rw;
        }
    }
    0
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ab_snapshot_read_one(
    handle: *const SnapshotHandle,
    index: i32,
    out_px: *mut f32,
    out_py: *mut f32,
    out_pz: *mut f32,
    out_rx: *mut f32,
    out_ry: *mut f32,
    out_rz: *mut f32,
    out_rw: *mut f32,
) -> i32 {
    if handle.is_null() || index < 0 {
        return 1;
    }
    let h = unsafe { &*handle };
    let idx = index as usize;
    if idx >= h.states.len() {
        return 1;
    }
    let s = h.states[idx];
    unsafe {
        *out_px = s.px;
        *out_py = s.py;
        *out_pz = s.pz;
        *out_rx = s.rx;
        *out_ry = s.ry;
        *out_rz = s.rz;
        *out_rw = s.rw;
    }
    0
}
