use std::env;
use std::ffi::{CString, c_char, c_int, c_void};

#[link(name = "kernel32")]
unsafe extern "system" {
    fn LoadLibraryW(lpLibFileName: *const u16) -> *mut c_void;
    fn GetProcAddress(hModule: *mut c_void, lpProcName: *const c_char) -> *const c_void;
}

type MonoSetDirsFn = unsafe extern "C" fn(*const c_char, *const c_char);
type MonoJitInitFn = unsafe extern "C" fn(*const c_char) -> *mut c_void;
type MonoDomainAssemblyOpenFn = unsafe extern "C" fn(*mut c_void, *const c_char) -> *mut c_void;
type MonoJitExecFn = unsafe extern "C" fn(*mut c_void, *mut c_void, c_int, *mut *mut c_char) -> c_int;
type MonoJitCleanupFn = unsafe extern "C" fn(*mut c_void);

unsafe fn get_proc<T>(module: *mut c_void, name: &str) -> T {
    let cname = CString::new(name).unwrap();
    let ptr = unsafe { GetProcAddress(module, cname.as_ptr()) };
    assert!(!ptr.is_null(), "Missing Mono export: {name}");
    unsafe { std::mem::transmute_copy(&ptr) }
}

fn main() {
    let args: Vec<String> = env::args().collect();
    if args.len() < 4 {
        eprintln!("Usage: mono_host <mono_dll> <mono_root> <assembly_exe> [args...]");
        std::process::exit(2);
    }
    let mono_dll = &args[1];
    let mono_root = &args[2];
    let assembly_exe = &args[3];

    let wide: Vec<u16> = mono_dll.encode_utf16().chain(std::iter::once(0)).collect();
    let lib = unsafe { LoadLibraryW(wide.as_ptr()) };
    assert!(!lib.is_null(), "Failed to LoadLibraryW: {mono_dll}");

    unsafe {
        let mono_set_dirs: MonoSetDirsFn = get_proc(lib, "mono_set_dirs");
        let mono_jit_init: MonoJitInitFn = get_proc(lib, "mono_jit_init");
        let mono_domain_assembly_open: MonoDomainAssemblyOpenFn = get_proc(lib, "mono_domain_assembly_open");
        let mono_jit_exec: MonoJitExecFn = get_proc(lib, "mono_jit_exec");
        let mono_jit_cleanup: MonoJitCleanupFn = get_proc(lib, "mono_jit_cleanup");

        let lib_dir = CString::new(format!("{mono_root}\\lib")).unwrap();
        let etc_dir = CString::new(format!("{mono_root}\\etc")).unwrap();
        mono_set_dirs(lib_dir.as_ptr(), etc_dir.as_ptr());

        let domain_name = CString::new("WhatIfAbMono").unwrap();
        let domain = mono_jit_init(domain_name.as_ptr());
        assert!(!domain.is_null(), "mono_jit_init failed");

        let asm_path = CString::new(assembly_exe.as_str()).unwrap();
        let assembly = mono_domain_assembly_open(domain, asm_path.as_ptr());
        assert!(!assembly.is_null(), "mono_domain_assembly_open failed: {assembly_exe}");

        let c_args: Vec<CString> = args[3..].iter().map(|s| CString::new(s.as_str()).unwrap()).collect();
        let mut ptrs: Vec<*mut c_char> = c_args.iter().map(|s| s.as_ptr() as *mut c_char).collect();
        let rc = mono_jit_exec(domain, assembly, ptrs.len() as c_int, ptrs.as_mut_ptr());
        if args.get(4).map(|s| s.as_str()) != Some("checksum") {
            let (aff, prio, peak) = ab_core::ffi::handle_proc_info(None);
            println!("{{\"host_affinity\":{aff},\"host_priority\":{prio},\"host_peak_ws_bytes\":{peak}}}");
        }
        mono_jit_cleanup(domain);
        std::process::exit(rc);
    }
}
