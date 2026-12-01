import argparse, ctypes, json, math, os, shutil, statistics, struct, subprocess, sys, time
from array import array
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
EXP_DIR = Path(__file__).resolve().parent
RESULTS_DIR = EXP_DIR / "results"
TMP_DIR = ROOT / "artifacts" / "tmp"
sys.path.insert(0, str(ROOT / "tools" / "assets"))
import store_paths  # noqa: E402  (machine locks, ADR-018)
RESULTS_DIR.mkdir(parents=True, exist_ok=True)
TMP_DIR.mkdir(parents=True, exist_ok=True)

RUST_DIR = EXP_DIR / "rust"
RUST_BIN = RUST_DIR / "target" / "release"
CS_BIN = ROOT / "artifacts" / "bin"
MONO_DIR = Path(r"D:\Program Files\Unity\Hub\Editor\6000.3.26f1\Editor\Data\MonoBleedingEdge")
MONO_DLL = MONO_DIR / "EmbedRuntime" / "mono-2.0-bdwgc.dll"
MCS_BAT = MONO_DIR / "bin" / "mcs.bat"
MONO_NETSTD = MONO_DIR / "lib" / "mono" / "4.7.2-api" / "Facades" / "netstandard.dll"
MONO_CLIENT_DIR = EXP_DIR / "csharp" / "AbMonoClient"
MONO_CLIENT_EXE = MONO_CLIENT_DIR / "bin" / "Release" / "AbMonoClient.exe"
AB_SERVER_RS, AB_CORE_DLL, MONO_HOST_EXE = RUST_BIN / "ab_server.exe", RUST_BIN / "ab_core.dll", RUST_BIN / "mono_host.exe"
AB_GEN_CS, AB_SERVER_CS, CORE_CS_DLL = CS_BIN / "AbGen.Cs" / "release" / "AbGen.Cs.exe", CS_BIN / "AbServer.Cs" / "release" / "AbServer.Cs.exe", CS_BIN / "WhatIf.Core.Cs" / "release" / "WhatIf.Core.Cs.dll"
HIGH_PRIORITY_CLASS, AFFINITY_MASK = 0x00000080, 0x4


class FILETIME(ctypes.Structure):
    _fields_ = [("dwLowDateTime", ctypes.c_uint32), ("dwHighDateTime", ctypes.c_uint32)]


class SYSTEM_POWER_STATUS(ctypes.Structure):
    _fields_ = [("ACLineStatus", ctypes.c_byte), ("BatteryFlag", ctypes.c_byte), ("BatteryLifePercent", ctypes.c_byte), ("SystemStatusFlag", ctypes.c_byte), ("BatteryLifeTime", ctypes.c_ulong), ("BatteryFullLifeTime", ctypes.c_ulong)]


def get_system_times() -> tuple[int, int, int]:
    idle, kern, user = FILETIME(), FILETIME(), FILETIME()
    ctypes.windll.kernel32.GetSystemTimes(ctypes.byref(idle), ctypes.byref(kern), ctypes.byref(user))
    return tuple((ft.dwHighDateTime << 32) | ft.dwLowDateTime for ft in (idle, kern, user))


def sys_busy_pct(t1: tuple[int, int, int], t2: tuple[int, int, int]) -> float:
    total = (t2[1] - t1[1]) + (t2[2] - t1[2])
    return (100.0 * max(0, total - (t2[0] - t1[0])) / total) if total > 0 else 0.0


def pin_self() -> None:
    k32 = ctypes.windll.kernel32
    k32.GetCurrentProcess.restype = ctypes.c_void_p
    k32.SetPriorityClass.argtypes = [ctypes.c_void_p, ctypes.c_uint32]
    k32.SetProcessAffinityMask.argtypes = [ctypes.c_void_p, ctypes.c_size_t]
    cur = k32.GetCurrentProcess()
    if not k32.SetPriorityClass(cur, HIGH_PRIORITY_CLASS) or not k32.SetProcessAffinityMask(cur, AFFINITY_MASK):
        raise RuntimeError("Failed to pin self priority/affinity")


