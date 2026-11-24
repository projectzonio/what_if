# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-24 odpoledne (orchestrátor race_game, cross-repo; uživatel: „Priorita jsou WI-xxx tickety“).**
- **WI-006 schválen** (merge `d349f82`, `reviews/WI-006.md`): `architecture/MASTER_BASELINE.md` + přepsaný `integration/INTERFACE_CONTRACTS.md`, 0 odkazů na W0N, 7/7 citací ověřeno, PE/C/INT pokrytí úplné. Nálezy mimo vlastnictví v `follow-ups.md`. Wiki `concept/planetary-engine-research.md` přepsaná na stav baseline (sources MB, blockers, ADR, USER_DECISIONS).
- **WI-015 technicky OK, čeká na ruční jízdu uživatele.** race_game větev mergnutá do race_game main (`9146628d`) + integrační oprava `tools/game-unity/compile-check.ps1` (`7816bd3d`, externí DLL bez `src/` bere ze synchronizované kopie; compile-check na main 0 chyb). Scope PASS, grep Kn5/NightRacer 0, P95 4,5/4,3 ms. Jízda spuštěna 2026-11-24 ~11:25 z `D:\workspace\race_game-worktrees\claude-WI-015` (`tools/whatif-workshop/run-manual.ps1`). Ruční test nejde zapsat do race_game `manual-test.py` (WI-015 není v race_game `task_pool.json`) — verdikt zapsat do `reviews/WI-015.md`.
- **WI-010 předán** (Opus, `claude-WI-010`, prompt `agent_pool/shared/prompts/WI-010.md`), brief doplněn sekcí „Prepared handoff — 2026-11-24“ (MB jako vstup, ADR-003 vs Final §2.2, 30 odkazů W0N v ADR, nic Accepted).
- **WI-011 (Rust crates) záměrně neuvolněn**, i když `next` říká START: jazyk jádra je otevřené rozhodnutí uživatele (WI-012 / ADR-016). WI-012 čeká na slot.

## Decisions inbox (user)
- **Jazyk planetárního jádra (WI-012 / ADR-016)** — odblokuje WI-011 (Rust workspace). Do rozhodnutí WI-011 neuvolňovat.
- **MB §10:** OQ-04/PE-002 kvantum času (doporučení i128, kvantum až po testovacích vektorech), USER-002 jedna rychlost času na větev (ano), USER-009 ztráta dat při obnově (potvrzené transakce bez ztráty), USER-004/005 ekonomika v regionálním journalu, stavby v jednom regionu.
- **`audit/`**: jen rejstřík ID, nebo také zakázaný?
- Dílna (USER_DECISIONS §Dílna): offline/online výklad; CC0-only i pro data; kdy research času T1–T7.

## Pending from the user
- Verdikt ruční jízdy WI-015 (chůze WASD+myš, výtah 0 -> 5 -> 107, čitelnost patra).
- Push do `projectzonio/what_if` (vše lokální).

## Next step
1. **Verdikt WI-015:** OK -> merge what_if větve `agent/claude/WI-015` (outbox + evidence) do what_if main, `reviews/WI-015.md` s verdiktem doslova, `pool.py approve WI-015 --reviewer claude-opus-5.5-orchestrator --evidence agent_pool/shared/reviews/WI-015.md`, do `wiki/entity/workshop.md` sekci Klient (třídy, příkazy, pasti z `follow-ups.md`). Pak handoff **WI-017** (motokárová hala; priorita uživatele) s Knowledge pointers. FAIL -> rework v race_game worktree (race_game main už obsahuje kód — oprava jde novým commitem na `agent/claude/WI-015` a merge znovu).
2. Review WI-010 až přijde do `review`: grep W0N = 0, ADR tabulka bez děr, 5 citací, žádné Accepted.
3. WI-012 handoff, jakmile bude slot (research).
4. RG tickety se řídí handoverem race_game.
