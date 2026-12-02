"""RG-121 scope 5: which wiki pages (and their neighbours) must a worker read for the files a brief owns?

    python -X utf8 tools/knowledge/brief-graph-check.py <brief.md | RG-0xx> [--strict] [--all]

Reads the brief's `### Exact write ownership` section (heading matched by PREFIX, so `... (draft)` works),
takes the owned paths (bullets with backticked tokens or plain paths; `Read-only` bullets/blocks are skipped
unless --all), and for each path prints, from the wiki files themselves (no index needed):
  - direction C: the wiki pages whose `sources:` cover the path,
  - direction B: the pages those link to / are linked from,
  - `MISSING` when no wiki page covers the path (an owned path with no page is a gap, not an exemption).
Evidence paths (agent_pool/**, *.meta, manual-tests) are listed as `evidence` and not counted.
The output is a Markdown block the orchestrator pastes into the brief (section "Knowledge pointers").
--strict: exit 1 when any counted path is MISSING."""
import fnmatch, glob, hashlib, json, os, re, subprocess, sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
MAX_IMPACT_ITEMS = 15  # návrh, nezměřeno (WI-069)
CODE_GRAPH_REL = "artifacts/knowledge/latest-code-graph.json"
REVIEWS_REL = "agent_pool/shared/reviews"
FOLLOW_UPS_REL = "agent_pool/shared/follow-ups.md"
GENERIC_BASENAMES = {"readme.md", "skill.md", "program.cs", "__init__.py", "index.md", "log.md"}


def read_pages():
    pages = {}
    for p in glob.glob(os.path.join(ROOT, "wiki", "**", "*.md"), recursive=True):
        rel = os.path.relpath(p, ROOT).replace("\\", "/")
        if rel in ("wiki/index.md", "wiki/log.md"):
            continue
        t = open(p, encoding="utf-8").read()
        m = re.match(r"---\r?\n(.*?)\r?\n---\r?\n(.*)", t, re.S)
        fm, body = (m.group(1), m.group(2)) if m else ("", t)

        def lst(key):
            sm = re.search(r"^%s:\s*\r?\n((?:\s+-\s.*\r?\n?)+)" % key, fm + "\n", re.M)
            return [re.sub(r"^\s+-\s*", "", l).strip().strip("'\"") for l in sm.group(1).splitlines() if l.strip()] if sm else []

        st = re.search(r"^status:\s*(\S+)", fm, re.M)
        pages[rel] = {"slug": os.path.basename(rel)[:-3], "aliases": [a.lower() for a in lst("aliases")], "sources": lst("sources"),
                      "links": [l.split("|")[0].strip() for l in re.findall(r"\[\[([^\]]+)\]\]", body)],
                      "status": st.group(1) if st else "-"}
    return pages


def resolve(pages, name):
    n = name.lower()
    for p, d in pages.items():
        if d["slug"].lower() == n or n in d["aliases"]:
            return p
    return None


def brief_path(arg):
    if os.path.isfile(arg):
        return arg
    cand = os.path.join(ROOT, "agent_pool", "shared", "briefs", arg + ".md")
    if os.path.isfile(cand):
        return cand
    sys.exit(f"brief not found: {arg}")


def parse_ownership(path, include_ro):
    with open(path, encoding="utf-8") as fh:
        txt = fh.read()
    m = re.search(r"^### Exact write ownership[^\n]*\n(.*?)(?=^#{1,3} |\Z)", txt, re.S | re.M)
    if not m:
        sys.exit(f"{path}: no '### Exact write ownership' section")
    owned, in_ro = [], False
    for line in m.group(1).splitlines():
        s = line.strip()
        if re.match(r"^(-\s*)?Read-only", s):
            in_ro = True
            if not include_ro:
                continue
        elif re.match(r"^-\s*(New|Owned|Own|Also allowed)", s):
            in_ro = False
        elif re.match(r"^-\s*worker evidence", s):
            owned.append("agent_pool/agents/claude/outbox/")  # evidence
            continue
        if in_ro and not include_ro:
            continue
        if not s.startswith("-") and not (in_ro and include_ro):
            continue
        toks = re.findall(r"`([^`]+)`", s)
        if not toks:
            body = re.sub(r"^-\s*", "", s)
            body = re.sub(r"\s*\(new.*$", "", body)
            toks = [body] if body and " " not in body else []
        for tk in toks:
            if "/" in tk or "." in tk:
                owned.append(tk)
    seen, out = set(), []
    for tk in owned:
        if tk not in seen:
            seen.add(tk)
            out.append(tk)
    return out