def top5_busy_processes() -> list[str]:
    ps = "$a=Get-Process|Select Id,ProcessName,CPU; Start-Sleep -Milliseconds 1000; $b=Get-Process|Select Id,ProcessName,CPU; $m=@{}; foreach($x in $a){$m[$x.Id]=$x.CPU}; $b|%{[PSCustomObject]@{N=$_.ProcessName;I=$_.Id;D=if($m.ContainsKey($_.Id) -and $_.CPU -ne $null -and $m[$_.Id] -ne $null){$_.CPU-$m[$_.Id]}else{0}}}|Sort D -Desc|Select -First 5|%{\"$($_.N) (PID $($_.I)): $($_.D.ToString('F2'))s\"}"
    return [l.strip() for l in subprocess.run(["powershell", "-NoProfile", "-Command", ps], capture_output=True, text=True, encoding="utf-8", errors="replace").stdout.splitlines() if l.strip()]


def check_preflight() -> list[str]:
    issues, sps = [], SYSTEM_POWER_STATUS()
    if ctypes.windll.kernel32.GetSystemPowerStatus(ctypes.byref(sps)) and sps.ACLineStatus != 1:
        issues.append(f"Not on AC power (ACLineStatus={sps.ACLineStatus})")
    for p in store_paths.machine_locks():  # ADR-018 point 6: gpu.lock of the pool-supervisor + legacy NightRacer locks
        if p.exists():
            issues.append(f"Lock present: {p}")
    r = subprocess.run([sys.executable, "-X", "utf8", str(ROOT / "agent_pool" / "scripts" / "pool.py"), "status"], cwd=ROOT, capture_output=True, text=True, encoding="utf-8", errors="replace")
    for line in r.stdout.splitlines():
        parts = line.split()
        if len(parts) >= 2 and parts[0].startswith("WI-") and parts[0] != "WI-022" and parts[1] == "in_progress":
            issues.append(f"Other ticket in_progress: {line}")
    for line in subprocess.run(["tasklist", "/FO", "CSV", "/NH"], capture_output=True, text=True, encoding="utf-8", errors="replace").stdout.splitlines():
        if "unity.exe" in line.lower() or "nightracer" in line.lower():
            issues.append(f"Forbidden process running: {line}")
    return issues


def run_child(cmd: list[str], cwd: Path | None = None, merge_host: bool = False) -> tuple[dict, float]:
    t1 = get_system_times()
    proc = subprocess.Popen(cmd, cwd=cwd or ROOT, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, encoding="utf-8", errors="replace", creationflags=HIGH_PRIORITY_CLASS)
    out, err = proc.communicate()
    t2 = get_system_times()
    if proc.returncode != 0:
        raise RuntimeError(f"Command failed ({proc.returncode}): {' '.join(cmd)}\n{err}\n{out}")
    lines = [l.lstrip("\ufeff") for l in out.lstrip("\ufeff").strip().splitlines() if l.strip()]
    d = json.loads(lines[-2] if merge_host else lines[-1])
    if merge_host:
        h = json.loads(lines[-1])
        d.update({"affinity": h["host_affinity"], "priority": h["host_priority"], "peak_ws_bytes": h["host_peak_ws_bytes"]})
    return d, round(sys_busy_pct(t1, t2), 2)


def stats(xs: list[float]) -> dict:
    s = sorted(xs)
    med = statistics.median(s)
    return {"n": len(s), "median": med, "mad": statistics.median([abs(x - med) for x in s]), "p99": s[min(len(s) - 1, int(math.ceil(0.99 * len(s))) - 1)], "max": s[-1], "min": s[0], "raw": xs}


def tick_stats(xs: list[float]) -> dict:
    s = sorted(xs)
    n = len(s)
    q = lambda p: s[min(n - 1, int(math.ceil(p * n)) - 1)]
    return {"n": n, "p50": statistics.median(s), "p99": q(0.99), "p999": q(0.999), "max": s[-1]}


