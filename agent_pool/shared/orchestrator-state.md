# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-25 (orchestrátor pod supervizorem): WI-022 v Rework 2 (oprava runneru + měření), běží sám. WI-025 čeká v `review` na vydání reworku.**
- **WI-022** `in_progress`, Rework 2 (`reviews/WI-022.md` kolo 2). Implementace Reworku 1 přijatá po čtení obou ramen, checksumy shodné, zátěž v mezích, `check.ps1` a hygiene exit 0. Runner padal v konzoli CP852 (`tasklist`), worker to opraví a pustí `run_ab.py`. `main` je ve větvi sloučený. Jazyk stále nerozhodnut.
- **WI-025** zrevidován, výsledek **rework 1** (`reviews/WI-025.md`): překryv transformátorů u 214 z 1 435 přijatých rozměrů trafostanice. Oddíl `## Rework 1` je v briefu hotový. `pool.py rework` zatím nevydán schválně: preflight runneru WI-022 odmítá každý jiný ticket `in_progress`.
- **WI-017** technicky OK, zůstává v `review` (čeká jen na jízdu uživatele, nemergováno; `reviews/WI-017.md`).
- Bez pushe na GitHub (uživatel).

## Decisions inbox (user)
- **Pro dohled (měření WI-022, tato dávka):** běh musí mít klidný notebook, jinak runner skončí exit 2 (systém > 5 %) nebo 3 (A/A). Při něm nespouštět selftesty supervizoru ani další agenty. Sonda orchestrátora: cizí zátěž 28 % zvedla jednotlivá opakování až o 30 %.
- **Pokyn uživatele 2026-11-25:** „po uvolnění ticketů se má orchestrátor vypnout, po dokončení workerů znovu zavolat -> review -> rework/release ticketů -> vypnout“. Supervizor volá orchestrátora jednou za dávku; na workery ani měření nečekej s otevřeným oknem.
- **Pokyn uživatele 2026-11-25 (přes dohled):** „Pak potřebuji zablokovat RG tickety a nechat k práci pouze WI“ a „Budeš moje spojka s PC, jsem v práci a tato session je na /remote-control. Zapni supervizor.“ Výklad dohledu:
  - RG tickety jsou `blocked`, pracuje se jen na WI. Běží supervizor, workery dostává přednostně agy (ke každému handoffu/reworku `launch-line`).
  - Uživatel není u PC, jízdu WI-017 teď neudělá (sonda hotová, jízda je v Pending manual tests). Nekonči kvůli jízdě `WAIT_USER`.
- **Z WI-024 (není blokující, doporučení orchestrátora):**
  - Sjednocení generátoru what_if s novější verzí z race_game (RG-187/192/206, profil V2) patří k RG-237, a ten je `blocked` vaším pokynem. Headless podloží silnic na něm stojí. Doporučení: nekopírovat bez historie (ADR-042), RG-237 odblokovat jako první, až RG znovu poběží.
  - Hash sektoru (gpt07:990, OQ-32): bitová shoda pod `runtime_profile` (doporučeno), nebo geometrická tolerance? WI-024 je hotový, odpověď stačí po WI-022. Spolu s ní přijetí `PLANET_SECTOR`.
- **Jazyk jádra rozhodne A/B test WI-022 Rust vs C# (D-031):** „uděláme ab test, pokud rust přidá režie, tak zustaneme u c++“, upřesněno „nemyslel jsem c++ doslova“ (výklad orchestrátora: C#). Neptat se a nediskutovat, změřit. Do výsledku Rust (D-018). C# kód rozhodnut D-030.
- **Z WI-021, nerozhodnuto (doporučení orchestrátora):**
  - RZ-04 klient je jen původce příkazů, autorita stavu i účinku je server: potvrdit.
  - RZ-06 / USER-008: potvrdit Physics jako jediného skladatele gravitace.
  - Datová páteř (zonio:261) a CC0 pro data: odložit na F4.
- Realita 1 (Zonio lab): reality jsou rozhodnuté (D-029), chybí jen rozsah interaktivity a fyziky. Doptat se až při zakládání ticketu na zobrazovač.
- **`audit/`**: jen rejstřík ID, nebo také zakázaný?
- Dílna: katalog `PROVISIONAL`/`CALIBRATED` v realitě 2; platí CC0-only i pro data?

## Pending manual tests
- **WI-017 jízda v motokárové hale** (neblokuje žádný ticket): v `D:/workspace/race_game-worktrees/claude-WI-017` spustit `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-manual.ps1 -Kart`. Otázky: vyjede auto z boxů a dá se objet kolo? Drží bariéry? Nejsou zatáčky R = 5 m moc ostré? Běží obraz plynule?

## Pending from the user
- Push do `projectzonio/what_if`: uživatel 2026-11-24 řekl ne, vše zůstává lokálně.

## Next step
1. **WI-025 rework vydej hned, jak WI-022 není `in_progress`:** sloučit `main` do `agent/claude/WI-025`, `pool.py rework WI-025`, `make-prompt.py rework WI-025`, `launch-line WI-025 --model sonnet --effort medium`. Nevydávej ho ve stejné dávce s dalším měřením WI-022.
2. **Review WI-022 Rework 2:** r, MAD a pravidlo přepočítat ze surových `results/ab_results.json`, A/A ≤ 2 % u S1a, S1b, S2, `chk` obou A/A běhů shodné, zátěž v mezích (druhý svět nezměřen), `sys_busy_pct`, celek ≤ 30 min, vyloučený podíl 0, diff proti `8abb322` jen v `run_ab.py` a výsledcích. Pravidlo a prahy beze změny. Výsledek jako nový D-xxx (D-018, D-031, ADR-016 část 1, `AGENTS.md`, wiki `whatif-core-rust`; ADR přijímá uživatel).
3. **Neplatné měření** (exit 2 / 3): neladit kód ramen. Exit 2 = najdi, co notebook vytěžuje, a pusť měření znovu; exit 3 = diagnóza A/A ze surových opakování a `sys_busy_pct`, je to třetí neplatný běh, takže změnit mechanismus měření, ne zopakovat.
4. **Review WI-025 Rework 1:** test rozsahu musí selhat na `ec86b0c` (26 × 40), výstup pro `site.v0.json` beze změny. Potom merge, approve, wiki `workshop` (`SiteLayout.cs` do `sources:`), RAG případ.
5. **Po verdiktu jízdy WI-017:** OK -> merge obou větví (`--no-ff`), ověřit, že `workshop-v1` (`d962464`) je předkem what_if main, `pool.py approve WI-017 --evidence agent_pool/shared/reviews/WI-017.md`, wiki `workshop` (`KartTrack.cs`, `sync-car.ps1` + `package-plugins.ps1`, pravidlo platnosti měření), RAG případ. FAIL -> `## Rework 2`, změnit mechanismus, ne záplatovat.
6. Tickety z `PLANET_SECTOR` §9 založit až po přijetí kontraktu uživatelem a výsledku WI-022; 1a stojí na RG-237 (`blocked`). Drobnosti pro ticket 2 jsou ve `follow-ups.md`.
7. RG tickety jsou `blocked` (pokyn uživatele). RG-224 (GPU) neběží souběžně s měřením WI-022.
