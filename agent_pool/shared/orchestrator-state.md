# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-25: D-030 (C# planeta a WorldGen se v první etapě neportují). WI-011 Rework 1** (B3:14 „chybějící složka = neprokázané pokrytí“, `normalize` neatomický, saturace 2^63); čas, C ABI a identity přijaté, sonda `what_if/artifacts/tmp/wi011probe` (po reworku upravit na `Option`). **WI-012 Rework 1** (ADR-016 část 2 podle D-030). `scripts/test.ps1` bere Rust z `D:/tools/rust`. Běží tedy 3 reworky: WI-011, WI-012, WI-017. Kontrakt sektoru a `PlanetRoad.cs` jsou ve follow-ups.

**2026-11-25: uživatel uzavřel čas labu (D-029), znovu se neptat.** Realita 1 = Zonio lab: zobrazení Zonio simulací, interaktivní frontend s fyzikou reálného světa, simulace jednotek zrychlují čas. Realita 2 = What If online i kampaň: čas serveru, bez manipulace. RZ-03 a RZ-05 zavřené, T1–T7 bez předmětu. WI-017 běží (Rework 1).

**2026-11-24 noc (orchestrátor race_game, cross-repo): WI-021 schválen, WI-017 vrácen (Rework 1), předány WI-011 a WI-012.**
- **WI-021 approve** (merge `3ca0770`, `reviews/WI-021.md`): `decisions/DECISION_LOG.md` D-001..D-028, RZ-01..RZ-07. Wiki `planetary-engine-research` + RAG případ `wi-decision-log`, vyhodnocení 21/21. Nové rozhodnutí uživatele = nový řádek D-xxx + značka na konci existujícího řádku v `USER_DECISIONS.md`.
- **WI-017 Rework 1** (brief, sekce „Rework 1“). Orchestrátor pustil postavený build a nafotil autodrive: auto v m5 **nevyjelo z boxů** (nejbližší vrchol osy ležel za jádrem), takže P95 1,7 / 2,4 ms neplatí. Levá bariéra chybí na celé jižní rovince (~130 m). Důkaz `race_game/artifacts/tmp/wi017-probe/sheet.png`, skript `race_game/artifacts/tmp/wi017_probe.ps1` (znovu použitelný po reworku). Uživatel ještě nejel.
- Tvar trati (799,46 m), odstupy, most, skripty a izolace jsou přijaté. Do obou worktree WI-017 je sloučený main.
- Bez pushe na GitHub (uživatel).

## Decisions inbox (user)
- **Jazyk jádra rozhodne A/B test WI-022 Rust vs C# (D-031):** „uděláme ab test, pokud rust přidá režie, tak zustaneme u c++“, upřesněno „nemyslel jsem c++ doslova“ (výklad orchestrátora: C#). Neptat se a nediskutovat, změřit. Do výsledku Rust (D-018). C# kód rozhodnut D-030.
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
0. **Po approve WI-011: `pool.py handoff WI-022`** (A/B Rust vs C#; brief hotový, nic se neinstaluje, notebook musí být volný, neběžet souběžně s WI-017). Výsledek vyhodnotit podle pravidla v briefu a zapsat do D-018/D-031.
1. **Review WI-017 po Rework 1:** spustit `wi017_probe.ps1` (auto musí jet po trati), `distance_along_track_m` ≥ 200 a `stuck` = 0 v obou bězích, snímek rovinky s levou bariérou, `KartTrack.cs` < 300 řádků, test segmentu ≤ 2 m, compile-check 0, grep izolace 0. Pak jízda uživatele `tools/whatif-workshop/run-manual.ps1 -Kart` z race_game worktree WI-017. Po verdiktu merge obou větví; tag `workshop-v1` musí ukazovat na commit v what_if main. Wiki `workshop`: KartTrack, `sync-car.ps1` + `package-plugins.ps1`.
2. **Review WI-011:** `. D:/tools/rust/env.ps1`, `cargo test`, `cargo clippy -- -D warnings`, interop test, žádná externí crate, každý typ má PE-/INT- ID; napsat wiki stránku pro `rust/**`.
3. **Review WI-012:** jazyk D-018, část 2 Accepted pro první etapu D-030; doplnit `ADR/README.md`, `DECISION_LOG.md`, `AGENTS.md` řádek o ADR-016.
4. Založit: dokumentační ticket „MB §5/§8/§10 + blokátory B*“ (follow-ups WI-021/WI-010); střelnice + trafostanice podle WI-016 §6.
5. RG tickety se řídí handoverem race_game. RG-224 (GPU) neběží souběžně s WI-017.