def verify_pin(d: dict, arm: str) -> None:
    if d.get("affinity") != AFFINITY_MASK or d.get("priority") != HIGH_PRIORITY_CLASS:
        raise RuntimeError(f"Pin mismatch ({arm}): aff={d.get('affinity')} prio={d.get('priority')}")
    if arm == "A" and "gen_affinity" in d and (d["gen_affinity"] != AFFINITY_MASK or d["gen_priority"] != HIGH_PRIORITY_CLASS):
        raise RuntimeError(f"AbGen.Cs pin mismatch: aff={d['gen_affinity']} prio={d['gen_priority']}")


def run_arm_s1(arm: str, mode: str, warmup_ms: int, ticks: int, reps: int, worlds: int, tag: str) -> tuple[dict, float]:
    cmd = ([str(AB_SERVER_RS), str(AB_GEN_CS), f"WhatIfAbShm_{tag}"] if arm == "A" else [str(AB_SERVER_CS)]) + [mode, str(warmup_ms), str(ticks), str(reps), str(worlds)]
    d, busy = run_child(cmd)
    verify_pin(d, arm)
    return d, busy


def run_arm_s2(arm: str, warmup_ms: int, frames: int, reps: int, tag: str) -> tuple[dict, float, list[float]]:
    raw_path = TMP_DIR / f"s2_{tag}.bin"
    cmd = [str(MONO_HOST_EXE), str(MONO_DLL), str(MONO_DIR), str(MONO_CLIENT_EXE), "rust" if arm == "A" else "cs", str(warmup_ms), str(frames), str(reps), str(raw_path)]
    d, busy = run_child(cmd, merge_host=True)
    verify_pin(d, arm)
    raw_bytes = raw_path.read_bytes()
    raw_path.unlink(missing_ok=True)
    return d, busy, list(struct.unpack(f"<{len(raw_bytes) // 8}d", raw_bytes))


CYCLE = [("A1", "B1", "B2", "A2"), ("B2", "A2", "A1", "B1"), ("A2", "B2", "B1", "A1"), ("B1", "A1", "A2", "B2")]
LABELS = ("A1", "A2", "B1", "B2")
DISTURBED_PCT = 18.0


def block_order(blocks: int) -> list[tuple[str, str, str, str]]:
    return [CYCLE[i % 4] for i in range(blocks)]


def analyze_scenario(scenario: str, procs: list[dict], ticks_a: array, ticks_b: array) -> dict:
    if len({p["chk"] for p in procs}) != 1:
        raise ValueError(f"{scenario}: chk mismatch across processes")
    if scenario != "s2":
        if len({p["ticks_per_rep"] for p in procs}) != 1:
            raise ValueError(f"{scenario}: ticks_per_rep mismatch")
        if len({json.dumps(p["workload_start"], sort_keys=True) for p in procs}) != 1 or len({json.dumps(p["workload_end"], sort_keys=True) for p in procs}) != 1:
            raise ValueError(f"{scenario}: workload mismatch")
    disturbed = {l: sum(1 for p in procs if p["label"] == l and p["sys_busy_pct"] > DISTURBED_PCT) for l in LABELS}
    by_lbl = {l: [x for p in procs if p["label"] == l for x in p["reps"]] for l in LABELS}
    aa_pct = lambda xs, ys: abs(statistics.median(xs) - statistics.median(ys)) / max(min(statistics.median(xs), statistics.median(ys)), 1e-12) * 100.0
    aa_a, aa_b = aa_pct(by_lbl["A1"], by_lbl["A2"]), aa_pct(by_lbl["B1"], by_lbl["B2"])
    sa, sb = stats(by_lbl["A1"] + by_lbl["A2"]), stats(by_lbl["B1"] + by_lbl["B2"])
    n_blocks = max(p["block"] for p in procs) + 1
    blk_rs = [statistics.median([x for p in procs if p["block"] == b and p["label"][0] == "A" for x in p["reps"]]) / statistics.median([x for p in procs if p["block"] == b and p["label"][0] == "B" for x in p["reps"]]) for b in range(n_blocks)]
    out = {
        "A": sa, "B": sb, "r": sa["median"] / sb["median"], "r_parovy": statistics.median(blk_rs), "r_parovy_range": [min(blk_rs), max(blk_rs)],
        "aa_A": aa_a, "aa_B": aa_b, "aa_noise": max(aa_a, aa_b), "aa_pass": aa_a <= 2.0 and aa_b <= 2.0,
        "disturbed": disturbed, "disturbed_fail": any(c > 2 for c in disturbed.values()), "chk": procs[0]["chk"],
        "tick_stats_A": tick_stats(ticks_a), "tick_stats_B": tick_stats(ticks_b),
        "peak_ws_bytes": {"A": max(p["peak_ws_bytes"] for p in procs if p["label"][0] == "A"), "B": max(p["peak_ws_bytes"] for p in procs if p["label"][0] == "B")},
    }
    if scenario != "s2":
        out.update({"workload_start": procs[0]["workload_start"], "workload_end": procs[0]["workload_end"], "rep_total_ms_min": min(x for p in procs for x in p["rep_total_ms"])})
    else:
        out.update({"diff_ms": sa["median"] - sb["median"], "per_entity_A": stats([x for p in procs if p["label"][0] == "A" for x in p["per_entity_ms"]]), "per_entity_B": stats([x for p in procs if p["label"][0] == "B" for x in p["per_entity_ms"]])})
    return out


