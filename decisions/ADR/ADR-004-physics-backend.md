# ADR-004: Physics backend

- **Stav:** Proposed — čeká na uživatele: OQ-19 velké ostrovy (`decisions/USER_DECISIONS.md:132-137`). Volba konkrétního backendu čeká na benchmark bránu Physics; jazyk jádra = Rust (USER_DECISIONS 2026-11-24, `decisions/USER_DECISIONS.md:9`; ADR-016 zapíše WI-012) · DECISION_LOG (`decisions/DECISION_LOG.md`): D-018 (jazyk Rust; C++ D-017 nahrazeno); OQ-19 bez D
- **Datum:** 2026-11-16 (šablona), 2026-11-24 (doplněno ve WI-010)
- **PE:** PE-006, PE-012 (`decisions/PE_REGISTER.md`)
- **Rozpory:** INT-11 migrace ostrova vs interní stav solveru (`research/gpt/final_for_orchestrator.md:607`)
- **Validace:** V3 Autorita, V5 Determinismus a obnova (MB §9); benchmark Physics (`research/gpt/final_for_orchestrator.md:893-905`)
- **Podklad:** MB §3.4, §6 (INT-11), §9; B1 (`architecture/blockers/B1-cross-island-interaction.md`)

## Kontext

- Podklady hodnotí kandidáty Rapier, Avian a Parry, ale produkční solver nevybírají (`research/gpt/gpt03.md:874-875`).
- Otevřené otázky backendu: serializace úplného stavu solveru, přežití warm-start dat při migraci, změny grafu vazeb na řízených hranicích kroku a dostupné garance determinismu (`research/gpt/gpt03.md:877-881`; `research/gpt/gpt07.md:1357-1365`).
- Interní snapshoty Rapieru nejsou stabilní napříč buildy a konfiguracemi knihovny. Proto se oddělují interní rollback snapshoty od trvalých formátů (`research/gpt/gpt07.md:92`).
- INT-11: migrace fyzikálního ostrova potřebuje stav nezávislý na backendu (`research/gpt/final_for_orchestrator.md:607`). Final současně vyžaduje přenos úplného stavu solveru včetně manifoldů a warm-startu (`:491-493`). B1 tento napjatý požadavek uvádí jako otevřený (B1:62).

## Rozhodnutí (navrhované)

1. **Architektura vlastnictví nezávisí na interní reprezentaci backendu** (`research/gpt/gpt03.md:882`). Veřejné kontrakty entity nesmějí záviset na Rapieru ani jiném runtime frameworku (`research/gpt/gpt04.md:923`).
2. **Převodní schéma nezávislé na backendu plus verzovaný doplněk adaptéru.** Bez ověřeného převodu se backend nepřepne (MB §6 INT-11; B1:19, B1:40, B1:62). Stav přenosu ostrova je `IslandTransferState` (B1:19).
3. **Dvě úrovně checkpointu.** Runtime checkpoint smí obsahovat interní stav solveru. Trvalý checkpoint nesmí záviset na nedokumentovaném paměťovém layoutu fyzikální knihovny (`research/gpt/gpt07.md:810-847`; ADR-008).
4. **Pořadí vyhodnocení sil a integračních podkroků** vlastní vybraný backend (`research/gpt/gpt02.md:545`). Skládání gravitace zůstává v kontraktu ADR-003.
5. **Volba backendu je výsledek měření**, ne výchozí předpoklad. Benchmark brána Physics měří velikost ostrova, propustnost solveru a složitost kontaktů (`research/gpt/final_for_orchestrator.md:893-905`; MB §9). Žádná hodnota není změřena.
6. Jeden autoritativní integrátor na potvrzený krok ostrova (`research/gpt/final_for_orchestrator.md:204-213`; ADR-006) platí pro každý backend.

## Důsledky

- Kandidát musí projít V3 (zachovaný stav solveru, jeden výsledek kolize nezávislý na umístění; `research/gpt/final_for_orchestrator.md:859-864`) a V5 (replay podle garancí; `:871-876`).
- Upgrade backendu má vlastní politiku kompatibility. Neomezená kompatibilita s každým historickým solverem se nepožaduje (`research/gpt/gpt07.md:1170`).
- Determinismus fyziky tuhých těles je D2, replay v deklarované toleranci (`research/gpt/gpt07.md:650-670`; ADR-015).
- Velké spojené soustavy (příklad zdroje: vlak o 1 000 tělesech, průmyslová stavba o 10 000 tělesech) se mohou stát úzkým hrdlem jednoho procesu (`research/gpt/gpt03.md:883-884`). Limit a postup nad ním je OQ-19.

## Stav

**Proposed.** PE-006 a PE-012 jsou ve Final §7 „Conditional“ (`research/gpt/final_for_orchestrator.md:812`, `:818`). OQ-19 v UD: změřit velikost a složitost kontaktů na reprezentativních sestavách a podle zátěže zvolit jednodušší model, distribuovaný řešič až potom (`decisions/USER_DECISIONS.md:132-137`).

## Otevřené body

- **Jazyk a runtime jádra.** Jazyk jádra je Rust (USER_DECISIONS 2026-11-24, `decisions/USER_DECISIONS.md:9`; ADR-016 zapíše WI-012). Kandidáti Rapier, Avian a Parry jsou knihovny Rustu; konkrétní backend, knihovny a determinismus zůstávají Proposed (benchmark Physics, V3, V5). Stávající C# jádro `src/WhatIf.*` se podle `AGENTS.md` bez rozhodnutí nepřepisuje (WI-012).
- Seznam interních údajů solveru potřebných k převodu (měření; MB §6 INT-11).
- Zda je deterministická paralelní fyzika budoucí požadavek (`research/gpt/gpt07.md:1365`).

## Zdroje

- `research/gpt/gpt03.md:874-884`; `research/gpt/gpt07.md:92`, `:810-847`, `:1170`, `:1357-1365`; `research/gpt/gpt04.md:923`; `research/gpt/gpt02.md:545`
- `research/gpt/final_for_orchestrator.md:204-213`, `:491-493`, `:607`, `:812`, `:818`, `:859-876`, `:893-905`
- B1:19, B1:40, B1:62; MB §3.4, §6, §9; `decisions/USER_DECISIONS.md:132-137`
