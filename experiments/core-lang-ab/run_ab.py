import argparse
import ctypes
import json
import math
import os
import statistics
import subprocess
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
EXP_DIR = Path(__file__).resolve().parent
RESULTS_DIR = EXP_DIR / "results"
RESULTS_DIR.mkdir(parents=True, exist_ok=True)

RUST_BIN = EXP_DIR / "rust" / "target" / "release"
CS_BIN = ROOT / "artifacts" / "bin"
MONO_DIR = Path(r"D:\Program Files\Unity\Hub\Editor\6000.3.26f1\Editor\Data\MonoBleedingEdge")
MONO_DLL = MONO_DIR / "EmbedRuntime" / "mono-2.0-bdwgc.dll"
MONO_CLIENT_EXE = EXP_DIR / "csharp" / "AbMonoClient" / "bin" / "Release" / "AbMonoClient.exe"

AB_SERVER_RS = RUST_BIN / "ab_server.exe"
AB_CORE_DLL = RUST_BIN / "ab_core.dll"
MONO_HOST_EXE = RUST_BIN / "mono_host.exe"
AB_GEN_CS = CS_BIN / "AbGen.Cs" / "release" / "AbGen.Cs.exe"
AB_SERVER_CS = CS_BIN / "AbServer.Cs" / "release" / "AbServer.Cs.exe"
CORE_CS_DLL = CS_BIN / "WhatIf.Core.Cs" / "release" / "WhatIf.Core.Cs.dll"

HIGH_PRIORITY_CLASS = 0x00000080


class SYSTEM_POWER_STATUS(ctypes.Structure):
    _fields_ = [
        ("ACLineStatus", ctypes.c_byte),
        ("BatteryFlag", ctypes.c_byte),
        ("BatteryLifePercent", ctypes.c_byte),
        ("SystemStatusFlag", ctypes.c_byte),
        ("BatteryLifeTime", ctypes.c_ulong),
        ("BatteryFullLifeTime", ctypes.c_ulong),
    ]


def check_preflight() -> list[str]:
    issues = []
    # Check AC power
    sps = SYSTEM_POWER_STATUS()
    if ctypes.windll.kernel32.GetSystemPowerStatus(ctypes.byref(sps)):
        if sps.ACLineStatus != 1:
            issues.append(f"Not on AC power (ACLineStatus={sps.ACLineStatus})")

    # Check race_game locks
    for lock in ("nightracer-slot.lock", "nightracer-measure.lock"):
        p = Path(r"D:\workspace\race_game\.git") / lock
        if p.exists():
            issues.append(f"Lock present: {p}")

    # Check WI-017 in pool
    r = subprocess.run(
        [sys.executable, "-X", "utf8", str(ROOT / "agent_pool" / "scripts" / "pool.py"), "status"],
        cwd=ROOT,
        capture_output=True,
        text=True,
    )
    for line in r.stdout.splitlines():
        if line.startswith("WI-017 ") and " in_progress " in line:
            issues.append(f"WI-017 still in_progress: {line}")

    # Check Unity / NightRacer processes
    tl = subprocess.run(["tasklist", "/FO", "CSV", "/NH"], capture_output=True, text=True)
    for line in tl.stdout.splitlines():
        low = line.lower()
        if "unity.exe" in low or "nightracer" in low:
            issues.append(f"Forbidden process running: {line}")
    return issues


def run_pinned(cmd: list[str], cwd: Path | None = None) -> tuple[str, int]:
    proc = subprocess.Popen(
        cmd,
        cwd=cwd or ROOT,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        text=True,
        creationflags=HIGH_PRIORITY_CLASS,
    )
    # Pin to P-core 0 (affinity mask 0x1)
    try:
        handle = ctypes.windll.kernel32.OpenProcess(0x0200, False, proc.pid)
        if handle:
            ctypes.windll.kernel32.SetProcessAffinityMask(handle, 0x1)
            ctypes.windll.kernel32.CloseHandle(handle)
    except Exception:
        pass
    out, err = proc.communicate()
    if proc.returncode != 0:
        raise RuntimeError(f"Command failed ({proc.returncode}): {' '.join(cmd)}\n{err}\n{out}")
    return out.lstrip("\ufeff").strip().splitlines()[-1].lstrip("\ufeff"), proc.returncode