def interleaved(scenario: str, blocks: int, warmup_ms: int, ticks: int, worlds: int, frames: int, reps: int, t_meas: float) -> tuple[dict, list[dict]]:
    procs, ticks_a, ticks_b = [], array("d"), array("d")
    for b_idx, order in enumerate(block_order(blocks)):
        for pos, label in enumerate(order):
            arm, tag, off = ("A" if label[0] == "A" else "B"), f"{scenario}_b{b_idx}_p{pos}_{label}", round(time.monotonic() - t_meas, 2)
            if scenario != "s2":
                d, busy = run_arm_s1(arm, scenario, warmup_ms, ticks, reps, worlds, tag)
                (ticks_a if arm == "A" else ticks_b).extend(d["tick_ms"])
                procs.append({"label": label, "block": b_idx, "pos": pos, "offset_s": off, "sys_busy_pct": busy, "reps": d["ms_per_tick"], "chk": d["chk"], "ticks_per_rep": d["ticks_per_rep"], "workload_start": d["workload_start"], "workload_end": d["workload_end"], "rep_total_ms": d["rep_total_ms"], "peak_ws_bytes": d["peak_ws_bytes"]})
            else:
                d, busy, fa = run_arm_s2(arm, warmup_ms, frames, reps, tag)
                (ticks_a if arm == "A" else ticks_b).extend(fa)
                procs.append({"label": label, "block": b_idx, "pos": pos, "offset_s": off, "sys_busy_pct": busy, "reps": d["batch_ms"], "chk": d["chk"], "frames_per_rep": frames, "per_entity_ms": d["per_entity_ms"], "peak_ws_bytes": d["peak_ws_bytes"]})
    return analyze_scenario(scenario, procs, ticks_a, ticks_b), procs


def evaluate_exit(scenarios: dict[str, dict]) -> int:
    if any(s["disturbed_fail"] for s in scenarios.values()):
        return 2
    if not all(s["aa_pass"] for s in scenarios.values()):
        return 3
    return 0


