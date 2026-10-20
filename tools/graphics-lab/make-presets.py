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

# not a measurement: exercises apply + restore of many settings at once (no resolution change, keeps the selftest short)
SELFTEST = {'light': True, 'lightIntensity': 1.5, 'shadows': 'hard', 'shadowResolution': 2048, 'shadowDistance': 100, 'shadowCascades': 4,
            'msaa': 4, 'renderScale': 1.25, 'anisoTrack': 8, 'anisoCar': 16, 'vsync': 0, 'frameCap': 50, 'textureTrack': 'high', 'textureCar': 'high'}

# refusal evidence: must exit 2 with a reason (soft shadows are stripped from this player)
BAD = {'bad-soft-shadows': {**BASE, 'shadows': 'soft'}}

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
    for name, values in {**BAD, **DRIVE}.items():
        write(name, values)
    plan = {'name': 'screening', 'kind': 'screening', 'preconditionPreset': 's0-baseline', 'preconditionS': 300, 'warmupS': 20, 'durationS': 60, 'repeats': 1,
            'runs': list(SCREENING) + ['s0-baseline']}
    (OUT.parent / 'plans').mkdir(exist_ok=True)
    (OUT.parent / 'plans' / 'screening.json').write_text(json.dumps(plan, indent=2) + '\n', encoding='utf-8')
    cand = {'name': 'candidates', 'kind': 'candidates', 'preconditionPreset': 's0-baseline', 'preconditionS': 600, 'warmupS': 30, 'durationS': 120, 'repeats': 3,
            'runs': ['s0-baseline'] + list(CANDIDATES)}
    (OUT.parent / 'plans' / 'candidates.json').write_text(json.dumps(cand, indent=2) + '\n', encoding='utf-8')
    print('wrote', len(SCREENING) + len(CANDIDATES) + 1 + len(BAD) + len(DRIVE), 'presets and plans/screening.json to', OUT.parent)


if __name__ == '__main__':
    main()
