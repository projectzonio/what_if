"""WI-021: verify Appendix A of decisions/DECISION_LOG.md covers every grep hit exactly once."""
import re
import sys
from collections import Counter
from pathlib import Path

root = Path(sys.argv[1])
pat = re.compile(r"rozhodn|Rozhodnuto|decided|Decision|uživatel", re.IGNORECASE)
pat_cs = re.compile(r"rozhodn|Rozhodnuto|decided|Decision|uživatel")
keys = {
    "final": "research/gpt/final_for_orchestrator.md",
    **{f"gpt0{i}": f"research/gpt/gpt0{i}.md" for i in range(1, 9)},
    "wi016": "research/claude/wi016-megatower-sizing.md",
    "zonio": "research/claude/zonio-whatif-integration-20261123.md",
}
hits, hits_cs = set(), 0
for k, p in keys.items():
    for n, line in enumerate((root / p).read_text(encoding="utf-8").splitlines(), 1):
        if pat.search(line):
            hits.add((k, n))
        if pat_cs.search(line):
            hits_cs += 1

log = (root / "decisions/DECISION_LOG.md").read_text(encoding="utf-8")
app = log.split("## Příloha A", 1)[1]
row = re.compile(r"^\| `(\w+):([\d, ]+)` \| ([^|]+) \|", re.M)
listed, cats, dup = [], Counter(), []
for m in row.finditer(app):
    k = m.group(1)
    cat = m.group(3).strip()
    cat = "→ D" if cat.startswith("→ D") else cat
    for n in (int(x) for x in m.group(2).replace(" ", "").split(",") if x):
        if (k, n) in listed:
            dup.append((k, n))
        listed.append((k, n))
        cats[cat] += 1
ls = set(listed)
print("grep hits (i):", len(hits), " case-sensitive:", hits_cs)
print("listed:", len(listed), " duplicates:", dup)
print("missing:", sorted(hits - ls))
print("extra (not a hit):", sorted(ls - hits))
print("per file:", dict(Counter(k for k, _ in listed)))
print("per category:", dict(cats))
d_rows = Counter(k for (k, n) in listed if False)
sys.exit(0 if not (hits - ls) and not (ls - hits) and not dup else 1)