def stats(xs: list[float]) -> dict:
    s = sorted(xs)
    med = statistics.median(s)
    mad = statistics.median([abs(x - med) for x in s])
    p99_idx = min(len(s) - 1, int(math.ceil(0.99 * len(s))) - 1)
    return {
        "n": len(s),
        "median": med,
        "mad": mad,
        "p99": s[p99_idx],
        "max": s[-1],
        "min": s[0],
        "raw": xs,
    }


def run_arm_s1(arm: str, mode: str, warmup_ms: int, rep_ms: int, reps: int, tag: str) -> dict:
    if arm == "A":
        cmd = [str(AB_SERVER_RS), str(AB_GEN_CS), f"WhatIfAbShm_{tag}", mode, str(warmup_ms), str(rep_ms), str(reps)]
    else:
        cmd = [str(AB_SERVER_CS), mode, str(warmup_ms), str(rep_ms), str(reps)]
    line, _ = run_pinned(cmd)
    return json.loads(line)


def run_arm_s2(arm: str, warmup_ms: int, rep_ms: int, reps: int) -> dict:
    arg = "rust" if arm == "A" else "cs"
    cmd = [str(MONO_HOST_EXE), str(MONO_DLL), str(MONO_DIR), str(MONO_CLIENT_EXE), arg, str(warmup_ms), str(rep_ms), str(reps)]
    line, _ = run_pinned(cmd)
    return json.loads(line)


def aa_check(label: str, fn) -> dict:
    r1 = fn()
    r2 = fn()
    m1 = statistics.median(r1)
    m2 = statistics.median(r2)
    diff_pct = abs(m1 - m2) / max(min(m1, m2), 1e-12) * 100.0
    return {"label": label, "m1": m1, "m2": m2, "diff_pct": diff_pct, "pass": diff_pct <= 2.0}


def count_lines(path: Path) -> int:
    return sum(1 for _ in path.open("r", encoding="utf-8", errors="ignore"))