def run_selftest() -> int:
    sched = block_order(8)
    assert len(sched) == 8 and all(set(b) == set(LABELS) and b[0][0] == b[3][0] and b[1][0] == b[2][0] and b[0][0] != b[1][0] for b in sched)
    for pos in range(4):
        counts = {l: sum(1 for b in sched if b[pos] == l) for l in LABELS}
        assert all(v == 2 for v in counts.values()), f"Position {pos} counts: {counts}"
    def mk_procs(a2_val: float, busy_a1: int = 0) -> list[dict]:
        ps = []
        for b_idx, order in enumerate(sched):
            for pos, lbl in enumerate(order):
                val = a2_val if lbl == "A2" else (10.0 if lbl[0] == "A" else 11.0)
                busy = 19.0 if (lbl == "A1" and b_idx < busy_a1) else 13.0
                ps.append({"label": lbl, "block": b_idx, "pos": pos, "offset_s": 0.0, "sys_busy_pct": busy, "reps": [val, val], "chk": 42, "ticks_per_rep": 120, "workload_start": {"x": 1}, "workload_end": {"x": 2}, "rep_total_ms": [500.0], "peak_ws_bytes": 100})
        return ps
    r_ok = analyze_scenario("s1a", mk_procs(10.2), array("d", [10.0]), array("d", [11.0]))
    assert abs(r_ok["aa_A"] - 2.0) < 1e-9 and r_ok["aa_pass"] and evaluate_exit({"s1a": r_ok}) == 0
    r_fail = analyze_scenario("s1a", mk_procs(10.201), array("d", [10.0]), array("d", [11.0]))
    assert not r_fail["aa_pass"] and evaluate_exit({"s1a": r_fail}) == 3
    r_d2 = analyze_scenario("s1a", mk_procs(10.0, busy_a1=2), array("d", [10.0]), array("d", [11.0]))
    assert not r_d2["disturbed_fail"] and evaluate_exit({"s1a": r_d2}) == 0
    r_d3 = analyze_scenario("s1a", mk_procs(10.0, busy_a1=3), array("d", [10.0]), array("d", [11.0]))
    assert r_d3["disturbed_fail"] and evaluate_exit({"s1a": r_d3}) == 2
    print("SELFTEST PASS: schedule, A/A 2.0% boundary, disturbed > 2 (exit 2), A/A fail (exit 3).")
    return 0


def count_lines(path: Path) -> int:
    return sum(1 for _ in path.open("r", encoding="utf-8", errors="ignore"))


def collect_meta() -> dict:
    loc = {
        "rust_core": count_lines(RUST_DIR / "src" / "sim.rs") + count_lines(RUST_DIR / "src" / "kernels.rs"),
        "rust_ffi_shm": count_lines(RUST_DIR / "src" / "ffi.rs"),
        "rust_server_host": count_lines(RUST_DIR / "src" / "ab_server.rs") + count_lines(RUST_DIR / "src" / "mono_host.rs"),
        "cs_core": count_lines(EXP_DIR / "csharp" / "WhatIf.Core.Cs" / "CoreTypes.cs"),
        "cs_gen_shm": count_lines(EXP_DIR / "csharp" / "AbGen.Cs" / "Program.cs"),
        "cs_server": count_lines(EXP_DIR / "csharp" / "AbServer.Cs" / "Program.cs"),
        "cs_mono_client": count_lines(MONO_CLIENT_DIR / "Program.cs"),
        "runner": count_lines(EXP_DIR / "run_ab.py"),
    }
    sizes_kb = {p.name: round(p.stat().st_size / 1024.0, 1) for p in [AB_SERVER_RS, AB_CORE_DLL, MONO_HOST_EXE, AB_GEN_CS, AB_SERVER_CS, CORE_CS_DLL, MONO_CLIENT_EXE] if p.exists()}
    return {"loc": loc, "sizes_kb": sizes_kb}


