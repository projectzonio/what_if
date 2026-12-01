"""RG-076: summary of graphics lab runs (graphics-lab-<series>.json + telemetry CSV + the run's os.json when the runner wrote one).

Per run: preset, validity, effective settings, frame statistics, memory, GPU memory, telemetry medians. Per preset (repeats): worst P95 / P99 / max
over VALID runs, P95 spread; the worst repeated P95 decides, never an average. Retries and invalid runs stay in the table.
Usage: python -I tools/graphics-lab/summarize-lab.py <report dir> <tag> [--csv out.csv] [--md out.md]
"""
import csv
import json
import pathlib
import statistics
import sys


def load(p):
    with open(p, encoding='utf-8-sig') as f:
        return json.load(f)


def telemetry(path):
    if not path.exists():
        return {}
    rows = list(csv.DictReader(open(path, encoding='utf-8-sig')))
    out = {}
    for key in ('gpu_3d_util_pct', 'cpu_freq_mhz', 'cpu_perf_pct', 'cpu_perf_limit_pct', 'cpu_total_pct', 'player_cpu_pct', 'thermal_zone_c'):
        vals = [float(r[key]) for r in rows if r.get(key) not in (None, '')]
        out[key] = round(statistics.median(vals), 1) if vals else None
        if key in ('cpu_perf_limit_pct', 'thermal_zone_c') and vals:
            out[key + '_max'] = round(max(vals), 1)
    out['samples'] = len(rows)
    return out


def over_ms(path, limit):
    """RG-082: share of measured frames above `limit` ms from the raw frame CSV (the lab writes only post-warmup frames); None without the CSV."""
    if not path.exists():
        return None
    n = k = 0
    with open(path, encoding='utf-8-sig') as f:
        for r in csv.DictReader(f):
            n += 1
            if float(r['frame_time_ms']) > limit:
                k += 1
    return round(100.0 * k / n, 2) if n else None


def counter(m, name, field='p50'):
    """RG-090: one render counter of the measure report (None when unavailable)."""
    for c in ((m.get('counters') or {}).get('stats') or []):
        if c.get('name') == name and c.get('availability') == 'available':
            return c.get(field)
    return None


def renderers(m, field):
    rs = (m.get('counters') or {}).get('renderers') or []
    return round(statistics.median([r[field] for r in rs])) if rs else None


def verdict(frame_p50, gpu_p50, cpu_p50):
    """RG-090: CPU- or GPU-bound from the per-frame timers. Uncapped (vsync 0): the frame time is about max(CPU, GPU). GPU share >= 0.85 of the frame -> GPU-bound;
    main-thread share >= 0.85 -> CPU-bound; else neither timer explains the frame (render thread, driver or present wait): mixed / unresolved."""
    if not frame_p50 or not gpu_p50:
        return 'unknown (no gpu_ms)'
    g = gpu_p50 / frame_p50
    c = (cpu_p50 or 0) / frame_p50
    if g >= 0.85:
        return f'GPU-bound (gpu {g:.0%}, main {c:.0%} of frame)'
    if c >= 0.85:
        return f'CPU-bound (main {c:.0%}, gpu {g:.0%} of frame)'
    return f'mixed (gpu {g:.0%}, main {c:.0%} of frame)'