def norm(p, tracked):
    p = p.replace("\\", "/")
    if p.startswith("Assets/") or p.startswith("ProjectSettings/"):
        p = "engine-unity/WhatIf/" + p
    p = re.sub(r"\*\*?$", "", p).replace("*", "").rstrip("/")
    if "/" not in p:  # bare file name: any directory
        hits = [t for t in tracked if t.endswith("/" + p) or t == p]
        if len(hits) == 1:
            return hits[0], True
    return p, False


def covers(src, q, bare):
    s = src.replace("\\", "/").rstrip("/")
    if bare:
        return s == q
    return q == s or q.startswith(s + "/") or s.startswith(q)


def is_evidence(p):
    return p.startswith("agent_pool/") or p.endswith(".meta") or p.startswith("worker evidence") or p == ".meta"


def shown(path):
    try:
        return os.path.relpath(path, ROOT).replace("\\", "/")
    except ValueError:  # other drive (Windows)
        return path.replace("\\", "/")


def _glob_to_regex(pat):
    parts = []
    i = 0
    while i < len(pat):
        if pat[i:i + 2] == "**":
            if i + 2 < len(pat) and pat[i + 2] == "/":
                parts.append("(?:.*/)?")
                i += 3
            else:
                parts.append(".*")
                i += 2
        elif pat[i] == "*":
            parts.append("[^/]*")
            i += 1
        elif pat[i] == "?":
            parts.append("[^/]")
            i += 1
        else:
            parts.append(re.escape(pat[i]))
            i += 1
    return re.compile("^" + "".join(parts) + "$")


def expand_owned_paths(raw_paths, tracked):
    owned_files = set()
    search_terms = set()
    has_cs = False
    for raw in raw_paths:
        if is_evidence(raw):
            continue
        p = raw.replace("\\", "/")
        if p.startswith("Assets/") or p.startswith("ProjectSettings/"):
            p = "engine-unity/WhatIf/" + p
        if p.endswith(".cs"):
            has_cs = True
        if "*" in p or "?" in p:
            rx = _glob_to_regex(p)
            matched = [t for t in tracked if rx.match(t)]
            owned_files.update(matched)
            prefix = re.split(r"[*?]", p, maxsplit=1)[0].rstrip("/")
            if prefix:
                search_terms.add(prefix + "/" if "/" in p else prefix)
        elif "/" not in p:
            hits = [t for t in tracked if t == p or t.endswith("/" + p)]
            owned_files.update(hits)
            if p.lower() not in GENERIC_BASENAMES:
                search_terms.add(p)
        else:
            if p in tracked:
                owned_files.add(p)
            else:
                owned_files.add(p)
            search_terms.add(p)
            base = os.path.basename(p)
            if base and base.lower() not in GENERIC_BASENAMES:
                search_terms.add(base)
    for f in owned_files:
        if f.endswith(".cs"):
            has_cs = True
        base = os.path.basename(f)
        if base and base.lower() not in GENERIC_BASENAMES:
            search_terms.add(base)
    return sorted(owned_files), sorted(search_terms), has_cs


def load_code_graph(root=ROOT, graph_path=None, owned_files=()):
    gp = graph_path or os.path.join(root, CODE_GRAPH_REL)
    if not os.path.isfile(gp):
        return None, "missing"
    try:
        with open(gp, encoding="utf-8") as fh:
            graph = json.load(fh)
    except Exception:
        return None, "missing"
    files_meta = graph.get("files") or {}
    for rel_file, meta in files_meta.items():
        abs_file = os.path.join(root, rel_file)
        if not os.path.isfile(abs_file):
            return graph, "stale"
        try:
            with open(abs_file, encoding="utf-8") as fh:
                text = fh.read()
        except OSError:
            return graph, "stale"
        if text.startswith("\ufeff"):
            text = text[1:]
        digest = hashlib.sha256(text.encode("utf-8")).hexdigest()
        if digest != meta.get("sha256"):
            return graph, "stale"
    for f in owned_files:
        if f.endswith(".cs") and os.path.isfile(os.path.join(root, f)) and f not in files_meta:
            return graph, "stale"
    return graph, "fresh"