def measure_build() -> dict:
    env = {**os.environ, "RUSTUP_HOME": r"D:\tools\rust\rustup", "CARGO_HOME": r"D:\tools\rust\cargo", "PATH": r"D:\tools\rust\cargo\bin;" + os.environ.get("PATH", "")}
    def timed(cmd: list[str], cwd: Path) -> float:
        t0 = time.perf_counter()
        r = subprocess.run(cmd, cwd=cwd, env=env, capture_output=True, text=True, encoding="utf-8", errors="replace")
        if r.returncode != 0:
            raise RuntimeError(f"Build failed: {' '.join(cmd)}\n{r.stderr}\n{r.stdout}")
        return round(time.perf_counter() - t0, 3)

    timed(["cargo", "clean"], RUST_DIR)
    rust_clean = timed(["cargo", "build", "--release"], RUST_DIR)
    os.utime(RUST_DIR / "src" / "sim.rs", None)
    rust_inc = timed(["cargo", "build", "--release"], RUST_DIR)
    cs_projs = [EXP_DIR / "csharp" / "AbGen.Cs" / "AbGen.Cs.csproj", EXP_DIR / "csharp" / "AbServer.Cs" / "AbServer.Cs.csproj"]
    for p in cs_projs: timed(["dotnet", "clean", str(p), "-c", "Release", "--nologo", "-v", "q"], ROOT)
    cs_clean = sum(timed(["dotnet", "build", str(p), "-c", "Release", "--nologo", "-v", "q"], ROOT) for p in cs_projs)
    shutil.copy2(AB_CORE_DLL, MONO_CLIENT_DIR / "bin" / "Release" / "ab_core.dll")
    shutil.copy2(CORE_CS_DLL, MONO_CLIENT_DIR / "bin" / "Release" / "WhatIf.Core.Cs.dll")
    mcs_cmd = [str(MCS_BAT), "-optimize+", f"-r:{MONO_NETSTD}", f"-r:{MONO_CLIENT_DIR / 'bin' / 'Release' / 'WhatIf.Core.Cs.dll'}", f"-out:{MONO_CLIENT_EXE}", str(MONO_CLIENT_DIR / "Program.cs")]
    cs_clean += timed(mcs_cmd, ROOT)
    os.utime(EXP_DIR / "csharp" / "WhatIf.Core.Cs" / "CoreTypes.cs", None)
    cs_inc = sum(timed(["dotnet", "build", str(p), "-c", "Release", "--nologo", "-v", "q"], ROOT) for p in cs_projs)
    shutil.copy2(CORE_CS_DLL, MONO_CLIENT_DIR / "bin" / "Release" / "WhatIf.Core.Cs.dll")
    return {"rust_clean_s": rust_clean, "rust_incremental_s": rust_inc, "cs_clean_s": round(cs_clean, 3), "cs_incremental_s": round(cs_inc + timed(mcs_cmd, ROOT), 3)}


