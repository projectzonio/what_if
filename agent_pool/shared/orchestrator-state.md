# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
2026-11-23 večer: **Dílna (fáze W1) založena a WI-013 předán.** Uživatel: „Začneme Dílnou jako takovou. Mrakodrap ve městě, trafostanice + generátory, rozvodná síť, datová síť, datacentrum... Ne vše naráz, stačí holá patra, budeme doplňovat. Výtah stačí na principu teleportu… Všechny systémy musí být modulární, snadno vyměnitelné. Čas zatím podle PC a na jednotkách NTP.“
- Rozhodnuto týž den (AskUserQuestion): model + server v **C#** ve what_if (model `netstandard2.1` jako DLL i pro Unity), **Unity scéna v race_game** pod cestami na whitelistu splitu RG-237 (ADR-042 race_game), práce přes **tickety WI-** (pool tím pro Dílnu není parkovaný).
- WI-013 (model: místo, holá patra, sloty, `ModuleRegistry`, `TeleportElevator`, `SystemClock`) — handoff hotový, worktree `D:\workspace\what_if-worktrees\claude-WI-013`, prompt `agent_pool/shared/prompts/WI-013.md`; worker zatím nespuštěný.
- WI-014 (localhost server, HTTP + WS, protokol v0) a WI-015 (Unity scéna v race_game) mají kostru briefu; doplnit při uvolnění.
- Podklad: `research/claude/zonio-whatif-integration-20261123.md` (klient/server, kalibrovaný twin, offline/online dílna, zařízení protokolově agnostická, obsah za běhu, zadání researche času §9).
- `pool.py next` ukazuje WI-013 jako WAIT jen kvůli simulaci slotů v pořadí ID (výzkumné WI-002..009 se počítají, i když neběží); `pool.py handoff` funguje přímo.

## Decisions inbox (user)

- Potvrdit výklad dílny offline/online (research §3.7): offline = localhost a díly `PROVISIONAL`, online = svět a jen `CALIBRATED`.
- Platí CC0-only politika `asset-library` i pro data (ekonomické řady pod CC BY)?
- Research řízení času (§9, T1–T7): kdy spustit.

## Pending from the user

- Jazyk planetárního jádra a world generatoru (WI-012 / ADR-016); do té doby se kód nepřepisuje.
- USER-001..010 a OQ-01..33: podklad připraví WI-007.
- Push do `projectzonio/what_if` (vše lokální).

## Next step

1. Až worker WI-013 skončí review: skill `wi-orchestrator` §1 (branch-scope, check, hygiene, merge, approve), pak napsat `wiki/entity/workshop.md` (sources `src/WhatIf.Workshop/**`, `tests/WhatIf.Workshop.Tests/**`), lint + RAG rebuild + případ v `rag-evaluation.v1.json`.
2. Doplnit brief WI-014 podle skutečného API z WI-013 (přesné typy, endpointy, výchozí port), `brief-graph-check.py WI-014`, `pool.py handoff WI-014`, prompt uživateli v code blocku.
3. Před WI-015: požádat orchestrátora race_game (přes uživatele) o zápis `engine-unity/NightRacer/Assets/Scripts/Workshop/**` a `Assets/Scenes/Workshop.unity` na whitelist RG-237 a ověřit, že se nekříží s aktivními RG-2xx.
