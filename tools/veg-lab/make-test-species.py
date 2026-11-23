"""RG-230: copy one RG-191 species derivatives directory under a new id (a "changed species directory" for the veg.reload turnaround test).

Usage (plain python, Pillow lives in the user site-packages):
  python -X utf8 tools/veg-lab/make-test-species.py --src assets/thirdparty/polyhaven-tree_small_02/files/derivatives --id tree_small_02 \
      --new rg230_reload_red --out artifacts/veg-lab/species [--tint 1.6,0.5,0.5]
Writes <out>/<new>/<new>.json + renamed files and adds / replaces {id, kind, variant, dir} in <out>/index.json.
--remove <new> deletes that directory and its index entry again.
"""
import argparse
import json
import os
import shutil
import sys


def load_index(path):
    if not os.path.exists(path):
        return {"species": []}
    with open(path, encoding="utf-8") as f:
        d = json.load(f)
    return {"species": d} if isinstance(d, list) else d


def save_index(path, d):
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(d, f, indent=1)
        f.write("\n")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--src")
    ap.add_argument("--id")
    ap.add_argument("--new")
    ap.add_argument("--out", default="artifacts/veg-lab/species")
    ap.add_argument("--tint", default="", help="r,g,b multipliers for the foliage PNG (needs Pillow)")
    ap.add_argument("--remove", default="")
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    idx_path = os.path.join(a.out, "index.json")
    idx = load_index(idx_path)
    entries = idx.setdefault("species", [])
    if a.remove:
        shutil.rmtree(os.path.join(a.out, a.remove), ignore_errors=True)
        idx["species"] = [e for e in entries if e.get("id") != a.remove]
        save_index(idx_path, idx)
        print("removed", a.remove)
        return 0
    if not (a.src and a.id and a.new):
        ap.error("--src, --id and --new are required")
    dst = os.path.join(a.out, a.new)
    shutil.rmtree(dst, ignore_errors=True)
    os.makedirs(dst)
    for name in os.listdir(a.src):
        if not name.startswith(a.id):
            continue
        target = os.path.join(dst, a.new + name[len(a.id):])
        if name == a.id + ".json":
            with open(os.path.join(a.src, name), encoding="utf-8") as f:
                sc = json.load(f)
            sc["species"] = a.new
            with open(target, "w", encoding="utf-8", newline="\n") as f:
                json.dump(sc, f, indent=1)
            kind = sc.get("kind", "tree")
        else:
            shutil.copyfile(os.path.join(a.src, name), target)
    if a.tint:
        from PIL import Image  # user site-packages: run without -I
        mul = [float(v) for v in a.tint.split(",")]
        p = os.path.join(dst, a.new + "_foliage.png")
        im = Image.open(p).convert("RGBA")
        r, g, b, al = im.split()
        r = r.point(lambda v: min(255, int(v * mul[0])))
        g = g.point(lambda v: min(255, int(v * mul[1])))
        b = b.point(lambda v: min(255, int(v * mul[2])))
        Image.merge("RGBA", (r, g, b, al)).save(p)
    idx["species"] = [e for e in entries if e.get("id") != a.new]
    idx["species"].append({"id": a.new, "kind": "shrub" if kind == "plant" else kind, "variant": "", "dir": a.new})
    save_index(idx_path, idx)
    print("wrote", dst)
    return 0


if __name__ == "__main__":
    sys.exit(main())
