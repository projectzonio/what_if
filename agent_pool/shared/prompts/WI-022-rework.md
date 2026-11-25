SPUŠTĚNÍ: model=sonnet effort=medium runner=auto gpu=yes | claude --model sonnet --effort medium | agy --model gemini-4-hydrogen-medium
Rework WI-022 podle agent_pool/shared/briefs/WI-022.md (sekce "Prepared handoff" a případný oddíl rework / review nálezů). Worktree D:/workspace/what_if-worktrees/claude-WI-022. Ticket je už vrácený do in_progress (`pool.py rework`) na stejném jobu; queue ani claim nespouštěj. Orchestrátor do větve sloučil main, takže brief s novým oddílem máš ve worktree.
Postup a pasti: skill `wi-worker`. Zdroje čti odzadu (`research/gpt/final_for_orchestrator.md` první), každé tvrzení se zdrojem, čísla jsou "návrh, nezměřeno".

Oprav jen nálezy z review, rozsah nerozšiřuj. Rutinní kroky nepotvrzuj (PD-001). Předchozí verdikt uživatele nebo orchestrátora cituj doslova v outboxu.

Přetrhávej loop, nepřetržený loop je to nejdražší: běh nad ~2 min spusť s `run_in_background: true` (jen skutečný příkaz, žádné `&`, nohup, Start-Process, Start-Job, žádné čekání na stdin) a ukonči tah jednou větou; výstup do logu a po probuzení čti log. Kontroly před review (check, hygiene) v popředí s `timeout: 600000`. Nikdy nečekej v kuse déle než 45 min (`wait-run.ps1 -TimeoutS 2700`, po exit 2 čekání zopakuj). Detail: skill `wi-worker`, oddíl Break the loop.

Zeptej se mě jen na to, co AGENTS.md nechává uživateli: architektonická rozhodnutí/ADR, změna acceptance, licence a zdroje dat, instalace a stahování, cokoli na C:, push. Takové věci sepiš do outboxu jako blok na konec místo blokující otázky uprostřed práce.

pool.py review spusť až na úplném konci.

Závazný je oddíl `## Rework 2` v briefu a `agent_pool/shared/reviews/WI-022.md` kolo 2. Oprav jen `run_ab.py`, kód ramen neměň. Během měření (`run_ab.py` na pozadí, ukonči tah) NIC nespouštěj: žádný `check.ps1`, build, test ani čtení logu ve smyčce. `--measure-build`, `check.ps1` a hygiene až po měření. Exit 2: nejvýš 3 pokusy po 10 min. Exit 3: konec bez ladění, odevzdej poctivě jako neplatné. Jazyk nedoporučuj.
