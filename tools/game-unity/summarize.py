"""Aggregate one Unity benchmark run (adapted from tools/benchmark-godot/summarize.py) into a protocol-1.2 run_summary row (nearest-rank percentiles, hitch >50 ms)."""
import argparse, csv, hashlib, json, math, os, pathlib, zipfile

ap = argparse.ArgumentParser()
for a in ("frames", "os", "env", "series", "run_id", "exe", "root", "out"):
    ap.add_argument("--" + a, required=True)
ap.add_argument("--resolution", default="", help="requested WxH; another render resolution makes the run invalid")
ap.add_argument("--fullscreen", default="", help="requested display mode (e.g. ExclusiveFullScreen); another mode at the end makes the run invalid")
a = ap.parse_args()

HEADER = ("protocol_version,run_id,date_utc,device_id,cpu,gpu,gpu_driver,os,ram_gib,power_plan,ac_power,vsync,fps_cap,engine,"
          "engine_version,graphics_api,build_id,build_kind,scene_id,scene_hash,quality_name,quality_hash,resolution,render_scale,"
          "warmup_s,duration_s,frames,p50_ms,p95_ms,p99_ms,avg_fps,min_fps,p1_low_fps,hitch_count,hitch_share,max_hitch_ms,"
          "peak_working_set_mib,peak_private_mib,peak_gpu_mem_mib,gpu_mem_note,avg_cpu_pct,avg_gpu_pct,cpu_clock_start_mhz,"
          "cpu_clock_end_mhz,cold_start_s,build_size_mib,zip_size_mib,series,thermal_evidence,background_cpu_pct_avg,exit_code,"
          "valid,invalid_reason,notes").split(",")

root = pathlib.Path(a.root)
run = json.load(open(a.frames + ".run.json", encoding="utf-8")) if os.path.exists(a.frames + ".run.json") else {}
osd = json.load(open(a.os, encoding="utf-8-sig"))
env = json.load(open(a.env, encoding="utf-8-sig"))
manifest = json.load(open(root / "benchmarks/shared/scene-manifest.json", encoding="utf-8"))
quality = json.load(open(root / "benchmarks/shared/quality-budget.json", encoding="utf-8"))
sha = lambda b: hashlib.sha256(b).hexdigest()

ft = []
valid, reason = True, ""
try:
    with open(a.frames, newline="") as f:
        ft = [float(r["frame_time_ms"]) for r in csv.DictReader(f)]
except Exception as e:  # missing/corrupt CSV makes the run invalid (protocol section 2)
    valid, reason = False, f"frames csv unreadable: {e}"
if osd["exit"] != 0:
    valid, reason = False, f"player exit code {osd['exit']}"
# protocol 1.2 section 2/5: a run at another resolution, or one that left the requested display mode (run.json records the mode at the end), is not
# comparable. RG-036 warm 1 lost exclusive fullscreen after 12.7 s and the refused-fullscreen attempt ran at 1080p; both were valid=true before.
got_res = "x".join(map(str, run.get("render_resolution", [])))
if valid and a.resolution and got_res != a.resolution:
    valid, reason = False, f"resolution {got_res or 'unknown'} != requested {a.resolution}"
if valid and a.fullscreen and run.get("fullscreen_mode") != a.fullscreen:
    valid, reason = False, f"display mode at end {run.get('fullscreen_mode')} != requested {a.fullscreen} (mode lost during the run)"
rtss_note = " RTSS server process running (overlay must be OFF; confirm with user)." if env.get("running_rtss") else ""


def pct(sorted_v, p):
    return sorted_v[max(1, math.ceil(p / 100 * len(sorted_v))) - 1]


s = sorted(ft)
n = len(s)
total_s = sum(ft) / 1000.0
hitches = [x for x in ft if x > 50]

# quality_<engine>_<name>.json: the settings the player actually applied, hashed per protocol section 3.
prof = quality["profiles"][run.get("quality", "Low")]
qdoc = {"engine": "unity", "name": run.get("quality"), "budget_profile": prof, "render_scale": run.get("render_scale"),
        "msaa_urp_sample_count": run.get("msaa"), "pipeline": "URP asset URP_" + str(run.get("quality")) + " (Assets/Settings)", "resolution": run.get("render_resolution"),
        "vsync": run.get("vsync"), "fps_cap": run.get("fps_cap"), "anisotropic_filtering": "Disable", "soft_shadows": False, "hdr": False,
        "scripting_backend": run.get("scripting_backend")}
qbytes = json.dumps(qdoc, sort_keys=True, indent=1).encode()
qpath = pathlib.Path(a.out).parent / f"quality_unity_{run.get('quality')}.json"
qpath.write_bytes(qbytes)