def collect_meta() -> dict:
    loc = {
        "rust_core": count_lines(EXP_DIR / "rust" / "src" / "sim.rs") + count_lines(EXP_DIR / "rust" / "src" / "kernels.rs"),
        "rust_ffi_shm": count_lines(EXP_DIR / "rust" / "src" / "ffi.rs"),
        "rust_server_host": count_lines(EXP_DIR / "rust" / "src" / "ab_server.rs") + count_lines(EXP_DIR / "rust" / "src" / "mono_host.rs"),
        "cs_core": count_lines(EXP_DIR / "csharp" / "WhatIf.Core.Cs" / "CoreTypes.cs"),
        "cs_gen_shm": count_lines(EXP_DIR / "csharp" / "AbGen.Cs" / "Program.cs"),
        "cs_server": count_lines(EXP_DIR / "csharp" / "AbServer.Cs" / "Program.cs"),
        "cs_mono_client": count_lines(EXP_DIR / "csharp" / "AbMonoClient" / "Program.cs"),
    }
    sizes_kb = {
        p.name: round(p.stat().st_size / 1024.0, 1)
        for p in [AB_SERVER_RS, AB_CORE_DLL, MONO_HOST_EXE, AB_GEN_CS, AB_SERVER_CS, CORE_CS_DLL, MONO_CLIENT_EXE]
        if p.exists()
    }
    return {"loc": loc, "sizes_kb": sizes_kb}


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--check-only", action="store_true")
    ap.add_argument("--warmup-ms", type=int, default=5000)
    ap.add_argument("--rep-ms", type=int, default=550)
    ap.add_argument("--reps", type=int, default=15)
    args = ap.parse_args()

    # Checksums
    chk_a = json.loads(run_pinned([str(AB_SERVER_RS), str(AB_GEN_CS), "WhatIfAbShmChk", "checksum"])[0])
    chk_b = json.loads(run_pinned([str(AB_SERVER_CS), "checksum"])[0])
    chk_s2 = json.loads(run_pinned([str(MONO_HOST_EXE), str(MONO_DLL), str(MONO_DIR), str(MONO_CLIENT_EXE), "checksum"])[0])
    if chk_a != chk_b or chk_s2["s2_rust"] != chk_s2["s2_cs"]:
        print("CHECKSUM MISMATCH:", chk_a, chk_b, chk_s2)
        return 1
    print("Checksums MATCH bit-for-bit:", chk_a, chk_s2)

    issues = check_preflight()
    if issues:
        print("Preflight issues:")
        for i in issues:
            print(" -", i)
        if args.check_only:
            return 0
        return 2
    if args.check_only:
        print("Preflight CLEAN.")
        return 0

    meta = collect_meta()

    # A/A control
    aa_s1a = aa_check("S1a", lambda: run_arm_s1("B", "s1a", args.warmup_ms, args.rep_ms, args.reps, "aa1a")["ms_per_tick"])
    aa_s1b = aa_check("S1b", lambda: run_arm_s1("B", "s1b", args.warmup_ms, args.rep_ms, args.reps, "aa1b")["ms_per_tick"])
    aa_s2 = aa_check("S2", lambda: run_arm_s2("B", args.warmup_ms, args.rep_ms, args.reps)["batch_ms"])
    print("A/A results:", aa_s1a, aa_s1b, aa_s2)

    # A-B-B-A for S1a, S1b, S2
    def abba(fn_a, fn_b):
        a1 = fn_a()
        b1 = fn_b()
        b2 = fn_b()
        a2 = fn_a()
        return stats(a1 + a2), stats(b1 + b2)

    s1a_a, s1a_b = abba(
        lambda: run_arm_s1("A", "s1a", args.warmup_ms, args.rep_ms, args.reps, "s1a1")["ms_per_tick"],
        lambda: run_arm_s1("B", "s1a", args.warmup_ms, args.rep_ms, args.reps, "s1a2")["ms_per_tick"],
    )
    s1b_a, s1b_b = abba(
        lambda: run_arm_s1("A", "s1b", args.warmup_ms, args.rep_ms, args.reps, "s1b1")["ms_per_tick"],
        lambda: run_arm_s1("B", "s1b", args.warmup_ms, args.rep_ms, args.reps, "s1b2")["ms_per_tick"],
    )

    s2_a_raw1 = run_arm_s2("A", args.warmup_ms, args.rep_ms, args.reps)
    s2_b_raw1 = run_arm_s2("B", args.warmup_ms, args.rep_ms, args.reps)
    s2_b_raw2 = run_arm_s2("B", args.warmup_ms, args.rep_ms, args.reps)
    s2_a_raw2 = run_arm_s2("A", args.warmup_ms, args.rep_ms, args.reps)
    s2_a = stats(s2_a_raw1["batch_ms"] + s2_a_raw2["batch_ms"])
    s2_b = stats(s2_b_raw1["batch_ms"] + s2_b_raw2["batch_ms"])
    s2_one_a = stats(s2_a_raw1["per_entity_ms"] + s2_a_raw2["per_entity_ms"])
    s2_one_b = stats(s2_b_raw1["per_entity_ms"] + s2_b_raw2["per_entity_ms"])

    # Kernels
    k_a = json.loads(run_pinned([str(AB_SERVER_RS), str(AB_GEN_CS), "WhatIfAbShmK", "kernels", str(args.warmup_ms), str(args.rep_ms), str(args.reps)])[0])
    k_b = json.loads(run_pinned([str(AB_SERVER_CS), "kernels", str(args.warmup_ms), str(args.rep_ms), str(args.reps)])[0])
    kernels = {k: {"A": stats(k_a[k]["ms"]), "B": stats(k_b[k]["ms"])} for k in ("k1", "k2", "k3", "k4", "k6")}

    # Decision rule
    r_s1a = s1a_a["median"] / s1a_b["median"]
    r_s1b = s1b_a["median"] / s1b_b["median"]
    r_s2 = s2_a["median"] / s2_b["median"]
    d_s2 = s2_a["median"] - s2_b["median"]

    reasons = []
    if r_s1b > 1.05 and abs(r_s1b - 1.0) * 100.0 > aa_s1b["diff_pct"]:
        reasons.append(f"S1b r={r_s1b:.4f} > 1.05")
    if r_s1a > 1.20 and abs(r_s1a - 1.0) * 100.0 > aa_s1a["diff_pct"]:
        reasons.append(f"S1a r={r_s1a:.4f} > 1.20")
    if r_s2 > 1.10 and d_s2 > 0.1 and abs(r_s2 - 1.0) * 100.0 > aa_s2["diff_pct"]:
        reasons.append(f"S2 r={r_s2:.4f} > 1.10 a rozdíl {d_s2:.4f} ms > 0.1 ms")

    verdict = (
        f"pravidlo: režie ANO, kvůli {', '.join(reasons)}."
        if reasons
        else f"pravidlo: režie NE, kvůli S1b r={r_s1b:.4f} <= 1.05, S1a r={r_s1a:.4f} <= 1.20, S2 r={r_s2:.4f} (rozdíl {d_s2:.4f} ms)."
    )

    out = {
        "checksums": {"server_a": chk_a, "server_b": chk_b, "s2": chk_s2},
        "aa": {"s1a": aa_s1a, "s1b": aa_s1b, "s2": aa_s2},
        "s1a": {"A": s1a_a, "B": s1a_b, "r": r_s1a},
        "s1b": {"A": s1b_a, "B": s1b_b, "r": r_s1b},
        "s2": {"A": s2_a, "B": s2_b, "r": r_s2, "diff_ms": d_s2, "per_entity_A": s2_one_a, "per_entity_B": s2_one_b},
        "kernels": kernels,
        "meta": meta,
        "verdict": verdict,
    }
    (RESULTS_DIR / "ab_results.json").write_text(json.dumps(out, indent=2), encoding="utf-8")

    md = [
        "# WI-022: A/B test jádra — Rust vs C#",
        "",
        f"**Verdikt:** `{verdict}`",
        "",
        "## A/A kontrola",
        "| Scénář | M1 (ms) | M2 (ms) | Rozdíl % | Stav |",
        "| --- | ---: | ---: | ---: | --- |",
        f"| S1a | {aa_s1a['m1']:.4f} | {aa_s1a['m2']:.4f} | {aa_s1a['diff_pct']:.2f}% | {'PASS' if aa_s1a['pass'] else 'FAIL'} |",
        f"| S1b | {aa_s1b['m1']:.4f} | {aa_s1b['m2']:.4f} | {aa_s1b['diff_pct']:.2f}% | {'PASS' if aa_s1b['pass'] else 'FAIL'} |",
        f"| S2  | {aa_s2['m1']:.4f} | {aa_s2['m2']:.4f} | {aa_s2['diff_pct']:.2f}% | {'PASS' if aa_s2['pass'] else 'FAIL'} |",
        "",
        "## Hlavní výsledky (A-B-B-A, 30 opakování na rameno)",
        "| Scénář | Rust med (ms) | Rust MAD | Rust P99 | Rust max | C# med (ms) | C# MAD | C# P99 | C# max | r = Rust/C# |",
        "| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |",
    ]
    for name, d in [("S1a (sektor každý tik)", out["s1a"]), ("S1b (sektor 1/60 tiků)", out["s1b"]), ("S2 (Unity Mono batch)", out["s2"])]:
        a, b = d["A"], d["B"]
        md.append(f"| {name} | {a['median']:.4f} | {a['mad']:.4f} | {a['p99']:.4f} | {a['max']:.4f} | {b['median']:.4f} | {b['mad']:.4f} | {b['p99']:.4f} | {b['max']:.4f} | **{d['r']:.4f}** |")
    md += [
        "",
        f"Informativně S2 jednotlivá volání (4096x): Rust med = {s2_one_a['median']:.4f} ms, C# med = {s2_one_b['median']:.4f} ms (r = {s2_one_a['median']/s2_one_b['median']:.4f}).",
        "",
        "## Kernely (informativně)",
        "| Kernel | Rust med (ms) | C# med (ms) | r = Rust/C# |",
        "| --- | ---: | ---: | ---: |",
    ]
    for k in ("k1", "k2", "k3", "k4", "k6"):
        ka, kb = kernels[k]["A"]["median"], kernels[k]["B"]["median"]
        md.append(f"| {k.upper()} | {ka:.4f} | {kb:.4f} | {ka/kb:.4f} |")

    (EXP_DIR / "RESULTS.md").write_text("\n".join(md) + "\n", encoding="utf-8")
    print(verdict)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
