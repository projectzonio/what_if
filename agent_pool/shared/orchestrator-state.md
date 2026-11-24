# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-25: uživatel uzavřel čas labu (D-029), znovu se neptat.** Realita 1 = Zonio lab: zobrazení Zonio simulací, interaktivní frontend s fyzikou reálného světa, simulace jednotek zrychlují čas. Realita 2 = What If online i kampaň: čas serveru, bez manipulace. RZ-03 a RZ-05 zavřené, T1–T7 bez předmětu. **WI-011 a WI-012 jsou v `review`**, review ještě neproběhlo; WI-017 běží (Rework 1).

**2026-11-24 noc (orchestrátor race_game, cross-repo): WI-021 schválen, WI-017 vrácen (Rework 1), předány WI-011 a WI-012.**
- **WI-021 approve** (merge `3ca0770`, `reviews/WI-021.md`): `decisions/DECISION_LOG.md` D-001..D-028, RZ-01..RZ-07. Wiki `planetary-engine-research` + RAG případ `wi-decision-log`, vyhodnocení 21/21. Nové rozhodnutí uživatele = nový řádek D-xxx + značka na konci existujícího řádku v `USER_DECISIONS.md`.
- **WI-017 Rework 1** (brief, sekce „Rework 1“). Orchestrátor pustil postavený build a nafotil autodrive: auto v m5 **nevyjelo z boxů** (nejbližší vrchol osy ležel za jádrem), takže P95 1,7 / 2,4 ms neplatí. Levá bariéra chybí na celé jižní rovince (~130 m). Důkaz `race_game/artifacts/tmp/wi017-probe/sheet.png`, skript `race_game/artifacts/tmp/wi017_probe.ps1` (znovu použitelný po reworku). Uživatel ještě nejel.
- Tvar trati (799,46 m), odstupy, most, skripty a izolace jsou přijaté. Do obou worktree WI-017 je sloučený main.
- **WI-011** (sonnet, Implementation, jen `rust/**`) a **WI-012** (sonnet, Research, ADR-016) jsou `todo/pending`, prompty má uživatel.
- Bez pushe na GitHub (uživatel).

## Decisions inbox (user)
- **Jazyk jádra = Rust, konečné (D-018). Nepředkládat znovu Rust vs C++.** Otázka z WI-012 se týká jen existujícího C# kódu planety a WorldGen.
- **WI-012, osud C# kódu (nález orchestrátora 2026-11-25, ADR-016 část 2 zatím neschvalovat):**
  - Hybrid workera (WorldGen offline v C#, port `Planet` + `Surface` = 1 480 ř.) stojí na nepravdivém předpokladu. WorldGen není na planetě offline: `src/WhatIf.Planet.Anchors/AnchorWorld.cs:87` volá `Generator.Run` při stavbě sídla, `SectorAdapter.cs:47` staví `TerrainModel` po sektorech a `AnchorSector` tvaruje terén pod silnicemi. `Anchors` (1 195) a `Planet.WorldGen` (187) ADR do řezu nezařadilo. Bench a kolidery silnic jsou navíc v Unity (`race_game Assets/Scripts/Planet/PlanetRoad.cs`), což odporuje „Unity není autorita“.
  - Port jen `Planet`/`Surface` = dvě implementace D3 terénu (Rust + C# v Unity a race_game), tedy právě riziko (`tan`/`atan`), kvůli kterému ADR zamítá (c). gpt07:662, :677, :1283.
  - Doporučení orchestrátora: Stage 1 bez portu; jediná implementace generátoru zůstává C# a běží na straně serveru jako samostatný nástroj/proces **na vyžádání**, Rust čte verzované sektory podle hashe. Port až jako celek (`Planet`, `Surface`, `Planet.WorldGen`, `Anchors`, `WorldGen` = 7 345 ř.) při změřeném důvodu. Rozhoduje uživatel; pak Rework 1 WI-012 (doplnit řetěz závislostí, opravit (a), „Oba světy používají SplitMix64“ nemá v Rustu oporu).
- **Z WI-021, nerozhodnuto (doporučení orchestrátora):**
  - RZ-04 klient je jen původce příkazů, autorita stavu i účinku je server: potvrdit.
  - RZ-06 / USER-008: potvrdit Physics jako jediného skladatele gravitace.
  - Datová páteř (zonio:261) a CC0 pro data: odložit na F4.
- Realita 1 (Zonio lab): reality jsou rozhodnuté (D-029), chybí jen rozsah interaktivity a fyziky. Doptat se až při zakládání ticketu na zobrazovač.
- **`audit/`**: jen rejstřík ID, nebo také zakázaný?
- Dílna: katalog `PROVISIONAL`/`CALIBRATED` v realitě 2; platí CC0-only i pro data?

## Pending from the user
- Push do `projectzonio/what_if`: uživatel 2026-11-24 řekl ne, vše zůstává lokálně.

## Next step
1. **Review WI-017 po Rework 1:** spustit `wi017_probe.ps1` (auto musí jet po trati), `distance_along_track_m` ≥ 200 a `stuck` = 0 v obou bězích, snímek rovinky s levou bariérou, `KartTrack.cs` < 300 řádků, test segmentu ≤ 2 m, compile-check 0, grep izolace 0. Pak jízda uživatele `tools/whatif-workshop/run-manual.ps1 -Kart` z race_game worktree WI-017. Po verdiktu merge obou větví; tag `workshop-v1` musí ukazovat na commit v what_if main. Wiki `workshop`: KartTrack, `sync-car.ps1` + `package-plugins.ps1`.
2. **Review WI-011:** `. D:/tools/rust/env.ps1`, `cargo test`, `cargo clippy -- -D warnings`, interop test, žádná externí crate, každý typ má PE-/INT- ID; napsat wiki stránku pro `rust/**`.
3. **Review WI-012:** Accepted jen jazyk (D-018), osud C# Proposed; otázku dát uživateli; doplnit `ADR/README.md`, `DECISION_LOG.md`, `AGENTS.md` řádek o ADR-016.
4. Založit: dokumentační ticket „MB §5/§8/§10 + blokátory B*“ (follow-ups WI-021/WI-010); střelnice + trafostanice podle WI-016 §6.
5. RG tickety se řídí handoverem race_game. RG-224 (GPU) neběží souběžně s WI-017.
