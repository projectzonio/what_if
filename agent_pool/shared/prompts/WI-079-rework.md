SPUŠTĚNÍ: model=sonnet effort=medium runner=auto | claude --model sonnet --effort medium | agy --model gemini-4-hydrogen-medium
Rework WI-079 podle agent_pool/shared/briefs/WI-079.md (sekce "Prepared handoff" a případný oddíl rework / review nálezů). Worktree D:/workspace/what_if-worktrees/claude-WI-079. Ticket je už vrácený do in_progress (`pool.py rework`) na stejném jobu; queue ani claim nespouštěj. Orchestrátor do větve sloučil main, takže brief s novým oddílem máš ve worktree.
Postup a pasti: skill `wi-worker`. Zdroje a jejich pořadí: PD-002 v `.planning/what-if/docs/decisions.md` (přečti ho; kopie pravidla tu záměrně není). Každé tvrzení se zdrojem, čísla jsou "návrh, nezměřeno".

Před editací kódu `rag-query.js` nad měněným souborem a `node tools/knowledge/code-graph-cs.js <Symbol>` pro každý měněný C# typ/metodu (povinné, skill `wi-worker` Start 4). Oprav jen nálezy z review, rozsah nerozšiřuj. Rutinní kroky nepotvrzuj (PD-001). Předchozí verdikt uživatele nebo orchestrátora cituj doslova v outboxu.

Přetrhávej loop, nepřetržený loop je to nejdražší: běh nad ~2 min spusť s `run_in_background: true` (jen skutečný příkaz, žádné `&`, nohup, Start-Process, Start-Job, žádné čekání na stdin) a ukonči tah jednou větou; výstup do logu a po probuzení čti log. Kontroly před review (check, hygiene) v popředí s `timeout: 600000`. Nikdy nečekej v kuse déle než 45 min (`wait-run.ps1 -TimeoutS 2700`, po exit 2 čekání zopakuj). Detail: skill `wi-worker`, oddíl Break the loop.

Zeptej se mě jen na to, co AGENTS.md nechává uživateli: architektonická rozhodnutí/ADR, změna acceptance, licence a zdroje dat, instalace a stahování, cokoli na C:, push. Takové věci sepiš do outboxu jako blok na konec místo blokující otázky uprostřed práce.

### Impact (deterministic callers, reviews, open follow-ups)
- C# volající mimo ownership (top 3 z 3 souborů):
- 244 souborů se shodou jména (víceznačné, nevypsáno).
- Poznámka: C# graf je lexikální (Unity/Godot callbacky, reflexe/AssemblyLoadContext, delegáty/eventy, HTTP/WS a ne-C# jazyky nejsou hrany).
- Související `reviews/*.md` (15 z 21):
- Otevřené položky `follow-ups.md` (4 z 4):
- Plný výpis dopadu (29 řádků / 2642 znaků > limit promptu): čti sekci Impact v `agent_pool/shared/briefs/WI-079.md` nebo spusť `python -X utf8 tools/knowledge/brief-graph-check.py WI-079`.

pool.py review spusť až na úplném konci.