def _symbol_namespaces(symbols):
    types_by_file = {}
    type_kinds = {"class", "struct", "interface", "enum", "record"}
    for s in symbols:
        if s.get("kind") in type_kinds or "#type:" in (s.get("id") or ""):
            types_by_file.setdefault(s.get("file"), set()).add(s.get("qname") or "")
    out = {}
    for s in symbols:
        qname = s.get("qname") or ""
        if "." not in qname:
            out[s["id"]] = ""
            continue
        is_type = s.get("kind") in type_kinds or "#type:" in (s.get("id") or "")
        type_qname = qname if is_type else qname.rsplit(".", 1)[0]
        ftypes = types_by_file.get(s.get("file"), set())
        prefix = type_qname.rsplit(".", 1)[0] if "." in type_qname else ""
        while prefix and prefix in ftypes:
            prefix = prefix.rsplit(".", 1)[0] if "." in prefix else ""
        out[s["id"]] = prefix
    return out


def _caller_references_ns(caller_file, ns, root, file_cache, ns_cache):
    if not ns:
        return False
    key = (caller_file, ns)
    if key in ns_cache:
        return ns_cache[key]
    if caller_file not in file_cache:
        abs_path = os.path.join(root, caller_file)
        try:
            with open(abs_path, encoding="utf-8", errors="replace") as fh:
                file_cache[caller_file] = fh.read()
        except OSError:
            file_cache[caller_file] = ""
    text = file_cache[caller_file]
    if not text:
        ns_cache[key] = False
        return False
    esc = re.escape(ns)
    hit = bool(
        re.search(rf"\busing\s+{esc}\s*;", text)
        or re.search(rf"\bnamespace\s+{esc}(?![A-Za-z0-9_])", text)
        or re.search(rf"(?<![A-Za-z0-9_.]){esc}\.", text)
    )
    ns_cache[key] = hit
    return hit


def _project_dir(path):
    parts = [p for p in path.replace("\\", "/").split("/") if p]
    if len(parts) >= 3:
        return tuple(parts[:2])
    if len(parts) == 2:
        return (parts[0],)
    return ()


def _same_project_dir(caller_file, target_file):
    c_dir = _project_dir(caller_file)
    t_dir = _project_dir(target_file)
    return bool(c_dir and c_dir == t_dir)


def find_cs_callers(graph, owned_set, limit=MAX_IMPACT_ITEMS, root=ROOT, return_ambiguous=False):
    symbols = graph.get("symbols", [])
    owned_syms = {s["id"]: s for s in symbols if s.get("file") in owned_set}
    if not owned_syms:
        return ([], 0, 0) if return_ambiguous else ([], 0)
    sym_ns = _symbol_namespaces(symbols)
    file_cache = {}
    ns_cache = {}
    by_caller = {}
    ambiguous_files = set()
    for edge in graph.get("edges", []):
        caller_file = edge.get("file")
        if not caller_file or caller_file in owned_set:
            continue
        raw_to = edge.get("to") or []
        targets = [tid for tid in raw_to if tid in owned_syms]
        if not targets:
            continue
        all_owned = len(targets) == len(raw_to)
        matched_targets = []
        for tid in targets:
            ns = sym_ns.get(tid, "")
            if ns:
                if _caller_references_ns(caller_file, ns, root, file_cache, ns_cache):
                    matched_targets.append(tid)
            elif all_owned and _same_project_dir(caller_file, owned_syms[tid].get("file", "")):
                matched_targets.append(tid)
        if not matched_targets:
            ambiguous_files.add(caller_file)
            continue
        entry = by_caller.setdefault(caller_file, {"count": 0, "lines": set(), "syms": set()})
        entry["count"] += 1
        if edge.get("line") is not None:
            entry["lines"].add(int(edge["line"]))
        for tid in matched_targets:
            entry["syms"].add(owned_syms[tid].get("qname") or owned_syms[tid].get("name"))
    ranked = sorted(by_caller.items(), key=lambda kv: (-kv[1]["count"], kv[0]))
    ambiguous_only = len(ambiguous_files - set(by_caller))
    if return_ambiguous:
        return ranked[:limit], len(ranked), ambiguous_only
    return ranked[:limit], len(ranked)


def _term_regexes(search_terms):
    out = []
    for term in sorted(search_terms, key=lambda t: (-len(t), t)):
        if not term:
            continue
        if term.endswith("/"):
            rx = re.compile(r"(?<![A-Za-z0-9_./-])" + re.escape(term))
        else:
            rx = re.compile(r"(?<![A-Za-z0-9_./-])" + re.escape(term) + r"(?![A-Za-z0-9_.-])")
        out.append((term, rx))
    return out


