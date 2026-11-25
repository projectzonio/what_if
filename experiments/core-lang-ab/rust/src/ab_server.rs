#![forbid(unsafe_code)]

use std::env;
use std::io::{Read, Write};
use std::os::windows::io::AsRawHandle;
use std::os::windows::process::CommandExt;
use std::process::{ChildStdin, ChildStdout, Command, Stdio};
use std::time::Instant;

use ab_core::ffi::{ShmSectorReader, handle_proc_info};
use ab_core::kernels::{
    kernel_k1_time, kernel_k2_normalize, kernel_k3_revision_64, kernel_k4_island, kernel_k6_soa_1m,
};
use ab_core::sim::{SECTOR_COUNT, SectorData, SimWorld, WorkloadStats};

struct GenClient {
    child: std::process::Child,
    stdin: ChildStdin,
    stdout: ChildStdout,
    shm: ShmSectorReader,
}

impl GenClient {
    fn start(gen_exe: &str, shm_name: &str) -> Self {
        let mut child = Command::new(gen_exe)
            .arg(shm_name)
            .stdin(Stdio::piped())
            .stdout(Stdio::piped())
            .creation_flags(0x00000080)
            .spawn()
            .expect("failed to spawn AbGen.Cs");
        let stdin = child.stdin.take().unwrap();
        let mut stdout = child.stdout.take().unwrap();
        let mut ready = [0_u8; 1];
        stdout.read_exact(&mut ready).expect("AbGen.Cs failed ready handshake");
        let shm = ShmSectorReader::open(shm_name).expect("failed to open SHM");
        Self { child, stdin, stdout, shm }
    }

    fn fetch_sector(&mut self, out: &mut SectorData) {
        self.stdin.write_all(&[1]).unwrap();
        self.stdin.flush().unwrap();
        let mut ack = [0_u8; 1];
        self.stdout.read_exact(&mut ack).unwrap();
        self.shm.read_sector(out);
    }

    fn proc_info(&self) -> (usize, u32, u64) {
        let (_, _, peak_ws) = handle_proc_info(Some(self.child.as_raw_handle() as usize));
        (self.shm.gen_affinity, self.shm.gen_priority, peak_ws)
    }
}

fn empty_sector() -> SectorData {
    SectorData {
        version: 0,
        hash: 0,
        x0: 0.0,
        z0: 0.0,
        inv_dx: 1.0,
        inv_dz: 1.0,
        heights: vec![0.0; SECTOR_COUNT],
    }
}

fn run_s1_rep(
    gen_client: &mut GenClient,
    sector: &mut SectorData,
    ticks: u64,
    every_n: u64,
    worlds_per_rep: usize,
    mut tick_ms: Option<&mut [f64]>,
) -> (f64, u64, WorkloadStats) {
    gen_client.fetch_sector(sector);
    let mut worlds: Vec<SimWorld> = (0..worlds_per_rep)
        .map(|w| SimWorld::new(0x1337_BEEF_CAFE_0001 + (w as u64), sector))
        .collect();
    let mut idx = 0_usize;
    let rep_t0 = Instant::now();
    for world in &mut worlds {
        for t in 0..ticks {
            let need_fetch = t % every_n == 0;
            let t0 = Instant::now();
            if need_fetch { gen_client.fetch_sector(sector); }
            world.tick_authority(sector, need_fetch);
            if let Some(buf) = tick_ms.as_deref_mut() {
                buf[idx] = t0.elapsed().as_secs_f64() * 1000.0;
                idx += 1;
            }
        }
    }
    let elapsed_ms = rep_t0.elapsed().as_secs_f64() * 1000.0;
    let chk = worlds.last().unwrap().checksum();
    let wl = worlds[0].workload_stats(sector);
    (elapsed_ms, chk, wl)
}

fn wl_json(w: &WorkloadStats) -> String {
    format!(
        "{{\"max_cell_occupancy\":{},\"out_of_sector\":{},\"collision_pairs\":{}}}",
        w.max_cell_occupancy, w.out_of_sector, w.collision_pairs
    )
}

