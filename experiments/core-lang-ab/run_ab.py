import argparse, ctypes, json, math, os, shutil, statistics, struct, subprocess, sys, time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
EXP_DIR = Path(__file__).resolve().parent
RESULTS_DIR = EXP_DIR / "results"
TMP_DIR = ROOT / "artifacts" / "tmp"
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
    for lock in ("nightracer-slot.lock", "nightracer-measure.lock"):
        p = Path(r"D:\workspace\race_game\.git") / lock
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


def aa_block(warmup_ms: int, ticks: int, frames: int, reps: int, worlds: int) -> tuple[dict, bool]:
    res = {}
    for name, fn in [("s1a", lambda t: run_arm_s1("B", "s1a", warmup_ms, ticks, reps, worlds, f"aa1a_{t}")), ("s1b", lambda t: run_arm_s1("B", "s1b", warmup_ms, ticks, reps, worlds, f"aa1b_{t}")), ("s2", lambda t: run_arm_s2("B", warmup_ms, frames, reps, f"aa2_{t}"))]:
        o1, o2 = fn("1"), fn("2")
        d1, b1, d2, b2 = o1[0], o1[1], o2[0], o2[1]
        r1, r2 = d1["batch_ms" if name == "s2" else "ms_per_tick"], d2["batch_ms" if name == "s2" else "ms_per_tick"]
        m1, m2 = statistics.median(r1), statistics.median(r2)
        diff_pct = abs(m1 - m2) / max(min(m1, m2), 1e-12) * 100.0
        res[name] = {"m1": m1, "m2": m2, "diff_pct": diff_pct, "pass": diff_pct <= 2.0, "raw_1": r1, "raw_2": r2, "sys_busy_pct": [b1, b2], "chk": [d1["chk"], d2["chk"]]}
    return res, all(v["pass"] for v in res.values())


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
    md = ["# WI-022: Souhrn běhu A/B testu (generováno runnerem)", "", f"**Verdikt:** `{out['verdict']}`" if out.get("verdict") else "**Verdikt:** NEPLATNÝ BĚH (A/A kontrola neprošla ani po 3 pokusech).", "", f"- Trvání běhu: {out['elapsed_s']:.1f} s (limit 1800 s), vyloučený podíl: 0 %", "", "## A/A pokusy"]
    for idx, att in enumerate(out["aa_attempts"], 1):
        md += [f"### Pokus {idx} ({'PASS' if att['pass'] else 'FAIL'})", "| Scénář | M1 (ms) | M2 (ms) | Rozdíl % | Stav |", "| --- | ---: | ---: | ---: | --- |"]
        for k in ("s1a", "s1b", "s2"):
            d = att["scenarios"][k]
            md.append(f"| {k.upper()} | {d['m1']:.4f} | {d['m2']:.4f} | {d['diff_pct']:.2f}% | {'PASS' if d['pass'] else 'FAIL'} |")
    if out.get("verdict"):
        md += ["", "## Hlavní výsledky (A-B-B-A)", "| Scénář | Rust med (ms) | Rust MAD | Rust tik P99 / P99.9 / max | C# med (ms) | C# MAD | C# tik P99 / P99.9 / max | r = Rust/C# |", "| --- | ---: | ---: | --- | ---: | ---: | --- | ---: |"]
        for label, key in [("S1a", "s1a"), ("S1b", "s1b"), ("S2", "s2")]:
            d = out[key]
            a, b, ta, tb = d["A"], d["B"], d["tick_stats_A"], d["tick_stats_B"]
            md.append(f"| {label} | {a['median']:.4f} | {a['mad']:.4f} | {ta['p99']:.4f} / {ta['p999']:.4f} / {ta['max']:.4f} | {b['median']:.4f} | {b['mad']:.4f} | {tb['p99']:.4f} / {tb['p999']:.4f} / {tb['max']:.4f} | **{d['r']:.4f}** |")
        md += ["", "## Kernely (informativně)", "| Kernel | Rust med (ms) | C# med (ms) | r = Rust/C# |", "| --- | ---: | ---: | ---: |"]
        for k in ("k1", "k2", "k3", "k4", "k6"):
            ka, kb = out["kernels"][k]["A"]["median"], out["kernels"][k]["B"]["median"]
            md.append(f"| {k.upper()} | {ka:.4f} | {kb:.4f} | {ka/kb:.4f} |")
    (RESULTS_DIR / "summary.md").write_text("\n".join(md) + "\n", encoding="utf-8")


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--check-only", action="store_true")
    ap.add_argument("--smoke", action="store_true")
    ap.add_argument("--measure-build", action="store_true")
    ap.add_argument("--warmup-ms", type=int, default=5000)
    ap.add_argument("--ticks-per-rep", type=int, default=120)
    ap.add_argument("--worlds-per-rep", type=int, default=2)
    ap.add_argument("--frames-per-rep", type=int, default=100000)
    ap.add_argument("--reps", type=int, default=15)
    args = ap.parse_args()
    if args.measure_build:
        print(json.dumps(measure_build(), indent=2))
        return 0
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
        for mode in ("s1a", "s1b"):
            da, _ = run_arm_s1("A", mode, 1000, args.ticks_per_rep, 2, args.worlds_per_rep, f"smk_{mode}")
            db, _ = run_arm_s1("B", mode, 1000, args.ticks_per_rep, 2, args.worlds_per_rep, f"smk_{mode}")
            if da["chk"] != db["chk"] or da["workload_start"] != db["workload_start"] or da["workload_end"] != db["workload_end"]:
                print("SMOKE MISMATCH:", mode, da["chk"], db["chk"], da["workload_start"], db["workload_start"], da["workload_end"], db["workload_end"])
                return 1
            print(f"SMOKE {mode}: A_med={statistics.median(da['ms_per_tick']):.4f}ms B_med={statistics.median(db['ms_per_tick']):.4f}ms wl_start={da['workload_start']} wl_end={da['workload_end']}")
        s2a, _, _ = run_arm_s2("A", 1000, args.frames_per_rep, 2, "smka")
        s2b, _, _ = run_arm_s2("B", 1000, args.frames_per_rep, 2, "smkb")
        if s2a["chk"] != s2b["chk"]:
            print("SMOKE S2 MISMATCH:", s2a["chk"], s2b["chk"])
            return 1
        print(f"SMOKE s2: A_med={statistics.median(s2a['batch_ms']):.4f}ms B_med={statistics.median(s2b['batch_ms']):.4f}ms peak_ws_A={s2a['peak_ws_bytes']} peak_ws_B={s2b['peak_ws_bytes']}")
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
    while time.monotonic() - ph_t0 < 60.0:
        arm = "A" if ph_step % 2 == 0 else "B"
        d, b = run_arm_s1(arm, "s1a", 500, 120, 2, 1, f"ph{ph_step}")
        ph_log.append({"arm": arm, "med_ms": statistics.median(d["ms_per_tick"]), "sys_busy_pct": b}); ph_step += 1

    aa_attempts, aa_pass = [], False
    for attempt in range(1, 4):
        scen, ok = aa_block(args.warmup_ms, args.ticks_per_rep, args.frames_per_rep, args.reps, args.worlds_per_rep)
        aa_attempts.append({"attempt": attempt, "pass": ok, "scenarios": scen})
        if ok: aa_pass = True; break
        if attempt < 3: time.sleep(120)

    out = {"checksums": {"server_a": chk_a, "server_b": chk_b, "s2": chk_s2}, "idle_busy_pct": round(idle_busy, 2), "preheat": ph_log, "aa_attempts": aa_attempts, "aa_valid": aa_pass, "excluded_fraction": 0.0, "ticks_per_rep": args.ticks_per_rep, "worlds_per_rep": args.worlds_per_rep, "frames_per_rep": args.frames_per_rep, "meta": collect_meta()}
    if not aa_pass:
        out.update({"elapsed_s": round(time.monotonic() - t_start, 2), "verdict": None})
        (RESULTS_DIR / "ab_results.json").write_text(json.dumps(out, indent=2), encoding="utf-8")
        write_summary(out); print("A/A FAILED after 3 attempts; exiting 3."); return 3

    def abba_s1(mode: str) -> dict:
        (a1, ba1), (b1, bb1), (b2, bb2), (a2, ba2) = [run_arm_s1(arm, mode, args.warmup_ms, args.ticks_per_rep, args.reps, args.worlds_per_rep, f"{mode}_{i}") for i, arm in enumerate(["A", "B", "B", "A"])]
        for d in (b1, b2, a2):
            if d["chk"] != a1["chk"] or d["ticks_per_rep"] != a1["ticks_per_rep"] or d["workload_start"] != a1["workload_start"] or d["workload_end"] != a1["workload_end"]:
                raise RuntimeError(f"Mismatch in {mode} A-B-B-A")
        sa, sb = stats(a1["ms_per_tick"] + a2["ms_per_tick"]), stats(b1["ms_per_tick"] + b2["ms_per_tick"])
        return {"A": sa, "B": sb, "r": sa["median"] / sb["median"], "chk": a1["chk"], "tick_stats_A": tick_stats(a1["tick_ms"] + a2["tick_ms"]), "tick_stats_B": tick_stats(b1["tick_ms"] + b2["tick_ms"]), "workload_start": a1["workload_start"], "workload_end": a1["workload_end"], "drift_a_ms": abs(statistics.median(a1["ms_per_tick"]) - statistics.median(a2["ms_per_tick"])), "drift_b_ms": abs(statistics.median(b1["ms_per_tick"]) - statistics.median(b2["ms_per_tick"])), "peak_ws_bytes": {"A": max(a1["peak_ws_bytes"], a2["peak_ws_bytes"]), "B": max(b1["peak_ws_bytes"], b2["peak_ws_bytes"])}, "sys_busy_pct": {"A1": ba1, "B1": bb1, "B2": bb2, "A2": ba2}, "rep_total_ms_min": min(a1["rep_total_ms"] + a2["rep_total_ms"] + b1["rep_total_ms"] + b2["rep_total_ms"])}

    s1a, s1b = abba_s1("s1a"), abba_s1("s1b")
    (s2a1, bs2a1, fa1), (s2b1, bs2b1, fb1), (s2b2, bs2b2, fb2), (s2a2, bs2a2, fa2) = [run_arm_s2(arm, args.warmup_ms, args.frames_per_rep, args.reps, f"{arm}_{i}") for i, arm in enumerate(["A", "B", "B", "A"])]
    if len({s2a1["chk"], s2b1["chk"], s2b2["chk"], s2a2["chk"]}) != 1: raise RuntimeError("S2 checksum mismatch")
    s2a, s2b = stats(s2a1["batch_ms"] + s2a2["batch_ms"]), stats(s2b1["batch_ms"] + s2b2["batch_ms"])
    r_s1a, r_s1b, r_s2, d_s2 = s1a["r"], s1b["r"], s2a["median"] / s2b["median"], s2a["median"] - s2b["median"]
    s2 = {"A": s2a, "B": s2b, "r": r_s2, "diff_ms": d_s2, "chk": s2a1["chk"], "tick_stats_A": tick_stats(fa1 + fa2), "tick_stats_B": tick_stats(fb1 + fb2), "drift_a_ms": abs(statistics.median(s2a1["batch_ms"]) - statistics.median(s2a2["batch_ms"])), "drift_b_ms": abs(statistics.median(s2b1["batch_ms"]) - statistics.median(s2b2["batch_ms"])), "per_entity_A": stats(s2a1["per_entity_ms"] + s2a2["per_entity_ms"]), "per_entity_B": stats(s2b1["per_entity_ms"] + s2b2["per_entity_ms"]), "peak_ws_bytes": {"A": max(s2a1["peak_ws_bytes"], s2a2["peak_ws_bytes"]), "B": max(s2b1["peak_ws_bytes"], s2b2["peak_ws_bytes"])}, "sys_busy_pct": {"A1": bs2a1, "B1": bs2b1, "B2": bs2b2, "A2": bs2a2}}

    ka, bka = run_child([str(AB_SERVER_RS), str(AB_GEN_CS), "WhatIfAbShmK", "kernels", str(args.warmup_ms), "550", str(args.reps)])
    kb, bkb = run_child([str(AB_SERVER_CS), "kernels", str(args.warmup_ms), "550", str(args.reps)])
    kernels = {k: {"A": stats(ka[k]["ms"]), "B": stats(kb[k]["ms"])} for k in ("k1", "k2", "k3", "k4", "k6")}

    aa_last, reasons = aa_attempts[-1]["scenarios"], []
    if r_s1b > 1.05 and abs(r_s1b - 1.0) * 100.0 > aa_last["s1b"]["diff_pct"]: reasons.append(f"S1b r={r_s1b:.4f} > 1.05")
    if r_s1a > 1.20 and abs(r_s1a - 1.0) * 100.0 > aa_last["s1a"]["diff_pct"]: reasons.append(f"S1a r={r_s1a:.4f} > 1.20")
    if r_s2 > 1.10 and d_s2 > 0.1 and abs(r_s2 - 1.0) * 100.0 > aa_last["s2"]["diff_pct"]: reasons.append(f"S2 r={r_s2:.4f} > 1.10 a rozdíl {d_s2:.4f} ms > 0.1 ms")
    verdict = f"pravidlo: režie ANO, kvůli {', '.join(reasons)}." if reasons else f"pravidlo: režie NE, kvůli S1b r={r_s1b:.4f} <= 1.05, S1a r={r_s1a:.4f} <= 1.20, S2 r={r_s2:.4f} (rozdíl {d_s2:.4f} ms)."

    out.update({"s1a": s1a, "s1b": s1b, "s2": s2, "kernels": kernels, "kernels_sys_busy_pct": {"A": bka, "B": bkb}, "verdict": verdict, "elapsed_s": round(time.monotonic() - t_start, 2)})
    (RESULTS_DIR / "ab_results.json").write_text(json.dumps(out, indent=2), encoding="utf-8")
    write_summary(out); print(verdict); return 0


if __name__ == "__main__":
    raise SystemExit(main())