def find_review_mentions(search_terms, root=ROOT, reviews_dir=None, limit=MAX_IMPACT_ITEMS):
    rdir = reviews_dir or os.path.join(root, REVIEWS_REL)
    if not os.path.isdir(rdir) or not search_terms:
        return [], 0
    regexes = _term_regexes(search_terms)
    hits = []
    for path in sorted(glob.glob(os.path.join(rdir, "*.md")), reverse=True):
        ticket_id = os.path.splitext(os.path.basename(path))[0]
        try:
            rel_path = os.path.relpath(path, root).replace("\\", "/")
        except ValueError:
            rel_path = path.replace("\\", "/")
        with open(path, encoding="utf-8", errors="replace") as fh:
            lines = fh.read().splitlines()
        matched_line = None
        matched_term = None
        for idx, line in enumerate(lines, 1):
            for term, rx in regexes:
                if rx.search(line):
                    matched_line = idx
                    matched_term = term
                    break
            if matched_line is not None:
                break
        if matched_line is not None:
            hits.append((ticket_id, rel_path, matched_line, matched_term))
    return hits[:limit], len(hits)


def find_followup_mentions(search_terms, root=ROOT, followups_path=None, limit=MAX_IMPACT_ITEMS):
    fpath = followups_path or os.path.join(root, FOLLOW_UPS_REL)
    if not os.path.isfile(fpath) or not search_terms:
        return [], 0
    regexes = _term_regexes(search_terms)
    try:
        rel_path = os.path.relpath(fpath, root).replace("\\", "/")
    except ValueError:
        rel_path = fpath.replace("\\", "/")
    with open(fpath, encoding="utf-8", errors="replace") as fh:
        lines = fh.read().splitlines()
    hits = []
    for idx, line in enumerate(lines, 1):
        if not line.startswith("- ") or re.match(r"^- \[[xX]\]", line):
            continue
        for term, rx in regexes:
            if rx.search(line):
                snippet = line[2:].strip()
                if len(snippet) > 140:
                    snippet = snippet[:137] + "..."
                hits.append((rel_path, idx, snippet))
                break
    return hits[:limit], len(hits)


def build_impact_section(brief, root=ROOT, tracked=None, include_ro=False, graph_path=None, reviews_dir=None, followups_path=None):
    if tracked is None:
        tracked = subprocess.run(["git", "ls-files"], cwd=root, capture_output=True, text=True, encoding="utf-8").stdout.split()
    raw_paths = parse_ownership(brief, include_ro)
    owned_files, search_terms, has_cs = expand_owned_paths(raw_paths, tracked)
    owned_set = set(owned_files)
    lines = ["### Impact (deterministic callers, reviews, open follow-ups)", ""]

    if not has_cs:
        lines.append("- C# code graph: kódový graf pro tento jazyk/cesty neexistuje (`code-graph-cs.js` pokrývá jen C#).")
    else:
        graph, status = load_code_graph(root=root, graph_path=graph_path, owned_files=owned_files)
        if status == "missing":
            lines.append(f"- C# code graph: **MISSING** (`{CODE_GRAPH_REL}` chybí — spusť `node tools/knowledge/code-graph-cs.js --build`).")
        else:
            if status == "stale":
                lines.append(f"- C# code graph: **STALE** (`{CODE_GRAPH_REL}` je zastaralý proti zdrojům — spusť `node tools/knowledge/code-graph-cs.js --build`).")
            callers, total_callers, ambiguous_count = find_cs_callers(
                graph, owned_set, limit=MAX_IMPACT_ITEMS, root=root, return_ambiguous=True
            )
            if not callers:
                lines.append("- C# volající mimo ownership: žádní lexikální volající v grafu (klient může komunikovat přes HTTP/WS nebo reflexi, což graf nevidí).")
            else:
                lines.append(f"- C# volající mimo ownership (top {len(callers)} z {total_callers} souborů):")
                for caller_file, info in callers:
                    first_line = min(info["lines"]) if info["lines"] else 1
                    syms_preview = ", ".join(sorted(info["syms"])[:3])
                    if len(info["syms"]) > 3:
                        syms_preview += ", ..."
                    lines.append(f"  - `{caller_file}:{first_line}` ({info['count']} hran -> {syms_preview})")
            if ambiguous_count:
                lines.append(f"- {ambiguous_count} souborů se shodou jména (víceznačné, nevypsáno).")
        lines.append("- Poznámka: C# graf je lexikální (Unity/Godot callbacky, reflexe/AssemblyLoadContext, delegáty/eventy, HTTP/WS a ne-C# jazyky nejsou hrany).")

    rev_hits, rev_total = find_review_mentions(search_terms, root=root, reviews_dir=reviews_dir, limit=MAX_IMPACT_ITEMS)
    if not rev_hits:
        lines.append("- Související `reviews/*.md`: žádné zmínky.")
    else:
        lines.append(f"- Související `reviews/*.md` ({len(rev_hits)} z {rev_total}):")
        for ticket_id, rel_path, ln, term in rev_hits:
            lines.append(f"  - `{rel_path}:{ln}` ({ticket_id}) — `{term}`")

    fu_hits, fu_total = find_followup_mentions(search_terms, root=root, followups_path=followups_path, limit=MAX_IMPACT_ITEMS)
    if not fu_hits:
        lines.append("- Otevřené položky `follow-ups.md`: žádné zmínky.")
    else:
        lines.append(f"- Otevřené položky `follow-ups.md` ({len(fu_hits)} z {fu_total}):")
        for rel_path, ln, snippet in fu_hits:
            lines.append(f"  - `{rel_path}:{ln}` — {snippet}")

    return "\n".join(lines)


