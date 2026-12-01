#!/usr/bin/env python3
"""Audit the What If memory layer (WI-054): duplicate rules, contradictions, dead paths, takeover bytes.

Registry: tools/knowledge/memory-rules.v1.json. Every rule has one owner (file + anchor); other files may
only point to it. The audit reports:
  (a) duplicates  - a block outside the owner that states the rule (matches all `signature` regexes) and is
                    longer than `pointer_max_chars` (a pointer is one short line);
  (b) contradictions - a `fact` regex yields two different values across the scanned files, or a
                    `contradicts` regex (a known opposite phrasing) appears anywhere;
  (c) dead paths  - a path cited in backticks in a `path_check` file that does not exist (registry
                    `path_exceptions` list the allowed ones, e.g. forbidden paths that must not exist);
  (d) takeover bytes - the size of what an orchestrator / worker reads at takeover.

Verdict: PASS (exit 0), FAIL (exit 1), INVALID RUN (exit 2): a missing registry or input file, an owner
anchor that is not found, or a signature that does not match its own owner means the audit cannot see its
subject - that is never a PASS.

Ideas (read in place, not copied): Zonio tools/audits/instruction-duplicate-audit.js (normalised blocks),
tools/maintenance/lint-instruction-links.js (backticked path existence).
"""
from __future__ import annotations

import argparse
import glob
import json
import os
import re
import sys
from pathlib import Path

DEFAULT_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_REGISTRY = "tools/knowledge/memory-rules.v1.json"
HEADING = re.compile(r"^(#{1,6})\s+(.*)$")
LIST_ITEM = re.compile(r"^\s*(?:[-*+]|\d+\.)\s+")
BACKTICK = re.compile(r"`([^`\n]+)`")
TEMPLATE_BITS = [
    (re.compile(r"<[^<>/]*>"), "*"),          # <worktree>, <name>, <job>
    (re.compile(r"\d+\.\.\d+"), "*"),          # gpt01..08
    (re.compile(r"(?<![A-Za-z])0?[xX]{2,3}(?![A-Za-z])"), "*"),  # WI-0xx, WI-xxx
    (re.compile(r"0N"), "*"),                  # worker-0N
]


class InvalidRun(Exception):
    pass


def read_text(path: Path) -> str:
    return path.read_text(encoding="utf-8-sig")


def split_blocks(text: str):
    """Yield (start_line, kind, text, heading_level). kind: heading|block. Frontmatter and code fences are skipped."""
    lines = text.splitlines()
    blocks = []
    cur, start, in_fence = [], 0, False
    i = 0
    if lines and lines[0].strip() == "---":  # YAML frontmatter
        for j in range(1, len(lines)):
            if lines[j].strip() == "---":
                i = j + 1
                break

    def flush():
        nonlocal cur
        if cur:
            blocks.append((start, "block", " ".join(s.strip() for s in cur), 0))
        cur = []

    for n in range(i, len(lines)):
        line = lines[n]
        if line.strip().startswith("```"):
            flush()
            in_fence = not in_fence
            continue
        if in_fence:
            continue
        m = HEADING.match(line)
        if m:
            flush()
            blocks.append((n + 1, "heading", m.group(2).strip(), len(m.group(1))))
            continue
        if not line.strip():
            flush()
            continue
        if line.lstrip().startswith("|"):  # every table row is its own block
            flush()
            blocks.append((n + 1, "block", line.strip(), 0))
            continue
        if LIST_ITEM.match(line) and cur:
            flush()
        if not cur:
            start = n + 1
        cur.append(line)
    flush()
    return blocks


def owner_section(blocks, anchor: str):
    """Blocks of the owner: a heading containing `anchor` up to the next heading of the same or higher level,
    otherwise the single block containing `anchor`."""
    for idx, (line, kind, text, level) in enumerate(blocks):
        if kind == "heading" and anchor in text:
            out = []
            for b in blocks[idx + 1:]:
                if b[1] == "heading" and b[3] <= level:
                    break
                out.append(b)
            return out
    return [b for b in blocks if b[1] == "block" and anchor in b[2]]


def compile_all(patterns, where):
    try:
        return [re.compile(p) for p in patterns]
    except re.error as exc:
        raise InvalidRun(f"bad regex in {where}: {exc}")


def load_registry(root: Path, registry_path: Path):
    if not registry_path.is_file():
        raise InvalidRun(f"registry missing: {registry_path}")
    try:
        reg = json.loads(read_text(registry_path))
    except json.JSONDecodeError as exc:
        raise InvalidRun(f"registry is not valid JSON: {exc}")
    for key in ("scan", "rules", "path_check", "takeover"):
        if key not in reg:
            raise InvalidRun(f"registry has no '{key}'")
    if not reg["rules"]:
        raise InvalidRun("registry has no rules")
    return reg


