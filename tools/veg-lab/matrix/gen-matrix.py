#!/usr/bin/env python
"""RG-232: generate the veg-lab audit matrix (lab layouts + species indices) next to this script.

Usage: python -X utf8 tools/veg-lab/matrix/gen-matrix.py
Writes (idempotent): idx-<set>.json (RG-231 species of one variant only) and lab-<name>.json (layout override of tools/veg-lab/lab.json).
Run them with run-matrix.ps1. The base lab.json is only read (anchor / size / road / spawn / pose of the base are reused).
"""
import json
import os

HERE = os.path.dirname(os.path.abspath(__file__))
BASE = json.load(open(os.path.join(HERE, '..', 'lab.json'), encoding='utf-8'))
SPECIES_DIR = 'artifacts/veg-lab/species'
TREES = ['oak_broadleaf', 'birch', 'spruce', 'pine']
SHRUBS = ['hazel', 'juniper_low']
GRASSES = ['grass_short', 'grass_tall', 'meadow_flowers']


def write(name, obj):
    with open(os.path.join(HERE, name), 'w', encoding='utf-8', newline='\n') as f:
        json.dump(obj, f, indent=1)
        f.write('\n')


def index(species, variant, kind):
    return [{'id': s, 'kind': kind, 'variant': variant, 'dir': f'{SPECIES_DIR}/{s}_{variant}'} for s in species]


def lab(zones, poses, configs, species_pose, idx, species_hold=4.0, hold=4.0):
    o = {k: v for k, v in BASE.items() if k not in ('zones', 'poses', 'bench', 'species_indices', 'species', 'baseline_species')}
    o['baseline_species'] = False
    o['species_indices'] = [f'tools/veg-lab/matrix/{idx}'] if idx else []
    o['species'] = []
    o['zones'] = zones
    o['poses'] = poses
    o['bench'] = {'warm_s': 0.8, 'hold_s': hold, 'configs': configs, 'poses': [p['name'] for p in poses if p['name'] != 'spawn'],
                  'species_pose': species_pose, 'species_hold_s': species_hold}
    return o


MEADOW = {'name': 'meadow', 'kind': 'meadow', 'x0': -500, 'x1': 500, 'z0': -500, 'z1': -150}
SPAWN = {'name': 'spawn', 'zone': 'meadow', 'x': 2, 'z': -165, 'h': 1.6, 'yaw': 0, 'pitch': 2}
FOREST_POSES = [
    {'name': 'forest_in', 'zone': 'dense_forest', 'x': 0, 'z': -20, 'h': 1.6, 'yaw': 0, 'pitch': 0},
    {'name': 'forest_off', 'zone': 'dense_forest', 'x': -60, 'z': -80, 'h': 1.6, 'yaw': 20, 'pitch': 0},
]
# arboretum rows (z0 = 200, row_m = 22, first_m = 18, spacing 14, 3 per row): species order oak(E) birch(W) / spruce(E) pine(W) / hazel(E) juniper(W)
ARB = {'name': 'arboretum', 'kind': 'arboretum', 'x0': -480, 'x1': 480, 'z0': 200, 'z1': 492, 'per_row': 3, 'row_m': 22, 'spacing_m': 14, 'first_m': 18}
ARB_POSES = [
    {'name': 'arb_oak', 'zone': 'arboretum', 'x': 32, 'z': 188, 'h': 1.7, 'yaw': 0, 'pitch': -4},
    {'name': 'arb_birch', 'zone': 'arboretum', 'x': -32, 'z': 188, 'h': 1.7, 'yaw': 0, 'pitch': -4},
    {'name': 'arb_spruce', 'zone': 'arboretum', 'x': 32, 'z': 210, 'h': 1.7, 'yaw': 0, 'pitch': -4},
    {'name': 'arb_pine', 'zone': 'arboretum', 'x': -32, 'z': 210, 'h': 1.7, 'yaw': 0, 'pitch': -4},
]


