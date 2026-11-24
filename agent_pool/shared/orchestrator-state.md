# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-24 později: WI-004, WI-005, WI-009 review OK, merge + approve (`50e15fe`).** Výstupy B2, B4 a `integration/CODE_GAP_ANALYSIS.md` čerpají z `research/gpt`, citace ověřené (155 / 24 / 78, 0 chyb). **Uživatel schválil přepracování B1, B3 a USER_DECISIONS jen z `research/gpt`.** Hotové tickety nejdou do `pool.py rework` (jen z `review`), proto nové **WI-018 (B1), WI-019 (B3), WI-020 (USER_DECISIONS)**, závislost WI-001, sonnet, handoff hotový (worktree `claude-WI-018..020`, prompty `agent_pool/shared/prompts/`), čekají na ruční start uživatelem a `claim`. WI-006 má teď závislosti WI-004, 005, 009, 018, 019, 020 a nespouštět ho dřív. Po jejich review: grep `\bW0[1-9]\b|worker-0` musí vracet 0, zkontrolovat i `integration/INTERFACE_CONTRACTS.md`, `INTEGRATION_ROADMAP.md` a `DEPENDENCY_GRAPH.md` (stále odkazují na W0N; patří do WI-006). Nedoručeno z outboxu WI-009: v `wiki/concept/what-if-planet-engine.md` ř. 55 upřesnit výstupní typ `AdaptedSector` a experimentální charakter adaptéru v1. Priorita uživatele: nejdřív virtuální Dílna (WI-015, pak WI-017 mrakodrap/hala), potom napojení Zonio simulace a IoT serveru (zatím bez ticketu, návrh WI-018 nad WI-014).

2026-11-24 (orchestrátor race_game, cross-repo; uživatel: „Děláme na WI ticketech“). **Schváleno WI-013, WI-014, WI-002, WI-003 a WI-007. Předány WI-004, WI-005, WI-009 a WI-015.**
- WI-014 (server Dílny): orchestrátor ho sám spustil a otestoval curl (`reviews/WI-014.md`): hlavička 11 kB bez sloupů/slotů, 108 pater, 414,8 m, patro 5 má 0 vnitřních sloupů, chybějící patro vrací 404, výtah funguje a server poslouchá jen na loopbacku. Ve wiki `workshop.md` přibyla sekce Server.
- WI-002, WI-003 (blokátory B1, B3) a WI-007 (`decisions/USER_DECISIONS.md`: 12 otázek „potřeba před WI-006“ + 21 odložených + 3 Dílna). Citace ověřené (B1 4/4, B3 3/3).
- Tag `workshop-v0` je na what_if main (`095bbff`). race_game WI-015 z něj builduje `WhatIf.Workshop.dll` (ADR-042 bod 6).
- **WI-015 má dva worktree:** kód je v `D:\workspace\race_game-worktrees\claude-WI-015`, outbox a pool ve `D:\workspace\what_if-worktrees\claude-WI-015`. race_game `scripts/new-worktree.ps1` teď přijímá `WI-\d{3}` (`b29209e5`). Cesty Dílny jsou na whitelistu v acceptance RG-237. Prompt WI-015 je ruční, vygenerovaný soubor `prompts/WI-015.md` ukazuje na what_if worktree a neplatí.

- **Zákaz W01–W09 (uživatel 2026-11-24): „worker je jen nástřel!!! Platí research/gpt.“** `research/worker-0N` je smazaný a zablokovaný (`.gitignore`, `verify-hygiene.ps1`, commit `08c81b5`). Pravidlo je přepsané v AGENTS, policy, wiki, skills, šabloně promptu a všech briefech. WI-008 je zablokovaný. Zasažené výstupy citují nástřely:
  - B1 (WI-002) a B3 (WI-003);
  - `decisions/USER_DECISIONS.md` (WI-007);
  - `integration/SOURCE_TRACE.md` (WI-001).
  Platí jen jako návrh, dokud je uživatel nerozhodne přepracovat z `research/gpt`.

## Decisions inbox (user)
- **Přepracovat B1, B3 a USER_DECISIONS jen z `research/gpt`?** (doporučení: ano, jako rework WI-002/003/007; před WI-006 nutné)
- **`audit/` (OQ-01..33, CONFLICTS):** je jen rejstřík ID, nebo také zakázaný?
- **12 otázek „Potřeba před WI-006“** v `decisions/USER_DECISIONS.md` (WI-007). Předložit uživateli souhrnně, odpovědi odblokují WI-006.
- Dílna (také v USER_DECISIONS §Dílna):
  - offline/online výklad;
  - CC0-only i pro data?
  - kdy spustit research času T1–T7.

## Pending from the user
- Jazyk planetárního jádra a world generatoru (WI-012 / ADR-016); do té doby se kód nepřepisuje.
- Push do `projectzonio/what_if` (vše lokální).

## Next step
1. **Review WI-004, WI-005, WI-009** (research): `branch-scope.py`, `verify-hygiene.ps1`, sekce podle acceptance a 3+ citace proti zdrojům.
2. **Review WI-015 (cross-repo):**
   - branch-scope race_game worktree proti briefu (cesty jsou relativní k repu race_game);
   - `check.ps1` race_game;
   - grep `Kn5|NightRacer\.` v `Assets/Scripts/Workshop` = 0;
   - čistý build (`tools/game-unity/build-player.ps1`) projde díky řádku v `sync-sdk.ps1`;
   - snímky + P95.
   Pak ruční test uživatele z race_game fronty (spawn patro 0 u výtahu `e1`). Merge race_game větve do race_game main a what_if větve (outbox) do what_if main. Do `wiki/entity/workshop.md` doplnit klienta.
3. Po WI-002..005 + WI-007 a odpovědích uživatele: WI-006 (Opus, Architecture L).
4. RG-239/RG-240 se řídí handoverem race_game.