def expand_globs(root: Path, patterns):
    out = []
    for pat in patterns:
        hits = sorted(glob.glob(str(root / pat), recursive=True))
        if not hits and not any(ch in pat for ch in "*?["):
            raise InvalidRun(f"input file missing: {pat}")
        out.extend(Path(h) for h in hits if os.path.isfile(h))  # a wildcard may match nothing (optional files)
    seen, uniq = set(), []
    for p in out:
        if p not in seen:
            seen.add(p)
            uniq.append(p)
    return uniq


def rel(root: Path, path: Path) -> str:
    try:
        return path.resolve().relative_to(root.resolve()).as_posix()
    except ValueError:
        return path.as_posix()


def expand_braces(token: str):
    m = re.search(r"\{([^{}]*)\}", token)
    if not m:
        return [token]
    out = []
    for alt in m.group(1).split(","):
        out.extend(expand_braces(token[: m.start()] + alt + token[m.end():]))
    return out


def path_candidates(span: str):
    for tok in span.split():
        tok = tok.strip().rstrip(".,;:)").lstrip("(")
        if "/" not in tok or "://" in tok or tok.startswith("-") or tok.startswith("$"):
            continue
        if not re.match(r"^[\w.~<>{}*,:\-/+@]+$", tok):
            continue
        if tok.startswith("/") and not tok.startswith("//"):
            # POSIX absolute (/tmp, /dev/null) is a shell detail, not a repo path
            continue
        if not re.search(r"[A-Za-z]", tok) or re.search(r"[A-Z]-/", tok):
            continue  # ID lists such as PE-/INT-/C-
        yield tok


def path_exists(root: Path, base: Path, token: str) -> bool:
    for variant in expand_braces(token):
        pattern = variant
        for rx, rep in TEMPLATE_BITS:
            pattern = rx.sub(rep, pattern)
        if pattern.startswith("~"):
            pattern = str(Path.home()) + pattern[1:]
        candidates = [pattern] if re.match(r"^[A-Za-z]:[/\\]", pattern) or pattern.startswith(str(Path.home())) else [str(root / pattern), str(base / pattern)]
        ok = False
        for cand in candidates:
            if any(ch in cand for ch in "*?["):
                if glob.glob(cand.rstrip("/")):
                    ok = True
            elif os.path.exists(cand.rstrip("/")):
                ok = True
            if ok:
                break
        if not ok:
            return False
    return True


def audit(root: Path, registry_path: Path):
    reg = load_registry(root, registry_path)
    pointer_max = int(reg.get("pointer_max_chars", 300))
    scan_files = expand_globs(root, reg["scan"])
    texts = {}
    blocks = {}

    def get_blocks(path: Path):
        if path not in blocks:
            if not path.is_file():
                raise InvalidRun(f"input file missing: {rel(root, path)}")
            texts[path] = read_text(path)
            blocks[path] = split_blocks(texts[path])
        return blocks[path]

    duplicates, contradictions, warnings, rules_out = [], [], [], []
    for rule in reg["rules"]:
        rid = rule.get("id") or "?"
        if "#" not in rule.get("owner", ""):
            raise InvalidRun(f"rule {rid}: owner must be 'file#anchor'")
        owner_file, anchor = rule["owner"].split("#", 1)
        owner_path = root / owner_file
        sig = compile_all(rule.get("signature", []), f"rule {rid} signature")
        if not sig:
            raise InvalidRun(f"rule {rid}: empty signature")
        facts = [(f["name"], compile_all([f["regex"]], f"rule {rid} fact")[0]) for f in rule.get("facts", [])]
        contra = compile_all(rule.get("contradicts", []), f"rule {rid} contradicts")
        allowed = {a for a in rule.get("allowed_pointers", [])}
        own = owner_section(get_blocks(owner_path), anchor)
        if not own:
            raise InvalidRun(f"rule {rid}: anchor '{anchor}' not found in {owner_file}")
        own_text = " ".join(b[2] for b in own if b[1] == "block")
        missing = [p.pattern for p in sig if not p.search(own_text)]
        if missing:
            raise InvalidRun(f"rule {rid}: signature {missing} does not match its owner {rule['owner']} (the audit would not see the rule)")
        own_lines = {b[0] for b in own}
        values = {}
        copies = 0
        files = list(dict.fromkeys(scan_files + [owner_path]))
        for path in files:
            r = rel(root, path)
            for line, kind, text, _lvl in get_blocks(path):
                if kind != "block":
                    continue
                is_owner = path.resolve() == owner_path.resolve() and line in own_lines
                for rx in contra:
                    m = rx.search(text)
                    if m:
                        contradictions.append({"rule": rid, "kind": "contradicts-owner", "owner": rule["owner"],
                                               "at": f"{r}:{line}", "text": m.group(0)})
                if not all(p.search(text) for p in sig):
                    continue
                for name, rx in facts:
                    for m in rx.finditer(text):
                        v = (m.groupdict().get("v") or m.group(m.lastindex or 0)).strip().lower().replace(",", ".")
                        values.setdefault(name, {}).setdefault(v, []).append(f"{r}:{line}")
                if is_owner:
                    continue
                copies += 1
                if len(text) > pointer_max:
                    duplicates.append({"rule": rid, "owner": rule["owner"], "at": f"{r}:{line}", "chars": len(text),
                                       "excerpt": text[:160]})
                elif allowed and r not in allowed and path.resolve() != owner_path.resolve():
                    warnings.append({"rule": rid, "kind": "pointer-outside-allowed", "at": f"{r}:{line}"})
        for name, vals in values.items():
            if len(vals) > 1:
                contradictions.append({"rule": rid, "kind": "different-values", "fact": name, "owner": rule["owner"],
                                       "values": {k: v for k, v in sorted(vals.items())}})
        rules_out.append({"id": rid, "owner": rule["owner"], "mentions_outside_owner": copies})

    dead = []
    exceptions = compile_all([e["pattern"] for e in reg.get("path_exceptions", [])], "path_exceptions")
    checked = 0
    for path in expand_globs(root, reg["path_check"]):
        text = texts.get(path) or read_text(path)
        r = rel(root, path)
        in_fence = False
        for n, line in enumerate(text.splitlines(), 1):
            if line.strip().startswith("```"):
                in_fence = not in_fence
            for span in BACKTICK.findall(line):
                for tok in path_candidates(span):
                    if any(rx.search(tok) for rx in exceptions):
                        continue
                    checked += 1
                    if not path_exists(root, path.parent, tok):
                        dead.append({"at": f"{r}:{n}", "path": tok})

    takeover = {}
    for role, files in reg["takeover"].items():
        rows = []
        for f in files:
            p = root / f
            if not p.is_file():
                raise InvalidRun(f"takeover file missing: {f}")
            rows.append({"file": f, "bytes": p.stat().st_size})
        takeover[role] = {"files": rows, "total": sum(x["bytes"] for x in rows)}

    verdict = "FAIL" if (duplicates or contradictions or dead) else "PASS"
    return {"verdict": verdict, "root": str(root), "registry": rel(root, registry_path),
            "duplicates": duplicates, "contradictions": contradictions, "dead_paths": dead,
            "paths_checked": checked, "warnings": warnings, "rules": rules_out, "takeover": takeover}