exe = pathlib.Path(a.exe)
bdir = exe.parent
files = [p for p in bdir.rglob("*") if p.is_file()]
core = [p for p in sorted(files) if "BackUpThisFolder" not in str(p) and "plugins" not in p.relative_to(bdir).parts[:1] and p.relative_to(bdir).parts[0] != "loader-run"]
build_id = sha(b"".join(sha(p.read_bytes()).encode() for p in core))[:16]
files = core
size_mib = sum(p.stat().st_size for p in files) / 1048576
zip_path = bdir.parent / ("NightRacer_unity_build.zip" if exe.name == "NightRacer.exe" else "NightRacerBench_unity_build.zip")
if not zip_path.exists():
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as z:
        for p in files:
            z.write(p, p.relative_to(bdir))
r2 = lambda v, d=3: "" if v is None or v == "" else round(float(v), d)

row = {
    "protocol_version": os.environ.get("NR_PROTOCOL", "1.2"), "run_id": a.run_id, "date_utc": env["date_utc"], "device_id": "A", "cpu": env["cpu"], "gpu": env["gpu"],
    "gpu_driver": env["gpu_driver"], "os": env["os"], "ram_gib": env["ram_gib"], "power_plan": env["power_plan"], "ac_power": env["ac_power"],
    "vsync": run.get("vsync", ""), "fps_cap": run.get("fps_cap", ""), "engine": "unity", "engine_version": run.get("engine", "") + " / " + str(run.get("scripting_backend", "")),
    "graphics_api": run.get("graphics_api", ""), "build_id": build_id, "build_kind": run.get("build_kind", ""),
    "scene_id": run.get("scene_id", ""), "scene_hash": run.get("scene_hash") or manifest["identity"]["scene_hash"], "quality_name": run.get("quality", ""),
    "quality_hash": sha(qbytes)[:16], "resolution": "x".join(map(str, run.get("render_resolution", []))), "render_scale": run.get("render_scale", ""),
    "warmup_s": run.get("warmup_s", ""), "duration_s": run.get("duration_s", ""), "frames": n,
    "p50_ms": r2(pct(s, 50)) if n else "", "p95_ms": r2(pct(s, 95)) if n else "", "p99_ms": r2(pct(s, 99)) if n else "",
    "avg_fps": r2(n / total_s, 2) if n else "", "min_fps": r2(1000 / s[-1], 2) if n else "", "p1_low_fps": r2(1000 / pct(s, 99), 2) if n else "",
    "hitch_count": len(hitches), "hitch_share": r2(len(hitches) / n, 6) if n else "", "max_hitch_ms": r2(max(hitches), 2) if hitches else 0,
    "peak_working_set_mib": r2(run.get("peak_working_set_mib"), 1), "peak_private_mib": r2(run.get("peak_private_mib"), 1),
    "peak_gpu_mem_mib": r2(osd.get("gpu_total_peak"), 1),
    "gpu_mem_note": "Dedicated+Shared Usage, \\GPU Process Memory(pid), 2 s samples" if osd.get("samples") else "GPU Process Memory counter unavailable",
    "avg_cpu_pct": r2(osd.get("avg_cpu"), 1), "avg_gpu_pct": r2(osd.get("avg_gpu"), 1), "cpu_clock_start_mhz": osd.get("clk0", ""),
    "cpu_clock_end_mhz": osd.get("clk1", ""), "cold_start_s": r2(run.get("cold_start_s")), "build_size_mib": r2(size_mib, 1),
    "zip_size_mib": r2(zip_path.stat().st_size / 1048576, 1), "series": a.series, "thermal_evidence": "",
    "background_cpu_pct_avg": env.get("background_cpu_pct_avg", ""), "exit_code": osd["exit"], "valid": str(valid).lower(), "invalid_reason": reason,
    "notes": f"{run.get('fullscreen_mode')} display mode {run.get('render_resolution')} (desktop mode while running {run.get('window_size')}); frame time = interval between consecutive Update calls (Stopwatch); "
             f"clock = CIM ProcessorInformation.ProcessorFrequency sampled 0.5 Hz during run (min {osd.get('clk_min')}, avg {round(osd.get('clk_avg') or 0)}; context only); N={n}." + rtss_note,
}
new = not os.path.exists(a.out)
with open(a.out, "a", newline="", encoding="utf-8") as f:
    w = csv.DictWriter(f, fieldnames=HEADER)
    if new:
        w.writeheader()
    w.writerow(row)
print(json.dumps({k: row[k] for k in ("run_id", "frames", "p50_ms", "p95_ms", "p99_ms", "avg_fps", "hitch_count", "peak_working_set_mib", "peak_gpu_mem_mib", "valid")}))
