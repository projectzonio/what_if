"""RG-076: writes the first-party graphics lab presets (tools/graphics-lab/presets/*.json) from one baseline + one-factor overrides.

The baseline spells out the values of the current KN5 player (URP_Low clone: hard shadows 1024 / 60 m / 1 cascade, MSAA off, render scale 1,
aniso off, track + car textures 'high' = full source size with mips on Gunsai) so every run verifies all of them. Re-run after editing; output is tracked.
Usage: python -I tools/graphics-lab/make-presets.py
"""
import json
import pathlib

OUT = pathlib.Path(__file__).resolve().parent / 'presets'
SCHEMA = 'nightracer.graphics-lab.v1'

BASE = {
    'resolution': '1920x1080', 'fullscreen': 'exclusive', 'vsync': 0, 'frameCap': -1,
    'light': True, 'shadows': 'hard', 'shadowResolution': 1024, 'shadowDistance': 60, 'shadowCascades': 1,
    'msaa': 1, 'postAA': 'none', 'postProcessing': 'off', 'hdr': False,
    'anisoTrack': 0, 'anisoCar': 0, 'textureTrack': 'high', 'textureCar': 'high', 'renderScale': 1.0,
}

# series 1: one factor at a time against s0-baseline (user approved the matrix 2026-10-19)
SCREENING = {
    's0-baseline': {},
    'l1-shadows-off': {'shadows': 'off'},
    'l2-shadowmap-2048': {'shadowResolution': 2048},
    'l3-shadowdist-150': {'shadowDistance': 150},
    'l4-cascades-4': {'shadowCascades': 4},
    'a1-msaa-2': {'msaa': 2},
    'a2-msaa-4': {'msaa': 4},
    'a3-msaa-8': {'msaa': 8},
    'f1-aniso-4': {'anisoTrack': 4, 'anisoCar': 4},
    'f2-aniso-16': {'anisoTrack': 16, 'anisoCar': 16},
    't1-textures-baseline': {'textureTrack': 'baseline', 'textureCar': 'baseline'},
    't2-textures-medium': {'textureTrack': 'medium', 'textureCar': 'medium'},
    'r1-scale-075': {'renderScale': 0.75},
    'r2-scale-125': {'renderScale': 1.25},
    'r3-scale-150': {'renderScale': 1.5},
}

# series 3: combined candidates chosen from the screening (user approved 2026-10-19); measured against s0-baseline
CANDIDATES = {
    'c1-fhd-balanced60': {'msaa': 2, 'anisoTrack': 16, 'anisoCar': 16, 'shadowResolution': 2048, 'shadowDistance': 100},
    'c2-fhd-max-visual': {'msaa': 4, 'anisoTrack': 16, 'anisoCar': 16, 'shadowResolution': 2048, 'shadowDistance': 150, 'shadowCascades': 4, 'renderScale': 1.25},
    'c3-fhd-detail30': {'msaa': 4, 'anisoTrack': 16, 'anisoCar': 16, 'shadowResolution': 2048, 'shadowDistance': 150, 'shadowCascades': 4, 'renderScale': 1.5},
}

# RG-082 (additive): material fidelity + reflections. One feature at a time on top of c2 (the expensive base = worst case per feature), then the
# proposed launcher mixes. Any material key in a preset selects the RG-082 path (run-lab.ps1: --kn5-materials <features> or 'lit' when all are false).
C1 = {**BASE, **CANDIDATES['c1-fhd-balanced60']}
C2 = {**BASE, **CANDIDATES['c2-fhd-max-visual']}
OFF = {'materialNormal': False, 'materialSpecular': False, 'materialDetail': False, 'reflections': 'off'}
RG082 = {
    'c2-lit0': {**C2, **OFF},
    'c2-normal': {**C2, **OFF, 'materialNormal': True},
    'c2-spec': {**C2, **OFF, 'materialSpecular': True},
    'c2-detail': {**C2, **OFF, 'materialDetail': True},
    'c2-refl-sky': {**C2, **OFF, 'reflections': 'sky'},
    'c2-refl-car': {**C2, **OFF, 'reflections': 'car', 'reflectionResolution': 128, 'reflectionInterval': 2},
    'c2-refl-car64': {**C2, **OFF, 'reflections': 'car', 'reflectionResolution': 64, 'reflectionInterval': 6},   # k1 follow-up: the 128/2 probe cost +6 ms P95
    'mix-medium': {**C1, 'materialNormal': True, 'materialSpecular': True, 'materialDetail': False, 'reflections': 'sky'},
    'mix-high': {**C2, 'materialNormal': True, 'materialSpecular': True, 'materialDetail': True, 'reflections': 'sky'},   # k1: the car probe costs +5.5..6 ms P95 on c2 (budget 2): sky instead, probe stays optional
}