def print_text(rep):
    print(f"memory-layer audit: {rep['verdict']}")
    if rep["verdict"] == "INVALID RUN":
        print(f"  reason: {rep['reason']}")
        return
    print(f"  rules {len(rep['rules'])}, duplicates {len(rep['duplicates'])}, contradictions {len(rep['contradictions'])}, "
          f"dead paths {len(rep['dead_paths'])} (of {rep['paths_checked']} checked), warnings {len(rep['warnings'])}")
    for d in rep["duplicates"]:
        print(f"  DUP  [{d['rule']}] {d['at']} ({d['chars']} chars) -> owner {d['owner']}: {d['excerpt'][:100]}")
    for c in rep["contradictions"]:
        if c["kind"] == "different-values":
            vals = "; ".join(f"{k!r} at {', '.join(v)}" for k, v in c["values"].items())
            print(f"  CONTRA [{c['rule']}] {c['fact']}: {vals}")
        else:
            print(f"  CONTRA [{c['rule']}] {c['at']}: '{c['text']}' contradicts {c['owner']}")
    for d in rep["dead_paths"]:
        print(f"  PATH {d['at']}: {d['path']}")
    for w in rep["warnings"]:
        print(f"  warn [{w['rule']}] {w['kind']} {w['at']}")
    print("  takeover bytes:")
    for role, t in rep["takeover"].items():
        print(f"    {role}: {t['total']} B = " + " + ".join(f"{x['file']} {x['bytes']}" for x in t["files"]))


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--root", default=str(DEFAULT_ROOT), help="repo root to audit (default: this checkout)")
    ap.add_argument("--registry", default=None, help=f"registry JSON (default: <root>/{DEFAULT_REGISTRY})")
    ap.add_argument("--json", action="store_true", help="print the full report as JSON")
    args = ap.parse_args(argv)
    root = Path(args.root).resolve()
    registry = Path(args.registry).resolve() if args.registry else root / DEFAULT_REGISTRY
    try:
        rep = audit(root, registry)
    except InvalidRun as exc:
        rep = {"verdict": "INVALID RUN", "reason": str(exc), "root": str(root)}
    if args.json:
        print(json.dumps(rep, ensure_ascii=False, indent=2))
    else:
        print_text(rep)
    return {"PASS": 0, "FAIL": 1}.get(rep["verdict"], 2)


if __name__ == "__main__":
    sys.exit(main())
