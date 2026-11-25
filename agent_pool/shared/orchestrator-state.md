# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-25 ráno (orchestrátor race_game, cross-repo): WI-011 a WI-012 schváleny po Rework 1, předán WI-022.**
- **WI-011** merge `f16d41a`, `reviews/WI-011.md`: nezávislá sonda 0 chyb včetně chybějících složek `RevisionVector` a 504 hranic přetečení. Nová wiki `whatif-core-rust` (provisional do výsledku WI-022), RAG 22/22, `check.ps1` na main 17/17.
- **WI-012** merge `f8e97a3`, `reviews/WI-012.md`: ADR-016 (část 1 Accepted conditional, část 2 Accepted pro první etapu). `ADR/README.md`, DECISION_LOG a `AGENTS.md` doplněny.
- **WI-017 Rework 1 nezačal**, i když pool hlásí `in_progress/running`: obě worktree WI-017 jsou čisté, po předání reworku v nich nevznikl žádný commit ani soubor. Do `what_if` větve je sloučený main (`6e0ef56`). Prompt byl znovu předán uživateli.
- **WI-022 předán** (worktree `claude-WI-022`, `todo/pending`). Spustit až po WI-017: měření potřebuje volný notebook.
- Bez pushe na GitHub (uživatel).
- **Platí dál:** čas labu uzavřen D-029 (realita 1 = Zonio lab smí zrychlovat, realita 2 = What If online i kampaň na čase serveru). WI-017 nález z kola 1: auto v m5 nevyjelo z boxů, chybí levá bariéra; důkaz `race_game/artifacts/tmp/wi017-probe/sheet.png`, skript `race_game/artifacts/tmp/wi017_probe.ps1`. Tvar trati, odstupy, most, skripty a izolace jsou přijaté, uživatel ještě nejel.

## Decisions inbox (user)
- **Pokyn uživatele 2026-11-25 (přes dohled):** „Pak potřebuji zablokovat RG tickety a nechat k práci pouze WI“ a „Budeš moje spojka s PC, jsem v práci a tato session je na /remote-control. Zapni supervizor.“ Výklad dohledu:
  - RG tickety jsou `blocked`, pracuje se jen na WI. Běží supervizor, workery dostává přednostně agy (ke každému handoffu/reworku `launch-line`).
  - Uživatel není u PC, jízdu WI-017 teď neudělá: po sondě nech ticket v `review` (čeká na jízdu), zapiš ji do Pending from the user a pokračuj na Next step 3. Nekonči kvůli jízdě `WAIT_USER`.
  - WI-022 má hotovou implementaci i checksumy a čeká na klidný notebook (worktree `72af070`, outbox). Převezme ho supervizor až po sondě WI-017, nezakládej ho znovu.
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
1. **Review WI-017 po Rework 1:** spustit `wi017_probe.ps1` (auto musí jet po trati), `distance_along_track_m` ≥ 200 a `stuck` = 0 v obou bězích, snímek rovinky s levou bariérou, `KartTrack.cs` < 300 řádků, test segmentu ≤ 2 m, compile-check 0, grep izolace 0. Pak jízda uživatele `tools/whatif-workshop/run-manual.ps1 -Kart` z race_game worktree WI-017. Po verdiktu merge obou větví; tag `workshop-v1` musí ukazovat na commit v what_if main. Wiki `workshop`: KartTrack, `sync-car.ps1` + `package-plugins.ps1`.
2. **Review WI-022 (A/B Rust vs C#):** shoda checksumů, A/A ≤ 2 %, vyloučený podíl 0, přepočítat r ze surových `results/*.json`, uplatnit pravidlo z briefu beze změny prahů, výsledek zapsat jako nový D-xxx (D-018, D-031, ADR-016 část 1, `AGENTS.md`, wiki `whatif-core-rust`).
3. Založit: kontrakt sektoru planety (follow-ups D-030; stav „po approve WI-012“ je splněný), dokumentační ticket „MB §5/§8/§10 + blokátory B*“ (follow-ups WI-021/WI-010), střelnice + trafostanice podle WI-016 §6.
4. RG tickety se řídí handoverem race_game. RG-224 (GPU) neběží souběžně s WI-017 ani s měřením WI-022.
