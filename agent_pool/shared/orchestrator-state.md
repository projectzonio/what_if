# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-25 10:40 (orchestrátor pod supervizorem): WI-024 schválen a zamergován.**
- **WI-024** `done` (Rework 2 bez blokujícího nálezu, `check.ps1` 17/17, `reviews/WI-024.md` kolo 3). Wiki `what-if-planet-sector-contract`, RAG 24/24. Kontrakt je `Proposed`.
- **WI-022** v `review` (worker odevzdal po schválení WI-024), nezrevidováno. Proběhly dva běhy `run_ab.py` (10:09–10:19:58 a 10:20–10:30:12), oba neplatné: A/A S1a 6,90 % a 7,01 % (limit 2 %). Worker v `RESULTS.md` uzavírá „režie NE“ a další kolo nepovažuje za nutné. To acceptance nesplňuje, do výsledku jazyk neuzavírej.
- **WI-025** `todo`, brief hotový. `pool.py next` hlásí START, ale neuvolněn: build a testy by rušily čistý běh WI-022.
- **WI-017** technicky OK, zůstává v `review` (čeká jen na jízdu uživatele, nemergováno; `reviews/WI-017.md`).
- Bez pushe na GitHub (uživatel).

## Decisions inbox (user)
- **Dohled 2026-11-25, rušení měření WI-022 (fakt, ne rozhodnutí):** 1. běh (10:10–10:19:58) šel souběžně s workerem a orchestrátorem WI-024, A/A S1a 6,9 %. 2. běh (od 10:20) rušil dohled selftesty supervizoru zhruba 10:22–10:28. Když A/A nevyjde do 2 %, výsledek jazyka z nich neuzavírej; vrať WI-022 na jeden čistý běh, když neběží žádný jiný worker.
- **Pokyn uživatele 2026-11-25:** „po uvolnění ticketů se má orchestrátor vypnout, po dokončení workerů znovu zavolat -> review -> rework/release ticketů -> vypnout“. Supervizor volá orchestrátora jednou za dávku; na workery ani měření nečekej s otevřeným oknem.
- **Pokyn uživatele 2026-11-25 (přes dohled):** „Pak potřebuji zablokovat RG tickety a nechat k práci pouze WI“ a „Budeš moje spojka s PC, jsem v práci a tato session je na /remote-control. Zapni supervizor.“ Výklad dohledu:
  - RG tickety jsou `blocked`, pracuje se jen na WI. Běží supervizor, workery dostává přednostně agy (ke každému handoffu/reworku `launch-line`).
  - Uživatel není u PC, jízdu WI-017 teď neudělá (sonda hotová, jízda je v Pending manual tests). Nekonči kvůli jízdě `WAIT_USER`.
  - WI-022 má hotovou implementaci i checksumy a čeká na klidný notebook (worktree `72af070`, outbox). Převezme ho supervizor až po sondě WI-017, nezakládej ho znovu.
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
1. **Review WI-022 (A/B Rust vs C#):** A/A nad 2 % = neplatné, nepřijímej závěr „není třeba další kolo“. Vrať na **jeden čistý běh**, když neběží žádný jiný worker ani orchestrátor (Decisions inbox, dohled). V briefu reworku vysvětli směr: v běhu 2 mělo první spuštění `AbServer.Cs` 26,01 ms a druhé 24,31 ms, zjisti, jestli je to zahřátí, nebo rušení. Po čistém běhu: shoda checksumů, vyloučený podíl 0, přepočítat r ze surových `results/*.json`, pravidlo z briefu beze změny prahů. Výsledek jako nový D-xxx (D-018, D-031, ADR-016 část 1, `AGENTS.md`, wiki `whatif-core-rust`).
2. **WI-025 předej až po platném běhu WI-022:** `pool.py handoff WI-025` + `launch-line WI-025 --model sonnet --effort medium`.
3. **Po verdiktu jízdy WI-017:** OK -> merge obou větví (`--no-ff`), ověřit, že `workshop-v1` (`d962464`) je předkem what_if main, `pool.py approve WI-017 --evidence agent_pool/shared/reviews/WI-017.md`, wiki `workshop` (`KartTrack.cs`, `sync-car.ps1` + `package-plugins.ps1`, pravidlo platnosti měření), RAG případ. FAIL -> `## Rework 2`, změnit mechanismus, ne záplatovat.
4. Tickety z `PLANET_SECTOR` §9 založit až po přijetí kontraktu uživatelem a výsledku WI-022; 1a stojí na RG-237 (`blocked`). Drobnosti pro ticket 2 jsou ve `follow-ups.md`.
5. RG tickety jsou `blocked` (pokyn uživatele). RG-224 (GPU) neběží souběžně s měřením WI-022.