def main():
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    if not args:
        sys.exit(__doc__)
    brief = brief_path(args[0])
    tracked = subprocess.run(["git", "ls-files"], cwd=ROOT, capture_output=True, text=True, encoding="utf-8").stdout.split()
    include_ro = "--all" in sys.argv
    if "--impact-only" in sys.argv:
        print(build_impact_section(brief, root=ROOT, tracked=tracked, include_ro=include_ro))
        return
    pages = read_pages()
    back = {p: [] for p in pages}
    outl = {}
    for p, d in pages.items():
        outl[p] = sorted({resolve(pages, l) for l in d["links"]} - {None, p})
        for q in outl[p]:
            back[q].append(p)
    paths = parse_ownership(brief, include_ro)
    missing, counted = [], 0
    lines = [f"### Knowledge pointers (generated by `tools/knowledge/brief-graph-check.py` from `{shown(brief)}`)", ""]
    pages_all, evidence = {}, []
    for raw in paths:
        if is_evidence(raw):
            evidence.append(raw)
            continue
        q, bare = norm(raw, tracked)
        counted += 1
        hit = [p for p, d in pages.items() if any(covers(s, q, bare) for s in d["sources"])]
        if not hit:
            missing.append(raw)
            lines.append(f"- `{raw}` — **MISSING**: no wiki page lists a covering `sources:` entry. Write one or say in the brief that none exists.")
            continue
        for h in hit:
            pages_all.setdefault(h, set()).add(raw)
        lines.append(f"- `{raw}` — " + ", ".join(f"`{h}`" + (" (provisional)" if pages[h]["status"] == "provisional" else "") for h in sorted(hit)))
    nb = {}
    for h in pages_all:
        for n in outl[h] + back[h]:
            if n not in pages_all:
                nb.setdefault(n, set()).add(h)
    lines += ["", "Read first (wiki pages covering the owned paths): " + (", ".join(f"`{h}`" for h in sorted(pages_all)) or "none"), ""]
    if nb:
        lines.append("Graph neighbours (linked from or to those pages; read when the change crosses the boundary): " +
                     ", ".join(f"`{n}`" for n in sorted(nb, key=lambda n: (-len(nb[n]), n))[:8]))
        lines.append("")
    # Read-only paths are not owned, but a worker calls their API: the page that documents them is a dependency too.
    ro = [x for x in parse_ownership(brief, True) if x not in paths and not is_evidence(x)]
    ro_lines = []
    for raw in ro:
        q, bare = norm(raw, tracked)
        hit = [p for p, d in pages.items() if any(covers(s, q, bare) for s in d["sources"])]
        if hit and not all(h in pages_all for h in hit):
            ro_lines.append(f"`{raw}` — " + (", ".join(f"`{h}`" for h in sorted(hit)) if len(hit) <= 4 else f"{len(hit)} pages (broad glob, query `rag-query.js` for the part you call)"))
    if ro_lines:
        lines.append("Read-only dependencies with a wiki page (read the page before calling their API): " + "; ".join(ro_lines))
        lines.append("")
    if evidence:
        lines.append(f"Evidence paths, not checked: {len(evidence)}.")
    lines.append(f"Coverage: {counted - len(missing)}/{counted} owned paths have a wiki page" + (f"; MISSING: {', '.join(f'`{m}`' for m in missing)}" if missing else "") + ".")
    lines.append("")
    lines.append(build_impact_section(brief, root=ROOT, tracked=tracked, include_ro=include_ro))
    print("\n".join(lines))
    if "--strict" in sys.argv and missing:
        sys.exit(1)



if __name__ == "__main__":
    main()