# RG-083 (additive): day atmosphere + soft shadows + road-marking AA on top of mix-medium (the RG-081 day comparison look). One feature at a time, then
# the proposed combinations. sunPitch/sunHeading are the scene default (Euler 45/45) unless a key says otherwise.
MM = RG082['mix-medium']
RG083 = {
    'd0-mix-medium': {**MM},
    'd1-soft-shadows': {**MM, 'shadows': 'soft'},
    'd2-sky-ambient': {**MM, 'sky': 'gradient', 'ambient': 'sky'},
    'd3-fog': {**MM, 'fog': 'exp2', 'fogDistance': 900},
    'd4-sun-low': {**MM, 'sunPitch': 28, 'sunHeading': 40, 'sunColor': 'FFE6BF'},
    'd5-msaa4': {**MM, 'msaa': 4},
    'd6-cascades2': {**MM, 'shadowCascades': 2},
    'd7-atmosphere': {**MM, 'shadows': 'soft', 'sky': 'gradient', 'ambient': 'sky', 'fog': 'exp2', 'clouds': 'drift', 'fogDistance': 900, 'sunPitch': 38, 'sunHeading': 40, 'sunColor': 'FFEBC8'},
    'd8-high-atmosphere': {**RG082['mix-high'], 'shadows': 'soft', 'sky': 'gradient', 'ambient': 'sky', 'fog': 'exp2', 'clouds': 'drift', 'fogDistance': 900, 'sunPitch': 38, 'sunHeading': 40, 'sunColor': 'FFEBC8'},
}

# RG-090 (additive): launcher levels as measured (Low s0-baseline, Medium d7-atmosphere, High d8-high-atmosphere, Ultra = d8 + renderScale 1.5), the cost
# breakdown of High/Ultra one factor at a time from d8, and the opt-in CPU-side keys (cullDistance, mergeMeshes) on Medium and High.
D8 = RG083['d8-high-atmosphere']
RG090 = {
    'u1-ultra': {**D8, 'renderScale': 1.5},
    'b-scale-100': {**D8, 'renderScale': 1.0},
    'b-scale-110': {**D8, 'renderScale': 1.1},
    'b-msaa-2': {**D8, 'msaa': 2},
    'b-msaa-1': {**D8, 'msaa': 1},
    'b-casc-2': {**D8, 'shadowCascades': 2},
    'b-casc-1': {**D8, 'shadowCascades': 1},
    'b-shadow-dist-80': {**D8, 'shadowDistance': 80},
    'b-shadowmap-1024': {**D8, 'shadowResolution': 1024},
    'b-shadows-hard': {**D8, 'shadows': 'hard'},
    'b-shadows-off': {**D8, 'shadows': 'off'},
    'b-aniso-4': {**D8, 'anisoTrack': 4, 'anisoCar': 4},
    'b-aniso-0': {**D8, 'anisoTrack': 0, 'anisoCar': 0},
    'b-detail-off': {**D8, 'materialDetail': False},
    'b-refl-off': {**D8, 'reflections': 'off'},
    'b-normal-spec-off': {**D8, 'materialNormal': False, 'materialSpecular': False, 'materialDetail': False},
    'o-d7-cull400': {**RG083['d7-atmosphere'], 'cullDistance': 400},
    'o-d7-cull250': {**RG083['d7-atmosphere'], 'cullDistance': 250},
    'o-d7-merge': {**RG083['d7-atmosphere'], 'mergeMeshes': True},
    'o-d7-merge-cull400': {**RG083['d7-atmosphere'], 'mergeMeshes': True, 'cullDistance': 400},
    'o-d8-cull400': {**D8, 'cullDistance': 400},
    'o-d8-merge': {**D8, 'mergeMeshes': True},
    'o-d8-merge-cull400': {**D8, 'mergeMeshes': True, 'cullDistance': 400},
    # proposed ladder step between Medium and High (shadows stay soft, 4 cascades): one combined candidate, not a sum of single factors
    'p-high-lite': {**D8, 'renderScale': 1.0, 'msaa': 2},
    'p-high-lite-opt': {**D8, 'renderScale': 1.0, 'msaa': 2, 'mergeMeshes': True, 'cullDistance': 400},
}

