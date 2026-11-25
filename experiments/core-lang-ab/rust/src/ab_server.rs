#![forbid(unsafe_code)]

use std::env;
use std::io::{Read, Write};
use std::process::{ChildStdin, ChildStdout, Command, Stdio};
use std::time::Instant;

use ab_core::ffi::ShmSectorReader;
use ab_core::kernels::{
    kernel_k1_time, kernel_k2_normalize, kernel_k3_revision_64, kernel_k4_island, kernel_k6_soa_1m,
};
use ab_core::sim::{SECTOR_COUNT, SectorData, SimWorld};

struct GenClient {
    _child: std::process::Child,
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
            .spawn()
            .expect("failed to spawn AbGen.Cs");
        let stdin = child.stdin.take().unwrap();
        let mut stdout = child.stdout.take().unwrap();
        let mut ready = [0_u8; 1];
        stdout.read_exact(&mut ready).expect("AbGen.Cs failed ready handshake");
        let shm = ShmSectorReader::open(shm_name).expect("failed to open SHM");
        Self { _child: child, stdin, stdout, shm }
    }

    fn fetch_sector(&mut self, out: &mut SectorData) {
        self.stdin.write_all(&[1]).unwrap();
        self.stdin.flush().unwrap();
        let mut ack = [0_u8; 1];
        self.stdout.read_exact(&mut ack).unwrap();
        self.shm.read_sector(out);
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

fn run_s1_ticks(gen_client: &mut GenClient, sector: &mut SectorData, ticks: u64, every_n: u64) -> (f64, u64) {
    gen_client.fetch_sector(sector);
    let mut world = SimWorld::new(0x1337_BEEF_CAFE_0001, sector);
    let t0 = Instant::now();
    for t in 0..ticks {
        let need_fetch = t % every_n == 0;
        if need_fetch {
            gen_client.fetch_sector(sector);
        }
        world.tick_authority(sector, need_fetch);
    }
    let elapsed_ms = t0.elapsed().as_secs_f64() * 1000.0;
    (elapsed_ms, world.checksum())
}

fn main() {
    let args: Vec<String> = env::args().collect();
    if args.len() < 4 {
        eprintln!("Usage: ab_server <gen_exe> <shm_name> <mode> [warmup_ms] [rep_ms] [reps]");
        std::process::exit(2);
    }
    let gen_exe = &args[1];
    let shm_name = &args[2];
    let mode = &args[3];
    let warmup_ms: f64 = args.get(4).and_then(|s| s.parse().ok()).unwrap_or(5000.0);
    let rep_ms: f64 = args.get(5).and_then(|s| s.parse().ok()).unwrap_or(550.0);
    let reps: usize = args.get(6).and_then(|s| s.parse().ok()).unwrap_or(15);

    let mut gen_client = GenClient::start(gen_exe, shm_name);
    let mut sector = empty_sector();

    if mode == "checksum" {
        let (_, c1a) = run_s1_ticks(&mut gen_client, &mut sector, 120, 1);
        let (_, c1b) = run_s1_ticks(&mut gen_client, &mut sector, 120, 60);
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
            // Warmup & measure each kernel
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
            // k4 needs sector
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

    // Calibrate ticks per rep
    let (cal_ms, _) = run_s1_ticks(&mut gen_client, &mut sector, 60, every_n);
    let ticks_per_sec = 60.0 / (cal_ms / 1000.0).max(1e-6);
    let warmup_ticks = ((warmup_ms / 1000.0) * ticks_per_sec).max(60.0) as u64;
    let rep_ticks = ((rep_ms / 1000.0) * ticks_per_sec).max(60.0) as u64;

    let (_, w_chk) = run_s1_ticks(&mut gen_client, &mut sector, warmup_ticks, every_n);
    let mut samples = Vec::with_capacity(reps);
    let mut last_chk = w_chk;
    for _ in 0..reps {
        let (ms, chk) = run_s1_ticks(&mut gen_client, &mut sector, rep_ticks, every_n);
        last_chk = chk;
        samples.push(format!("{:.6}", ms / (rep_ticks as f64)));
    }
    println!("{{\"mode\":\"{}\",\"ticks_per_rep\":{},\"chk\":{},\"ms_per_tick\":[{}]}}", mode, rep_ticks, last_chk, samples.join(","));
}