def write_summary(out: dict) -> None:
    v = out.get("verdict")
    md = ["# WI-022: Souhrn běhu A/B testu (generováno runnerem)", "", f"**Verdikt:** `{v}`" if v else "**Verdikt:** NEPLATNÝ BĚH (A/A kontrola neprošla, exit 3).", "", f"- Trvání běhu: {out['elapsed_s']:.1f} s (limit 1800 s), vyloučený podíl: 0 %", "", "## A/A kontrola (prokládaná, práh ≤ 2,00 %) a rušené procesy (> 18 %)"]
    md += ["| Scénář | aa_A (%) | aa_B (%) | Šum (%) | Stav | Rušené (A1/A2/B1/B2) |", "| --- | ---: | ---: | ---: | --- | --- |"]
    for k in ("s1a", "s1b", "s2"):
        d = out[k]
        dc = "/".join(str(d["disturbed"][l]) for l in LABELS)
        md.append(f"| {k.upper()} | {d['aa_A']:.2f}% | {d['aa_B']:.2f}% | {d['aa_noise']:.2f}% | {'PASS' if d['aa_pass'] else 'FAIL'} | {dc} |")
    if v:
        md += ["", "## Hlavní výsledky (prokládané bloky)", "| Scénář | Rust med (ms) | Rust MAD | Rust tik P99 / P99.9 / max | C# med (ms) | C# MAD | C# tik P99 / P99.9 / max | r = Rust/C# | r_parovy (rozpětí) |", "| --- | ---: | ---: | --- | ---: | ---: | --- | ---: | --- |"]
        for k in ("s1a", "s1b", "s2"):
            d = out[k]
            a, b, ta, tb, rp = d["A"], d["B"], d["tick_stats_A"], d["tick_stats_B"], d["r_parovy_range"]
            md.append(f"| {k.upper()} | {a['median']:.4f} | {a['mad']:.4f} | {ta['p99']:.4f} / {ta['p999']:.4f} / {ta['max']:.4f} | {b['median']:.4f} | {b['mad']:.4f} | {tb['p99']:.4f} / {tb['p999']:.4f} / {tb['max']:.4f} | **{d['r']:.4f}** | {d['r_parovy']:.4f} ({rp[0]:.4f}–{rp[1]:.4f}) |")
        if isinstance(out.get("kernels"), dict):
            md += ["", "## Kernely (informativně)", "| Kernel | Rust med (ms) | C# med (ms) | r = Rust/C# |", "| --- | ---: | ---: | ---: |"]
            for k in ("k1", "k2", "k3", "k4", "k6"):
                ka, kb = out["kernels"][k]["A"]["median"], out["kernels"][k]["B"]["median"]
                md.append(f"| {k.upper()} | {ka:.4f} | {kb:.4f} | {ka/kb:.4f} |")
        else:
            md += ["", "## Kernely (informativně)", "- nezměřeno (zbývající čas < 240 s)."]
    (RESULTS_DIR / "summary.md").write_text("\n".join(md) + "\n", encoding="utf-8")


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--check-only", action="store_true")
    ap.add_argument("--smoke", action="store_true")
    ap.add_argument("--measure-build", action="store_true")
    ap.add_argument("--selftest", action="store_true")
    ap.add_argument("--warmup-ms", type=int, default=5000)
    ap.add_argument("--ticks-per-rep", type=int, default=120)
    ap.add_argument("--worlds-per-rep", type=int, default=2)
    ap.add_argument("--frames-per-rep", type=int, default=100000)
    ap.add_argument("--reps", type=int, default=2)
    ap.add_argument("--blocks", type=int, default=8)
    args = ap.parse_args()
    if args.selftest:
        return run_selftest()
    if args.measure_build:
        print(json.dumps(measure_build(), indent=2))
        return 0
    if not args.smoke and (args.blocks < 4 or args.blocks % 4 != 0):
        print(f"Invalid --blocks={args.blocks}: must be a positive multiple of 4.")
        return 1
    pin_self()
    t_start = time.monotonic()

    chk_a, _ = run_child([str(AB_SERVER_RS), str(AB_GEN_CS), "WhatIfAbShmChk", "checksum"])
    chk_b, _ = run_child([str(AB_SERVER_CS), "checksum"])
    chk_s2, _ = run_child([str(MONO_HOST_EXE), str(MONO_DLL), str(MONO_DIR), str(MONO_CLIENT_EXE), "checksum"])
    if chk_a != chk_b or chk_s2["s2_rust"] != chk_s2["s2_cs"]:
        print("CHECKSUM MISMATCH:", chk_a, chk_b, chk_s2)
        return 1
    print("Checksums MATCH bit-for-bit:", chk_a, chk_s2)

    if args.smoke:
        for mode in ("s1a", "s1b", "s2"):
            res, _ = interleaved(mode, 1, 1000, args.ticks_per_rep, args.worlds_per_rep, args.frames_per_rep, 2, t_start)
            extra = f"wl_start={res['workload_start']} wl_end={res['workload_end']}" if mode != "s2" else f"peak_ws_A={res['peak_ws_bytes']['A']} peak_ws_B={res['peak_ws_bytes']['B']}"
            print(f"SMOKE {mode}: A_med={res['A']['median']:.4f}ms B_med={res['B']['median']:.4f}ms {extra}")
        ka, _ = run_child([str(AB_SERVER_RS), str(AB_GEN_CS), "WhatIfAbShmSmkK", "kernels", "500", "250", "2"])
        kb, _ = run_child([str(AB_SERVER_CS), "kernels", "500", "250", "2"])
        print("SMOKE kernels K1(ms): A=", ka["k1"]["ms"], "B=", kb["k1"]["ms"])
        return 0

    issues = check_preflight()
    if issues:
        print("Preflight issues:\n" + "\n".join(f" - {i}" for i in issues))
        return 0 if args.check_only else 2
    if args.check_only:
        print("Preflight CLEAN.")
        return 0

    i1 = get_system_times(); time.sleep(20)
    idle_busy = sys_busy_pct(i1, get_system_times())
    if idle_busy > 5.0:
        print(f"System busy {idle_busy:.2f}% > 5.0% during 20s idle check. Top 5:\n" + "\n".join(f" - {p}" for p in top5_busy_processes()))
        return 2

    ph_t0, ph_log, ph_step = time.monotonic(), [], 0
    while time.monotonic() - ph_t0 < 180.0:
        arm = "A" if ph_step % 2 == 0 else "B"
        d, b = run_arm_s1(arm, "s1a", 500, 120, 2, 1, f"ph{ph_step}")
        ph_log.append({"arm": arm, "med_ms": statistics.median(d["ms_per_tick"]), "sys_busy_pct": b}); ph_step += 1

    t_meas, scenarios, raw_procs = time.monotonic(), {}, {}
    for mode in ("s1a", "s1b", "s2"):
        try:
            res, procs = interleaved(mode, args.blocks, args.warmup_ms, args.ticks_per_rep, args.worlds_per_rep, args.frames_per_rep, args.reps, t_meas)
        except ValueError as e:
            print(f"CONSISTENCY ERROR: {e}"); return 1
        scenarios[mode], raw_procs[mode] = res, procs
        (TMP_DIR / "ab_partial.json").write_text(json.dumps({"idle_busy_pct": idle_busy, "preheat": ph_log, "scenarios": scenarios, "raw_procs": raw_procs}), encoding="utf-8")
        if res["disturbed_fail"]:
            print(f"Too many disturbed processes (>2 per label, >18% busy) in {mode}: {res['disturbed']}. Top 5:\n" + "\n".join(f" - {p}" for p in top5_busy_processes()))
            return 2

    out = {"checksums": {"server_a": chk_a, "server_b": chk_b, "s2": chk_s2}, "idle_busy_pct": round(idle_busy, 2), "preheat": ph_log, "blocks": args.blocks, "aa_valid": evaluate_exit(scenarios) == 0, "excluded_fraction": 0.0, "ticks_per_rep": args.ticks_per_rep, "worlds_per_rep": args.worlds_per_rep, "frames_per_rep": args.frames_per_rep, "reps_per_proc": args.reps, "raw_procs": raw_procs, "meta": collect_meta(), **scenarios}
    if not out["aa_valid"]:
        out.update({"elapsed_s": round(time.monotonic() - t_start, 2), "verdict": None})
        (RESULTS_DIR / "ab_results.json").write_text(json.dumps(out, indent=2), encoding="utf-8")
        write_summary(out); print("A/A FAILED (>2%); exiting 3."); return 3

    s1a, s1b, s2 = scenarios["s1a"], scenarios["s1b"], scenarios["s2"]
    r_s1a, r_s1b, r_s2, d_s2 = s1a["r"], s1b["r"], s2["r"], s2["diff_ms"]
    reasons = []
    if r_s1b > 1.05 and abs(r_s1b - 1.0) * 100.0 > s1b["aa_noise"]: reasons.append(f"S1b r={r_s1b:.4f} > 1.05")
    if r_s1a > 1.20 and abs(r_s1a - 1.0) * 100.0 > s1a["aa_noise"]: reasons.append(f"S1a r={r_s1a:.4f} > 1.20")
    if r_s2 > 1.10 and d_s2 > 0.1 and abs(r_s2 - 1.0) * 100.0 > s2["aa_noise"]: reasons.append(f"S2 r={r_s2:.4f} > 1.10 a rozdíl {d_s2:.4f} ms > 0.1 ms")
    verdict = f"pravidlo: režie ANO, kvůli {', '.join(reasons)}." if reasons else f"pravidlo: režie NE, kvůli S1b r={r_s1b:.4f} <= 1.05, S1a r={r_s1a:.4f} <= 1.20, S2 r={r_s2:.4f} (rozdíl {d_s2:.4f} ms)."

    if 1800.0 - (time.monotonic() - t_start) >= 240.0:
        ka, bka = run_child([str(AB_SERVER_RS), str(AB_GEN_CS), "WhatIfAbShmK", "kernels", str(args.warmup_ms), "550", "15"])
        kb, bkb = run_child([str(AB_SERVER_CS), "kernels", str(args.warmup_ms), "550", "15"])
        kernels, k_busy = {k: {"A": stats(ka[k]["ms"]), "B": stats(kb[k]["ms"])} for k in ("k1", "k2", "k3", "k4", "k6")}, {"A": bka, "B": bkb}
    else:
        kernels, k_busy = "nezměřeno", None

    out.update({"kernels": kernels, "kernels_sys_busy_pct": k_busy, "verdict": verdict, "elapsed_s": round(time.monotonic() - t_start, 2)})
    (RESULTS_DIR / "ab_results.json").write_text(json.dumps(out, indent=2), encoding="utf-8")
    write_summary(out); print(verdict); return 0


if __name__ == "__main__":
    raise SystemExit(main())
