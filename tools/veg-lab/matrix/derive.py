#!/usr/bin/env python
"""RG-232: derived audit numbers (leaf cost = all - no_leaves, per species = only - nothing) from artifacts/veg-lab/runs/m-*/veglab-*.csv. Prints markdown."""
import csv, glob, os, sys
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..', '..'))
def rows(name):
    p = glob.glob(os.path.join(ROOT, 'artifacts', 'veg-lab', 'runs', 'm-' + name, 'veglab-*.csv'))[0]
    return {(r['pose'], r['config'], r['species']): {k: (float(v) if v.replace('.', '', 1).replace('-', '', 1).isdigit() else v) for k, v in r.items()} for r in csv.DictReader(open(p, encoding='utf-8'))}
def g(r, k='frame_p50_ms'): return r[k]
print('## Forest leaf cost (frame P50 ms: all, no_leaves, delta; leaf tris; leaf calls; overdraw leaf)\n')
print('| run | pose | all | no_leaves | nothing | leaf delta | leaf tris | leaf calls | od leaf | veg inst |\n|---|---|---:|---:|---:|---:|---:|---:|---:|---:|')
for suf in ('max', 'low', 'max-r2'):
    for v in 'ABC':
        n = 'tree-%s-%s' % (v, suf)
        try: R = rows(n)
        except IndexError: continue
        for pose in ('forest_in', 'forest_off'):
            a, nl, no = R[(pose, 'all', '')], R[(pose, 'no_leaves', '')], R[(pose, 'nothing', '')]
            print('| %s | %s | %.1f | %.1f | %.1f | %.1f | %d | %d | %.2f | %d |' % (n, pose, g(a), g(nl), g(no), g(a) - g(nl), a['tris_leaves'] + a['tris_shrub'], a['calls_leaves'] + a['calls_shrub'], a['od_leaf'], a['veg_instances']))
print('\n## Per species in forest_off (frame P50 only - nothing; tris; od leaf)\n')
print('| run | species | only P50 | delta vs nothing | veg tris | od leaf |\n|---|---|---:|---:|---:|---:|')
for suf in ('max', 'low'):
    for v in 'ABC':
        n = 'tree-%s-%s' % (v, suf); R = rows(n); no = g(R[('forest_off', 'nothing', '')])
        for (pose, cfg, sp), r in R.items():
            if pose == 'forest_off' and cfg == 'only': print('| %s | %s | %.1f | %.1f | %d | %.2f |' % (n, sp, g(r), g(r) - no, r['veg_tris'], r['od_leaf']))
print('\n## Arboretum single tree (frame P50 all - nothing)\n')
print('| run | pose | delta | veg tris | veg calls |\n|---|---|---:|---:|---:|')
for suf in ('max', 'low'):
    for v in 'ABC':
        n = 'tree-%s-%s' % (v, suf); R = rows(n)
        for pose in ('arb_oak', 'arb_birch', 'arb_spruce', 'arb_pine'):
            if (pose, 'all', '') in R: print('| %s | %s | %.2f | %d | %d |' % (n, pose, g(R[(pose, 'all', '')]) - g(R[(pose, 'nothing', '')]), R[(pose, 'all', '')]['veg_tris'], R[(pose, 'all', '')]['veg_calls']))
print('\n## Grass (meadow, frame P50: all - nothing)\n')
print('| run | pose | all | nothing | delta | grass inst | grass tris | veg calls |\n|---|---|---:|---:|---:|---:|---:|---:|')
for n in ['grass-A-d1-medium', 'grass-G-d1-medium', 'grass-A-d2-medium', 'grass-G-d2-medium', 'grass-A-d2-ultra', 'grass-G-d2-ultra']:
    R = rows(n)
    for pose in ('meadow', 'meadow_down'):
        a, no = R[(pose, 'all', '')], R[(pose, 'nothing', '')]
        print('| %s | %s | %.1f | %.1f | %.1f | %d | %d | %d |' % (n, pose, g(a), g(no), g(a) - g(no), a['grass_instances'], a['grass_tris'], a['veg_calls']))
print('\n## Grass per species (meadow only - nothing)\n')
print('| run | species | delta | inst | tris |\n|---|---|---:|---:|---:|')
for n in ['grass-A-d1-medium', 'grass-G-d1-medium', 'grass-A-d2-medium', 'grass-G-d2-medium', 'grass-A-d2-ultra', 'grass-G-d2-ultra']:
    R = rows(n); no = g(R[('meadow', 'nothing', '')])
    for (pose, cfg, sp), r in R.items():
        if pose == 'meadow' and cfg == 'only': print('| %s | %s | %.1f | %d | %d |' % (n, sp, g(r) - no, r['veg_instances'] + r['grass_instances'], r['veg_tris'] + r['grass_tris']))