def main():
    args = sys.argv[1:]
    if len(args) < 2:
        print(__doc__)
        return 2
    d, tag = pathlib.Path(args[0]), args[1]
    csv_out = args[args.index('--csv') + 1] if '--csv' in args else None
    md_out = args[args.index('--md') + 1] if '--md' in args else None
    runs = []
    for p in sorted(d.glob(f'graphics-lab-{tag}-*.json')):
        if p.name.endswith(('-env.json',)):
            continue
        if '-pre-' in p.name:   # RG-090: run-chunk.ps1 preconditioning runs are not results
            continue
        series = p.stem[len('graphics-lab-'):]
        r = load(p)
        m = r.get('measure') or {}
        st = m.get('stats') or {}
        a = r.get('applied') or {}
        osj = d / f'run-drive-{series}.os.json'
        gpu = None
        if osj.exists():
            gm = (load(osj).get('gpu_memory') or {})
            gpu = gm.get('peak_dedicated_plus_shared_mib')
        t = telemetry(d / f'graphics-lab-{series}-telemetry.csv')
        o25 = over_ms(d / f'graphics-lab-{series}-frames.csv', 25.0)   # RG-082: 40 fps line
        runs.append({
            'series': series, 'preset': r.get('configName', ''), 'status': r.get('status', ''), 'valid': bool(m.get('valid')), 'invalid_reason': m.get('invalidReason', ''),
            'frames': st.get('frames', 0), 'p50_ms': st.get('p50Ms'), 'p95_ms': st.get('p95Ms'), 'p99_ms': st.get('p99Ms'), 'max_ms': st.get('maxMs'),
            'over_16_67': st.get('over16_67'), 'over_33_33': st.get('over33_33'), 'over_50': st.get('over50'), 'over_25_pct': o25, 'over_16_67_pct': st.get('over16_67Pct'), 'fps_mean': st.get('fpsMean'),
            'render': f"{a.get('width')}x{a.get('height')} {a.get('fullscreen')} -> {a.get('renderWidth')}x{a.get('renderHeight')}", 'render_scale': a.get('renderScale'),
            'msaa': a.get('msaa'), 'shadows': f"{a.get('shadows')} {a.get('shadowResolution')}/{a.get('shadowDistance')}m/{a.get('shadowCascades')}c",
            'aniso': f"{a.get('anisoMode')} t{a.get('anisoTrackMin')}-{a.get('anisoTrackMax')} c{a.get('anisoCarMin')}-{a.get('anisoCarMax')}",
            'textures': f"{a.get('textureTrack')}/{a.get('textureCar')} ({a.get('texturesTrack')}+{a.get('texturesCar')}, no-mip {a.get('texturesTrackWithoutMips')}+{a.get('texturesCarWithoutMips')}, {round((a.get('textureTrackMiB') or 0) + (a.get('textureCarMiB') or 0))} MiB)",
            'vsync_cap': f"{a.get('vsync')}/{a.get('frameCap')}", 'peak_private_mib': round(m.get('peakPrivateMiB') or 0), 'gpu_mem_peak_mib': gpu,
            'gpu_3d_util_med': t.get('gpu_3d_util_pct'), 'cpu_mhz_med': t.get('cpu_freq_mhz'), 'cpu_perf_limit_max': t.get('cpu_perf_limit_pct_max'),
            'gpu_p50_ms': m.get('gpuP50Ms'), 'gpu_p95_ms': m.get('gpuP95Ms'), 'cpu_main_p50_ms': m.get('cpuMainP50Ms'), 'cpu_main_p95_ms': m.get('cpuMainP95Ms'),
            'draw_calls_p50': counter(m, 'Draw Calls Count'), 'batches_p50': counter(m, 'Batches Count'), 'setpass_p50': counter(m, 'SetPass Calls Count'),
            'triangles_p50': counter(m, 'Triangles Count'), 'renderers_enabled': renderers(m, 'enabled'), 'renderers_visible': renderers(m, 'visible'),
            'thermal_zone_max_c': t.get('thermal_zone_c_max'), 'player_cpu_med': t.get('player_cpu_pct'), 'cpu_timing': m.get('cpuMainThread', ''), 'gpu_timing': m.get('gpuFrameTime', ''),
        })
    if not runs:
        print('no runs for tag', tag, 'in', d)
        return 1
    keys = list(runs[0].keys())
    if csv_out:
        with open(csv_out, 'w', newline='', encoding='utf-8') as f:
            w = csv.DictWriter(f, fieldnames=keys)
            w.writeheader()
            w.writerows(runs)
    by = {}
    for r in runs:
        by.setdefault(r['preset'], []).append(r)
    lines = ['| preset | valid runs | worst P95 ms | P95 spread % | worst P99 ms | worst max ms | >16.67 | >33.33 | worst >25 ms % | GPU 3D util med % | GPU mem MiB | peak private MiB |',
             '|---|---|---|---|---|---|---|---|---|---|---|---|']
    for preset, rs in by.items():
        v = [r for r in rs if r['valid'] and r['p95_ms'] is not None]
        if not v:
            lines.append(f'| {preset} | 0 of {len(rs)} | - | - | - | - | - | - | - | - | - | - |')
            continue
        p95 = [r['p95_ms'] for r in v]
        spread = 100 * (max(p95) - min(p95)) / min(p95) if len(p95) > 1 and min(p95) > 0 else 0
        util = [r['gpu_3d_util_med'] for r in v if r['gpu_3d_util_med'] is not None]
        gm = [r['gpu_mem_peak_mib'] for r in v if r['gpu_mem_peak_mib'] is not None]
        o25s = [r['over_25_pct'] for r in v if r['over_25_pct'] is not None]
        o25w = f'{max(o25s):.2f}' if o25s else 'n/a'
        lines.append(f"| {preset} | {len(v)} of {len(rs)} | {max(p95):.2f} | {spread:.1f} | {max(r['p99_ms'] for r in v):.2f} | {max(r['max_ms'] for r in v):.1f} | "
                     f"{max(r['over_16_67'] for r in v)} | {max(r['over_33_33'] for r in v)} | {o25w} | {statistics.median(util) if util else 'n/a'} | {round(max(gm)) if gm else 'n/a'} | {max(r['peak_private_mib'] for r in v)} |")
    # RG-090: per preset, medians over the valid runs: frame P50, gpu_ms, main-thread ms, render counters, CPU/GPU verdict
    lines += ['', '| preset | valid | frame P50 ms | gpu P50 / P95 ms | main thread P50 ms | draw calls | batches | SetPass | triangles k | renderers enabled / visible | verdict |',
              '|---|---|---|---|---|---|---|---|---|---|---|']

    def med(rs, k):
        v = [r[k] for r in rs if r.get(k) is not None]
        return statistics.median(v) if v else None

    def f(x, n=1):
        return 'n/a' if x is None else f'{x:.{n}f}'
    for preset, rs in by.items():
        v = [r for r in rs if r['valid'] and r['p50_ms'] is not None]
        if not v:
            continue
        tri = med(v, 'triangles_p50')
        lines.append(f"| {preset} | {len(v)} | {f(med(v, 'p50_ms'), 2)} | {f(med(v, 'gpu_p50_ms'), 2)} / {f(med(v, 'gpu_p95_ms'), 2)} | {f(med(v, 'cpu_main_p50_ms'), 2)} | {f(med(v, 'draw_calls_p50'), 0)} | "
                     f"{f(med(v, 'batches_p50'), 0)} | {f(med(v, 'setpass_p50'), 0)} | {f(tri / 1000 if tri else None, 0)} | {f(med(v, 'renderers_enabled'), 0)} / {f(med(v, 'renderers_visible'), 0)} | "
                     f"{verdict(med(v, 'p50_ms'), med(v, 'gpu_p50_ms'), med(v, 'cpu_main_p50_ms'))} |")
    text = '\n'.join(lines)
    print(text)
    if md_out:
        pathlib.Path(md_out).write_text(text + '\n', encoding='utf-8')
    return 0


if __name__ == '__main__':
    sys.exit(main())
