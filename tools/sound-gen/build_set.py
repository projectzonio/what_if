"""RG-079: builds the NRV6 sample set as one FSB5 bank the RG-035 mixer reads unchanged (`--audio-bank <file>`).
One command:  python -X utf8 -I tools/sound-gen/build_set.py            (writes assets/original/sound/nrv6/ and PROVENANCE.json)
Names follow the mixer's rule <engine>_<eng|int>_<on|off>_<rpm> plus Common_vehicle_* and common_exhaust_pop_* (see NightRacer.Audio.CarSamples)."""
import hashlib, json, os, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import engine_synth as es
from fsb5_write import write_fsb5

ROOT = os.path.dirname(os.path.dirname(HERE))
OUT = os.path.join(ROOT, "assets", "original", "sound", "nrv6")
RPMS = [900] + list(range(1500, 7801, 500)) + [7800]
RPMS = sorted(set(RPMS))


def to_pcm(x, gain):
    return [max(-32767, min(32767, int(round(v * gain * 32767)))) for v in x]


def peak(xs):
    return max(max(abs(v) for v in x) for x in xs)


def main():
    t0 = time.time()
    engine = {}
    for view in ("ext", "int"):
        for on in (True, False):
            for rpm in RPMS:
                engine[(view, on, rpm)] = es.render_engine(rpm, 1.0 if on else 0.0, view)
    # one global gain per group keeps rpm- and load-dependent loudness (the mixer does the same, see CarSamples.GainFor)
    g_ext = 0.80 / peak([v for (view, _, _), v in engine.items() if view == "ext"])
    g_int = 0.80 / peak([v for (view, _, _), v in engine.items() if view == "int"])
    items = []
    for (view, on, rpm), x in sorted(engine.items(), key=lambda kv: (kv[0][0], not kv[0][1], kv[0][2])):
        name = "%s_%s_%s_%d" % (es.EngineModel.engine_id, "eng" if view == "ext" else "int", "on" if on else "off", rpm)
        items.append((name, es.SR, 1, to_pcm(x, g_ext if view == "ext" else g_int)))
    skid = es.render_skid()
    items.append(("Common_vehicle_TV_skid_2", es.SR, 1, to_pcm(skid, 0.6 / peak([skid]))))
    ev = {"Common_vehicle_Revlimit": es.render_revlimit(), "Common_vehicle_ext_gearup": es.render_gear(True), "Common_vehicle_ext_geardn": es.render_gear(False)}
    for k in range(4):
        ev["common_exhaust_pop_%d" % (7 + k)] = es.render_pop(k)
    g_ev = 0.8 / peak(list(ev.values()))
    for name, x in ev.items():
        items.append((name, es.SR, 1, to_pcm(x, g_ev)))
    blob = write_fsb5(items)
    os.makedirs(OUT, exist_ok=True)
    bank = os.path.join(OUT, "nrv6.bank")
    with open(bank, "wb") as f:
        f.write(blob)
    sha = hashlib.sha256(blob).hexdigest()
    prov = {
        "schema_version": 1,
        "asset_id": "nrv6-engine-sound",
        "title": "NightRacer original synthetic engine sound set NRV6 (RG-079)",
        "author": "Claude Sonnet 5.5 (agent claude) for the NightRacer owner, ticket RG-079",
        "origin": "original",
        "tools": ["Python 3.%d (standard library only: math, struct, hashlib, json)" % sys.version_info.minor,
                  "tools/sound-gen/engine_synth.py", "tools/sound-gen/fsb5_write.py", "tools/sound-gen/build_set.py"],
        "command": "python -X utf8 -I tools/sound-gen/build_set.py",
        "parameters": {"sample_rate": es.SR, "engine": es.EngineModel.engine_id, "rpm_steps": RPMS, "layers": ["eng_on", "eng_off", "int_on", "int_off"],
                       "loop_seconds": 1.0, "cylinders": es.EngineModel.cylinders, "pipe_ms": list(es.EngineModel.pipe_ms),
                       "muffler_peaks_hz_q_db": [list(m) for m in es.EngineModel.muffler], "seed_rule": "xorshift32, seed = 1000*seed + rpm"},
        "outputs": [{"file": "nrv6.bank", "bytes": len(blob), "sha256": sha, "samples": len(items)}],
        "third_party_inputs": [],
        "ideas_only": ["firing pulses through exhaust delays and resonances is the textbook model also used by open-source engine synthesizers (for example "
                       "DasEtwas/enginesound, MIT); no code, parameters or sounds were copied from any of them or from any recording"],
        "reference_use": "The local NSX bank was used only to MEASURE spectral distance after generation (tools/sound-gen/compare.py); no parameter was fitted to it.",
        "ml_model": False,
        "rights_note": "Everything is computed from the source files above. Depends only on the owner's personal, noncommercial NightRacer purpose; it does not license any third-party asset.",
    }
    with open(os.path.join(OUT, "PROVENANCE.json"), "w", newline="\n") as f:
        json.dump(prov, f, indent=2)
        f.write("\n")
    print("wrote %s: %d samples, %d bytes, sha256 %s, %.1f s" % (bank, len(items), len(blob), sha, time.time() - t0))


if __name__ == "__main__":
    main()