# RG-083 rework 1 diagnosis (road reflections too strong): d7 with one suspect removed, same cameras as the d-shots
D7 = RG083['d7-atmosphere']
RG083_DIAG = {
    'x1-d7-refl-off': {**D7, 'reflections': 'off'},
    'x2-d7-ambient-flat': {**D7, 'ambient': 'flat'},
}

# not a measurement: exercises apply + restore of many settings at once (no resolution change, keeps the selftest short)
SELFTEST = {'light': True, 'lightIntensity': 1.5, 'shadows': 'hard', 'shadowResolution': 2048, 'shadowDistance': 100, 'shadowCascades': 4,
            'msaa': 4, 'renderScale': 1.25, 'anisoTrack': 8, 'anisoCar': 16, 'vsync': 0, 'frameCap': 50, 'textureTrack': 'high', 'textureCar': 'high',
            'sky': 'gradient', 'clouds': 'drift', 'sunPitch': 33, 'sunHeading': 100, 'sunColor': 'FFD9A0', 'ambient': 'sky', 'fog': 'linear', 'fogDistance': 700}   # RG-083 keys

# refusal evidence: must exit 2 with a reason (the renderer has no post-processing; RG-083 made soft shadows supported, so they are no longer refused)
BAD = {'bad-postaa-fxaa': {**BASE, 'postAA': 'fxaa'}}

# RG-140: launcher Low = s0-baseline + anisoTrack 4 (road markings; car stays 0)
RG140 = {'s1-low-aniso4': {**BASE, 'anisoTrack': 4}}

# manual drive with the user's current look (VSync on as in the normal drive, borderless like the launcher)
DRIVE = {'drive-baseline-vsync': {**BASE, 'fullscreen': 'borderless', 'vsync': 1}}


def write(name, values):
    doc = {'schema': SCHEMA, 'name': name, **values}
    (OUT / (name + '.json')).write_text(json.dumps(doc, indent=2) + '\n', encoding='utf-8')


