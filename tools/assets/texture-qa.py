#!/usr/bin/env python
"""texture-qa.py v1 (RG-147): QA checks 4.1..4.8 for one third-party texture asset. Doc: thirdparty-assets-pipeline.md section 4.

  python -X utf8 tools/assets/texture-qa.py <asset-folder> [--map role=path ...] [--convention opengl_y_up|directx_y_down]
                                            [--out qa.json] [--update-manifest]
Exit 0 = pass or flag, 2 = fail, 1 = usage/input error. Prints no raw metadata text. Run WITHOUT -I (Pillow lives in the user site).
"""
import datetime
import json
import os
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import qa_checks  # noqa: E402

VERSION = "1.0.0"


def main(argv):
    args = argv[1:]
    if not args or args[0].startswith("-"):
        print(__doc__)
        return 1
    folder = os.path.abspath(args[0])
    over, conv, out, update = {}, None, None, False
    i = 1
    while i < len(args):
        a = args[i]
        if a == "--map" and i + 1 < len(args) and "=" in args[i + 1]:
            r, _, p = args[i + 1].partition("=")
            over[r] = p
            i += 2
        elif a == "--convention" and i + 1 < len(args):
            conv, i = args[i + 1], i + 2
        elif a == "--out" and i + 1 < len(args):
            out, i = args[i + 1], i + 2
        elif a == "--update-manifest":
            update, i = True, i + 1
        else:
            print("unknown argument: %s" % a, file=sys.stderr)
            return 1
    mpath = os.path.join(folder, "manifest.json")
    manifest = json.load(open(mpath, encoding="utf-8")) if os.path.isfile(mpath) else {}
    mat = manifest.get("material", {})
    files = {f.get("path"): f for f in manifest.get("files", []) if isinstance(f, dict)}
    maps, entries = {}, {}
    for role, rel in mat.get("maps", {}).items():
        maps[role] = os.path.join(folder, *rel.split("/"))
        entries[role] = files.get(rel)
    for role, p in over.items():
        maps[role] = p
        entries[role] = None
    missing = [r for r in ("albedo", "normal") if r not in maps] + [r for r, p in maps.items() if not os.path.isfile(p)]
    if missing:
        print("missing maps: %s" % missing, file=sys.stderr)
        return 1
    t0 = time.time()
    checks = qa_checks.run_checks(maps, conv or mat.get("normal_convention"), entries)
    secs = time.time() - t0
    res = qa_checks.overall(checks)
    doc = {"tool": "texture-qa.py", "version": VERSION, "run_on": datetime.date.today().isoformat(), "result": res,
           "seconds": round(secs, 1), "maps": sorted(maps), "checks": checks}
    outp = out or os.path.join(folder, "qa.json")
    with open(outp, "w", encoding="utf-8", newline="\n") as fh:
        json.dump(doc, fh, indent=2, ensure_ascii=True)
        fh.write("\n")
    print("QA %s: %s in %.1f s" % (os.path.basename(folder), res.upper(), secs))
    for c in checks:
        v = c["value"]
        short = json.dumps(v, separators=(",", ":")) if not isinstance(v, str) else v
        print("  %-26s %-4s %s%s" % (c["id"], c["status"], short[:150], ("  <- " + c["note"]) if c["note"] else ""))
    if update and manifest:
        manifest["qa"] = {"tool": doc["tool"], "version": VERSION, "run_on": doc["run_on"], "result": res,
                          "checks": [{k: c[k] for k in ("id", "value", "threshold", "status")} for c in checks]}
        with open(mpath, "w", encoding="utf-8", newline="\n") as fh:
            json.dump(manifest, fh, indent=2, ensure_ascii=True)
            fh.write("\n")
    return 2 if res == "fail" else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
