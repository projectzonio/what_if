"""Generate a worker / reviewer prompt file from agent_pool/shared/prompts/*.md and a brief's "Prepared handoff" .

  python -X utf8 -I tools/review/make-prompt.py start WI-006 [--ask "..."] [--parallel "..."] [--print]
  python -X utf8 -I tools/review/make-prompt.py rework WI-006
  python -X utf8 -I tools/review/make-prompt.py review WI-006

Writes agent_pool/shared/prompts/WI-0xx.md (start) / WI-0xx-rework.md / WI-0xx-review.md. Placeholders: $ticket $brief $worktree $ask_user $parallel_note.
The worktree comes from the brief's "Worktree / branch:" line (default D:/workspace/what_if-worktrees/claude-WI-0xx). Nothing is launched.
"""
import argparse, importlib.util, pathlib, re, string, sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
PROMPTS = ROOT / "agent_pool" / "shared" / "prompts"
IMPACT_PROMPT_MAX_LINES = 25  # návrh, nezměřeno (WI-069)
IMPACT_PROMPT_MAX_CHARS = 2200  # návrh, nezměřeno (WI-069)
DEFAULT_ASK = ("Zeptej se mě jen na to, co AGENTS.md nechává uživateli: architektonická rozhodnutí/ADR, změna acceptance, licence a zdroje dat, instalace a stahování, cokoli na C:, push. "
               "Takové věci sepiš do outboxu jako blok na konec místo blokující otázky uprostřed práce.")
# PD-002 owns the source rule; a prompt points to it instead of carrying a second copy (WI-054 one-owner rule, WI-062).
SOURCES = "Zdroje a jejich pořadí: PD-002 v `.planning/what-if/docs/decisions.md` (přečti ho; kopie pravidla tu záměrně není)."
MODES = {"start": ("worker-start.md", "{t}.md"), "rework": ("worker-rework.md", "{t}-rework.md"), "review": ("orchestrator-review.md", "{t}-review.md")}
_BGC_MOD = None


def _load_bgc():
    global _BGC_MOD
    if _BGC_MOD is None:
        bgc_path = ROOT / "tools" / "knowledge" / "brief-graph-check.py"
        spec = importlib.util.spec_from_file_location("brief_graph_check", bgc_path)
        mod = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(mod)
        _BGC_MOD = mod
    return _BGC_MOD


def impact_block(brief_path, ticket, root=ROOT, tracked=None, graph_path=None, reviews_dir=None, followups_path=None):
    text = brief_path.read_text(encoding="utf-8")
    if not re.search(r"^### Exact write ownership", text, re.M):
        return ""
    bgc = _load_bgc()
    full = bgc.build_impact_section(
        str(brief_path),
        root=str(root),
        tracked=tracked,
        graph_path=graph_path,
        reviews_dir=reviews_dir,
        followups_path=followups_path,
    )
    lines = full.splitlines()
    if len(lines) <= IMPACT_PROMPT_MAX_LINES and len(full) <= IMPACT_PROMPT_MAX_CHARS:
        return full
    summary = [l for l in lines if l.startswith("### ") or l.startswith("- ")]
    summary.append(
        f"- Plný výpis dopadu ({len(lines)} řádků / {len(full)} znaků > limit promptu): "
        f"čti sekci Impact v `agent_pool/shared/briefs/{ticket}.md` nebo spusť "
        f"`python -X utf8 tools/knowledge/brief-graph-check.py {ticket}`."
    )
    return "\n".join(summary)


def handoff(text):
    m = re.search(r"^#+ Prepared handoff.*?$(.*?)(?=^#+ |\Z)", text, re.M | re.S)
    return m.group(1) if m else ""


def worktree_of(section, ticket):
    m = re.search(r"Worktree / branch:\*?\*?\s*`?([A-Za-z]:[/\\][^`\s,]+)", section)
    return m.group(1).replace("\\", "/").rstrip("/") if m else f"D:/workspace/what_if-worktrees/claude-{ticket}"


def build(mode, ticket, ask=None, parallel=None, root=ROOT, tracked=None, graph_path=None, reviews_dir=None, followups_path=None):
    brief = root / "agent_pool" / "shared" / "briefs" / f"{ticket}.md"
    if not brief.exists():
        raise SystemExit(f"no brief {brief}")
    section = handoff(brief.read_text(encoding="utf-8"))
    if mode != "review" and not section:
        print(f"warning: {brief.name} has no 'Prepared handoff' section yet; default worktree path used", file=sys.stderr)
    tpl_dir = root / "agent_pool" / "shared" / "prompts"
    if not (tpl_dir / MODES[mode][0]).exists():
        tpl_dir = PROMPTS
    tpl = string.Template((tpl_dir / MODES[mode][0]).read_text(encoding="utf-8"))
    out = tpl.substitute(
        ticket=ticket, brief=f"agent_pool/shared/briefs/{ticket}.md", worktree=worktree_of(section, ticket), sources=SOURCES,
        ask_user=ask or DEFAULT_ASK, parallel_note=(f"Souběžně běží: {parallel}. Drž se svých vlastněných cest.\n" if parallel else ""),
    ).rstrip()
    if mode in ("start", "rework"):
        imp = impact_block(brief, ticket, root=root, tracked=tracked, graph_path=graph_path, reviews_dir=reviews_dir, followups_path=followups_path)
        if imp:
            anchor = "pool.py review spusť až na úplném konci."
            if anchor in out:
                out = out.replace(anchor, imp + "\n\n" + anchor, 1)
            else:
                out = out + "\n\n" + imp
    return out + "\n"


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("mode", choices=MODES)
    ap.add_argument("ticket", help="WI-0xx")
    ap.add_argument("--ask", help="replace the default 'ask the user only for' sentence")
    ap.add_argument("--parallel", help="parallel tickets sharing the notebook, e.g. 'WI-003 (Unity, launcher)'")
    ap.add_argument("--print", action="store_true", help="print only, write no file")
    a = ap.parse_args()
    out = build(a.mode, a.ticket, a.ask, a.parallel)
    if a.print:
        print(out, end="")
    else:
        dest = PROMPTS / MODES[a.mode][1].format(t=a.ticket)
        dest.write_text(out, encoding="utf-8")
        print(f"wrote {dest.relative_to(ROOT)}")