fn main() {
    let args: Vec<String> = env::args().collect();
    if args.len() < 4 {
        eprintln!("Usage: ab_server <gen_exe> <shm_name> <mode> [warmup_ms] [ticks_or_rep_ms] [reps] [worlds_per_rep]");
        std::process::exit(2);
    }
    let gen_exe = &args[1];
    let shm_name = &args[2];
    let mode = &args[3];
    let warmup_ms: f64 = args.get(4).and_then(|s| s.parse().ok()).unwrap_or(5000.0);
    let arg5: f64 = args.get(5).and_then(|s| s.parse().ok()).unwrap_or(240.0);
    let reps: usize = args.get(6).and_then(|s| s.parse().ok()).unwrap_or(15);
    let worlds_per_rep: usize = args.get(7).and_then(|s| s.parse().ok()).unwrap_or(1);

    let mut gen_client = GenClient::start(gen_exe, shm_name);
    let mut sector = empty_sector();

    if mode == "checksum" {
        let (_, c1a, _) = run_s1_rep(&mut gen_client, &mut sector, 120, 1, 1, None);
        let (_, c1b, _) = run_s1_rep(&mut gen_client, &mut sector, 120, 60, 1, None);
        let k1 = kernel_k1_time();
        let k2 = kernel_k2_normalize();
        let k3 = kernel_k3_revision_64();
        let k4 = kernel_k4_island(&sector);
        let k6 = kernel_k6_soa_1m();
        println!(
            "{{\"s1a\":{},\"s1b\":{},\"k1\":{},\"k2\":{},\"k3\":{},\"k4\":{},\"k6\":{}}}",
            c1a, c1b, k1, k2, k3, k4, k6
        );
        return;
    }

    let every_n = match mode.as_str() {
        "s1a" => 1_u64,
        "s1b" => 60_u64,
        "kernels" => {
            let rep_ms = if args.len() > 5 { arg5 } else { 550.0 };
            let mut results = Vec::new();
            for (name, f) in [
                ("k1", kernel_k1_time as fn() -> u64),
                ("k2", kernel_k2_normalize as fn() -> u64),
                ("k3", kernel_k3_revision_64 as fn() -> u64),
                ("k6", kernel_k6_soa_1m as fn() -> u64),
            ] {
                let w_start = Instant::now();
                let mut chk = 0_u64;
                while w_start.elapsed().as_secs_f64() * 1000.0 < warmup_ms {
                    chk ^= f();
                }
                let mut times = Vec::with_capacity(reps);
                for _ in 0..reps {
                    let mut count = 0_u64;
                    let r_start = Instant::now();
                    while r_start.elapsed().as_secs_f64() * 1000.0 < rep_ms {
                        chk ^= f();
                        count += 1;
                    }
                    let ms_per_op = (r_start.elapsed().as_secs_f64() * 1000.0) / (count as f64);
                    times.push(format!("{:.6}", ms_per_op));
                }
                results.push(format!("\"{}\":{{\"chk\":{},\"ms\":[{}]}}", name, chk, times.join(",")));
            }
            gen_client.fetch_sector(&mut sector);
            let w_start = Instant::now();
            let mut chk4 = 0_u64;
            while w_start.elapsed().as_secs_f64() * 1000.0 < warmup_ms {
                chk4 ^= kernel_k4_island(&sector);
            }
            let mut times4 = Vec::with_capacity(reps);
            for _ in 0..reps {
                let mut count = 0_u64;
                let r_start = Instant::now();
                while r_start.elapsed().as_secs_f64() * 1000.0 < rep_ms {
                    chk4 ^= kernel_k4_island(&sector);
                    count += 1;
                }
                let ms_per_op = (r_start.elapsed().as_secs_f64() * 1000.0) / (count as f64);
                times4.push(format!("{:.6}", ms_per_op));
            }
            results.push(format!("\"k4\":{{\"chk\":{},\"ms\":[{}]}}", chk4, times4.join(",")));
            println!("{{{}}}", results.join(","));
            return;
        }
        _ => {
            eprintln!("Unknown mode: {mode}");
            std::process::exit(2);
        }
    };

    let ticks_per_rep = arg5.max(1.0) as u64;
    let total_ticks_per_rep = (ticks_per_rep as usize) * worlds_per_rep;
    gen_client.fetch_sector(&mut sector);
    let wl_start = SimWorld::new(0x1337_BEEF_CAFE_0001, &sector).workload_stats(&sector);

    let w_start = Instant::now();
    let mut last_chk = 0_u64;
    while w_start.elapsed().as_secs_f64() * 1000.0 < warmup_ms {
        let (_, chk, _) = run_s1_rep(&mut gen_client, &mut sector, ticks_per_rep, every_n, worlds_per_rep, None);
        last_chk = chk;
    }

    let mut tick_ms = vec![0.0_f64; reps * total_ticks_per_rep];
    let mut samples = Vec::with_capacity(reps);
    let mut rep_totals = Vec::with_capacity(reps);
    let mut wl_end = WorkloadStats { max_cell_occupancy: 0, out_of_sector: 0, collision_pairs: 0 };
    for r in 0..reps {
        let slice = &mut tick_ms[r * total_ticks_per_rep..(r + 1) * total_ticks_per_rep];
        let (ms, chk, wl) = run_s1_rep(&mut gen_client, &mut sector, ticks_per_rep, every_n, worlds_per_rep, Some(slice));
        last_chk = chk;
        wl_end = wl;
        samples.push(format!("{:.6}", ms / (total_ticks_per_rep as f64)));
        rep_totals.push(format!("{:.3}", ms));
    }
    let tick_strs: Vec<String> = tick_ms.iter().map(|v| format!("{:.5}", v)).collect();
    let (self_aff, self_prio, self_peak) = handle_proc_info(None);
    let (gen_aff, gen_prio, gen_peak) = gen_client.proc_info();
    println!(
        "{{\"mode\":\"{}\",\"ticks_per_rep\":{},\"worlds_per_rep\":{},\"chk\":{},\"affinity\":{},\"priority\":{},\"gen_affinity\":{},\"gen_priority\":{},\"peak_ws_bytes\":{},\"server_peak_ws_bytes\":{},\"gen_peak_ws_bytes\":{},\"workload_start\":{},\"workload_end\":{},\"ms_per_tick\":[{}],\"rep_total_ms\":[{}],\"tick_ms\":[{}]}}",
        mode, ticks_per_rep, worlds_per_rep, last_chk, self_aff, self_prio, gen_aff, gen_prio,
        self_peak + gen_peak, self_peak, gen_peak,
        wl_json(&wl_start), wl_json(&wl_end), samples.join(","), rep_totals.join(","), tick_strs.join(",")
    );
}
