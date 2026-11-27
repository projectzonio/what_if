"""RG-079: MEASUREMENT of the spectral distance between the generated set and a local reference bank. No fitting: nothing here feeds back into the generator.
The reference (the local NSX bank, ADR-023) is read in place and never copied; only numbers are written, to artifacts/rg079/ (git-ignored).
Usage: python -X utf8 -I tools/sound-gen/compare.py <reference.bank> [--engine C30A]"""
import json, math, os, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import spectra
from fsb5_write import read_fsb5

ROOT = os.path.dirname(os.path.dirname(HERE))


def load(path, engine):
    with open(path, "rb") as f:
        items = read_fsb5(f.read())
    sets = {}
    for name, rate, ch, pcm in items:
        p = name.split("_")
        if len(p) == 4 and p[0] == engine and p[1] in ("eng", "int") and p[2] in ("on", "off") and p[3].isdigit():
            if ch == 2:
                pcm = [(pcm[i] + pcm[i + 1]) / 2 for i in range(0, len(pcm), 2)]
            sets[(p[1], p[2], int(p[3]))] = ([v / 32768.0 for v in pcm], rate)
    return sets


def main():
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    eng = sys.argv[sys.argv.index("--engine") + 1] if "--engine" in sys.argv else "C30A"
    if eng in args:
        args.remove(eng)
    ref = load(args[0], eng)
    new = load(os.path.join(ROOT, "assets", "original", "sound", "nrv6", "nrv6.bank"), "NRV6")
    refr = {}
    for k in ref:
        refr.setdefault((k[0], k[1]), []).append(k[2])
    rows = []
    for (view, load_, rpm), (x, rate) in sorted(new.items(), key=lambda kv: (kv[0][0], kv[0][1], kv[0][2])):
        if (view, load_) not in refr:
            continue
        near = min(refr[(view, load_)], key=lambda r: abs(r - rpm))
        if abs(near - rpm) > 400:
            continue
        rx, rrate = ref[(view, load_, near)]
        a, b = spectra.band_db(x, rate), spectra.band_db(rx, rrate)
        lvl_a = 20 * math.log10(math.sqrt(sum(v * v for v in x) / len(x)) + 1e-9)
        lvl_b = 20 * math.log10(math.sqrt(sum(v * v for v in rx) / len(rx)) + 1e-9)
        sa = [v - sum(a) / len(a) for v in a]
        sb = [v - sum(b) / len(b) for v in b]
        shape = math.sqrt(sum((p - q) ** 2 for p, q in zip(sa, sb)) / len(sa))
        rows.append({"view": view, "load": load_, "rpm": rpm, "ref_rpm": near, "level_db": round(lvl_a, 1), "ref_level_db": round(lvl_b, 1),
                     "shape_rms_db": round(shape, 2), "band_db_diff": [round(p - q - (lvl_a - lvl_b), 1) for p, q in zip(a, b)]})
    groups = {}
    for r in rows:
        g = "low(<3000)" if r["rpm"] < 3000 else ("mid(3000-5500)" if r["rpm"] < 5500 else "high(>5500)")
        groups.setdefault((r["view"], r["load"], g), []).append(r["shape_rms_db"])
    out = {"reference": os.path.basename(args[0]), "engine": eng, "bands_hz": spectra.BANDS, "rows": rows,
           "group_mean_shape_rms_db": {"%s/%s/%s" % k: round(sum(v) / len(v), 2) for k, v in sorted(groups.items())}}
    d = os.path.join(ROOT, "artifacts", "rg079")
    os.makedirs(d, exist_ok=True)
    with open(os.path.join(d, "compare.json"), "w", newline="\n") as f:
        json.dump(out, f, indent=1)
    print("bands (Hz):", spectra.BANDS)
    for r in rows:
        if r["view"] == "eng":
            print("%s %-3s %5d vs %5d  level %6.1f / %6.1f dB  shape %5.2f dB  band diff %s" % (r["view"], r["load"], r["rpm"], r["ref_rpm"], r["level_db"], r["ref_level_db"], r["shape_rms_db"], r["band_db_diff"]))
    print(json.dumps(out["group_mean_shape_rms_db"], indent=1))


if __name__ == "__main__":
    main()