def forest(variant):
    # dense forest like the RG-230 baseline: 175 trees/ha (equal share of the four tree species) + 150/ha understory shrubs
    mix_t = [{'species': f'{s}_{variant}', 'w': 0.25, 's0': 0.8, 's1': 1.2} for s in TREES]
    zones = [dict(MEADOW),
             {'name': 'dense_forest', 'kind': 'scatter', 'x0': -100, 'x1': 100, 'z0': -100, 'z1': 100, 'per_ha': 175, 'seed': 21, 'mix': mix_t}]
    if variant in ('A', 'B'):
        mix_s = [{'species': f'{s}_{variant}', 'w': 0.5, 's0': 1.0, 's1': 1.4} for s in SHRUBS]
        zones.append({'name': 'dense_forest', 'kind': 'scatter', 'x0': -100, 'x1': 100, 'z0': -100, 'z1': 100, 'per_ha': 150, 'seed': 22, 'mix': mix_s})
    zones.append(dict(ARB))
    return zones


# tree variants A / B / C (C has no shrub variants -> RG-231 shrubs A only exist for A / B; C uses variant-B shrubs as understory)
for v in 'ABC':
    idx_species = index(TREES, v, 'tree') + index(SHRUBS, 'A' if v == 'C' else v, 'shrub')
    write(f'idx-{v}.json', idx_species)
    zones = forest(v)
    if v == 'C':
        mix_s = [{'species': f'{s}_A', 'w': 0.5, 's0': 1.0, 's1': 1.4} for s in SHRUBS]
        zones.insert(2, {'name': 'dense_forest', 'kind': 'scatter', 'x0': -100, 'x1': 100, 'z0': -100, 'z1': 100, 'per_ha': 150, 'seed': 22, 'mix': mix_s})
    write(f'lab-tree-{v}.json', lab(zones, [SPAWN] + FOREST_POSES + ARB_POSES, ['all', 'no_leaves', 'nothing'], 'forest_off', f'idx-{v}.json'))

# wide shots of the tall conifers (the arb_pine / arb_spruce poses at 12 m crop the crown: pine 20 m, spruce 22 m; row 0 = oak/birch at z 200, row 1 = spruce/pine at z 222, x = +/-(18 + 14 k); camera between two row-0 trees 36 m in front of row 1; NEGATIVE pitch = look up); shots only, not in the cost tables
WIDE_POSES = [
    {'name': 'arb_pine_wide', 'zone': 'arboretum', 'x': -25, 'z': 186, 'h': 1.7, 'yaw': 0, 'pitch': -22},
    {'name': 'arb_spruce_wide', 'zone': 'arboretum', 'x': 25, 'z': 186, 'h': 1.7, 'yaw': 0, 'pitch': -18},
]
for v in 'ABC':
    zones = [dict(MEADOW), dict(ARB)]
    write(f'lab-shots-{v}.json', lab(zones, [SPAWN] + WIDE_POSES, ['all'], '', f'idx-{v}.json'))

# grass: RG-231 grass kinds (drawn as lab shrub layer) at two densities, plus planet grass (RG-225 levels) as the reference
MEADOW_POSES = [
    {'name': 'meadow', 'zone': 'meadow', 'x': -40, 'z': -330, 'h': 1.6, 'yaw': 270, 'pitch': 4},
    {'name': 'meadow_down', 'zone': 'meadow', 'x': -40, 'z': -330, 'h': 1.6, 'yaw': 270, 'pitch': 25},
]
for v in 'AG':
    write(f'idx-grass{v}.json', index(GRASSES, v, 'grass'))
    for dname, per_ha in (('d1', 6000), ('d2', 18000)):
        mix = [{'species': f'{s}_{v}', 'w': 1.0 / 3, 's0': 0.9, 's1': 1.2} for s in GRASSES]
        zones = [dict(MEADOW), {'name': 'grass_patch', 'kind': 'scatter', 'x0': -330, 'x1': -10, 'z0': -400, 'z1': -260, 'per_ha': per_ha, 'seed': 31, 'mix': mix}]
        write(f'lab-grass-{v}-{dname}.json', lab(zones, [SPAWN] + MEADOW_POSES, ['all', 'no_grass', 'nothing'], 'meadow', f'idx-grass{v}.json'))
write('lab-grass-base.json', lab([dict(MEADOW)], [SPAWN] + MEADOW_POSES, ['all', 'nothing'], '', None))
print('written:', sorted(n for n in os.listdir(HERE) if n.endswith('.json')))
