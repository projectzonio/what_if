# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-25 (orchestrátor pod supervizorem): WI-022 Rework 3 a WI-025 Rework 1 vydané, běží samy ve stejné dávce.**
- **WI-022** `in_progress`, Rework 3 (`reviews/WI-022.md` kolo 3). Běh 3 neplatný (A/A exit 3: S1a 2,55 / 6,10 / 6,52 %), worker to hlásil poctivě. Příčina z dat: drift stroje společný oběma ramenům, pauza 120 s z mého Reworku 1 a rozptyl ~1 % mezi procesy. Sonda orchestrátora (jen C#, S1a) ukázala, že prokládané bloky (8 procesů na štítek) mají A/A projít. Rework 3 mění **jen** `run_ab.py` (prokládané bloky ABBA, A/A z týchž dat) a **neměří**. Kód ramen se nemění. Jazyk nerozhodnut.
- **WI-025** `in_progress`, Rework 1 (minimum parcely trafostanice + test rozsahu). Oba tickety mají řádek `SPUŠTĚNÍ:`.
- **WI-017** technicky OK, v `review` (čeká na jízdu uživatele, nemergováno).
- `main` sloučen do větví WI-022 a WI-025. Bez pushe na GitHub (uživatel).

## Decisions inbox (user)
- **Pro dohled (příští dávka, měření WI-022):** měření pustí až další orchestrátor po review runneru. Běh potřebuje klidný notebook ~18 min (odhad, nezměřeno), jinak exit 2. Ve sondě 2026-11-25 kolem 11:39 běžela 70 s neznámá zátěž 27–53 % systému (viníka neznám, jen časově blízké spuštění svchost.exe a WmiPrvSE). Při měření nespouštět selftesty supervizoru ani další agenty.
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
1. **Review WI-022 Rework 3 (runner):** diff proti `a36858c` jen `run_ab.py`, `results/`, `RESULTS.md` (kód ramen beze změny); pravidlo, prahy a acceptance beze změny; pořadí bloků, A/A pro obě ramena, rušený proces > 18 %, exit 2 / 3, `--selftest`, `--smoke` exit 0 (`AB` poměr ze smoke nikam nepiš). Potom **Rework 4 = jen měření** (žádné další úpravy): nesmí být vydán s jiným ticketem `in_progress` (preflight), `launch-line WI-022 --model sonnet --gpu yes`.
2. **Review výsledku měření:** r, MAD, pravidlo a A/A (6 hodnot ≤ 2 %) přepočítat ze surových dat; `chk`, zátěž, celek ≤ 30 min, vyloučený podíl 0. Verdikt se zapíše jako D-xxx (D-018, D-031, ADR-016 část 1, `AGENTS.md`, wiki `whatif-core-rust`; ADR přijímá uživatel). Exit 3 podruhé = mechanismus vyčerpán, nezkoušet dál: sepsat uživateli volby (delší měření s víc procesy, nebo rozhodnout bez měření), jinak `WAIT_USER`.
3. **Review WI-025 Rework 1:** test rozsahu musí selhat na `ec86b0c` (26 × 40), výstup pro `site.v0.json` beze změny, `check`/hygiene/branch-scope. Potom merge, approve, wiki `workshop` (`SiteLayout.cs` do `sources:`), RAG případ.
4. **Po verdiktu jízdy WI-017:** OK -> merge obou větví (`--no-ff`), ověřit, že `workshop-v1` (`d962464`) je předkem what_if main, `pool.py approve WI-017 --evidence agent_pool/shared/reviews/WI-017.md`, wiki `workshop` (`KartTrack.cs`, `sync-car.ps1` + `package-plugins.ps1`, pravidlo platnosti měření), RAG případ. FAIL -> `## Rework 2`, změnit mechanismus, ne záplatovat.
5. Tickety z `PLANET_SECTOR` §9 založit až po přijetí kontraktu uživatelem a výsledku WI-022; 1a stojí na RG-237 (`blocked`). Drobnosti pro ticket 2 jsou ve `follow-ups.md`.
6. RG tickety jsou `blocked` (pokyn uživatele). RG-224 (GPU) neběží souběžně s měřením WI-022.