def main():
    OUT.mkdir(exist_ok=True)
    for name, over in SCREENING.items():
        write(name, {**BASE, **over})
    for name, over in CANDIDATES.items():
        write(name, {**BASE, **over})
    write('selftest', SELFTEST)
    for name, values in {**BAD, **DRIVE, **RG082, **RG083, **RG083_DIAG, **RG090, **RG140}.items():
        write(name, values)
    plan = {'name': 'screening', 'kind': 'screening', 'preconditionPreset': 's0-baseline', 'preconditionS': 300, 'warmupS': 20, 'durationS': 60, 'repeats': 1,
            'runs': list(SCREENING) + ['s0-baseline']}
    (OUT.parent / 'plans').mkdir(exist_ok=True)
    (OUT.parent / 'plans' / 'screening.json').write_text(json.dumps(plan, indent=2) + '\n', encoding='utf-8')
    cand = {'name': 'candidates', 'kind': 'candidates', 'preconditionPreset': 's0-baseline', 'preconditionS': 600, 'warmupS': 30, 'durationS': 120, 'repeats': 3,
            'runs': ['s0-baseline'] + list(CANDIDATES)}
    (OUT.parent / 'plans' / 'candidates.json').write_text(json.dumps(cand, indent=2) + '\n', encoding='utf-8')
    for map_name in ('kanazawa', 'gunsai'):   # RG-082 plans (series: run-lab-series.ps1 -Plan rg082-<kind>-<map>)
        scr = {'name': 'rg082-screening-' + map_name, 'kind': 'screening', 'map': map_name, 'preconditionPreset': 'c2-fhd-max-visual', 'preconditionS': 300,
               'warmupS': 30, 'durationS': 120, 'repeats': 2 if map_name == 'kanazawa' else 1,
               'runs': ['c2-fhd-max-visual', 'c2-lit0', 'c2-normal', 'c2-spec', 'c2-detail', 'c2-refl-sky', 'c2-refl-car']}
        (OUT.parent / 'plans' / (scr['name'] + '.json')).write_text(json.dumps(scr, indent=2) + '\n', encoding='utf-8')
        mix = {'name': 'rg082-mixes-' + map_name, 'kind': 'candidates', 'map': map_name, 'preconditionPreset': 'c1-fhd-balanced60', 'preconditionS': 300,
               'warmupS': 30, 'durationS': 120, 'repeats': 3, 'runs': ['c1-fhd-balanced60', 'mix-medium', 'c2-fhd-max-visual', 'mix-high']}
        (OUT.parent / 'plans' / (mix['name'] + '.json')).write_text(json.dumps(mix, indent=2) + '\n', encoding='utf-8')
    for map_name in ('kanazawa', 'gunsai'):   # RG-083 plan (series: run-lab-series.ps1 -Plan rg083-<map>)
        d = {'name': 'rg083-' + map_name, 'kind': 'candidates', 'map': map_name, 'preconditionPreset': 'd0-mix-medium', 'preconditionS': 300,
             'warmupS': 30, 'durationS': 120, 'repeats': 3, 'runs': list(RG083)}
        (OUT.parent / 'plans' / (d['name'] + '.json')).write_text(json.dumps(d, indent=2) + '\n', encoding='utf-8')
    for map_name in ('kanazawa', 'gunsai'):   # RG-090 plans (series: run-lab-series.ps1 -Plan rg090-<kind>-<map>)
        base = {'kind': 'candidates', 'map': map_name, 'preconditionPreset': 'd7-atmosphere', 'preconditionS': 300, 'warmupS': 30, 'durationS': 120}
        plans = {
            'rg090-baseline-' + map_name: {**base, 'repeats': 3 if map_name == 'kanazawa' else 1, 'runs': ['d7-atmosphere', 'd8-high-atmosphere', 'u1-ultra']},
            'rg090-breakdown-' + map_name: {**base, 'repeats': 2 if map_name == 'kanazawa' else 1, 'runs': ['d8-high-atmosphere'] + [k for k in RG090 if k.startswith('b-')] + ['u1-ultra']},
            'rg090-opt-' + map_name: {**base, 'repeats': 3 if map_name == 'kanazawa' else 1, 'runs': ['d7-atmosphere', 'o-d7-cull400', 'o-d7-cull250', 'o-d7-merge', 'o-d7-merge-cull400', 'd8-high-atmosphere', 'o-d8-cull400', 'o-d8-merge', 'o-d8-merge-cull400']},
        }
        for name, body in plans.items():
            (OUT.parent / 'plans' / (name + '.json')).write_text(json.dumps({'name': name, **body}, indent=2) + '\n', encoding='utf-8')
    print('wrote', len(SCREENING) + len(CANDIDATES) + 1 + len(BAD) + len(DRIVE) + len(RG082) + len(RG083) + len(RG083_DIAG) + len(RG090) + len(RG140), 'presets and plans/screening.json to', OUT.parent)


if __name__ == '__main__':
    main()
