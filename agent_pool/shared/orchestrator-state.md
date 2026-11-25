# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-25 (orchestrátor pod supervizorem, dávka po 11:49): WI-025 schválen a mergován, WI-022 běží jako Rework 4 = měření.**
- **WI-025** `done` (`reviews/WI-025.md` kolo 2): výstup pro `site.v0.json` shodný se starou verzí, sonda rozsahu bez překryvu. Wiki `workshop`, RAG případ `wi-site-layout`.
- **WI-022** `in_progress`, Rework 4 (`reviews/WI-022.md` kolo 4). Runner z Reworku 3 přijat. Worker přidá jeden řádek (průběžný zápis do `artifacts/tmp/ab_partial.json`, ať se při exit 2 neztratí data) a pustí plné měření. Sonda: 12 procesů obou ramen `sys_busy_pct` 12,87–14,16 % (mez 18 % je volná), odhad běhu ~17 min. `SPUŠTĚNÍ:` sonnet, `--gpu yes` (GPU zámek drží notebook pro sebe). Jazyk nerozhodnut.
- **WI-017** technicky OK, v `review` (čeká na jízdu uživatele, nemergováno). RG tickety `blocked`.
- Nic dalšího není připravené (`pool.py next`: no ready ticket). `main` sloučen do větve WI-022. Bez pushe na GitHub (uživatel).

## Decisions inbox (user)
- **Pro dohled (měření WI-022 běží teď):** běh potřebuje klidný notebook ~17 min (odhad ze sondy jednoho bloku, nezměřeno), jinak exit 2. Při měření nespouštět selftesty supervizoru ani další agenty. Ve sondě 2026-11-25 kolem 11:39 běžela 70 s neznámá zátěž 27–53 % (viníka neznám).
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
1. **Review výsledku měření WI-022 (Rework 4):** diff proti `d04bf9f` v `experiments/` jen jeden řádek `run_ab.py`, `results/`, `RESULTS.md`. Exit 0: r, MAD, pravidlo a A/A (6 hodnot ≤ 2 %) přepočítat ze surových `raw_procs`; `chk`, zátěž, ≥ 500 ms, celek ≤ 1 800 s, `excluded_fraction` 0, 16 opakování na štítek, rušené procesy. Verdikt zapsat jako D-xxx (D-018, D-031, ADR-016 část 1, `AGENTS.md`, wiki `whatif-core-rust`; ADR přijímá uživatel), merge, approve.
2. **Exit 3 (A/A neprošlo podruhé)** = mechanismus vyčerpán, nezkoušet dál: sepsat uživateli volby (delší měření s víc procesy, nebo rozhodnout bez měření), jinak `WAIT_USER`. **Exit 2** dvakrát = najít zdroj cizí zátěže (vypsané procesy v outboxu), vydat jen nové měření beze změny kódu. Exit 1 = neshoda dat, diagnostikovat.
3. **Po verdiktu jízdy WI-017:** OK -> merge obou větví (`--no-ff`), ověřit, že `workshop-v1` (`d962464`) je předkem what_if main, `pool.py approve WI-017 --evidence agent_pool/shared/reviews/WI-017.md`, wiki `workshop` (`KartTrack.cs`, `sync-car.ps1` + `package-plugins.ps1`, pravidlo platnosti měření), RAG případ. FAIL -> `## Rework 2`, změnit mechanismus, ne záplatovat.
4. Tickety z `PLANET_SECTOR` §9 založit až po přijetí kontraktu uživatelem a výsledku WI-022; 1a stojí na RG-237 (`blocked`). Drobnosti pro ticket 2 a konstanta `range-300` (WI-025) jsou ve `follow-ups.md`.
5. RG tickety jsou `blocked` (pokyn uživatele). RG-224 (GPU) neběží souběžně s měřením WI-022.
