# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-25 (orchestrátor pod supervizorem, dávka po 12:50): WI-022 schválen a mergován, jazyk jádra zůstává Rust (D-032). Pipeline je prázdná.**
- **WI-022** `done` (`reviews/WI-022.md` kolo 5). Platný běh: „režie NE“, S1a r = 1,0073, S1b r = 0,9969, S2 r = 0,4288, A/A nejvýš 0,53 %. Přepočet orchestrátora ze surových dat sedí. První pokus skončil exit 2 (cizí zátěž), opakování povoloval brief, zahozený běh je v `results/invalid_run4.json`.
- Zapsáno: D-032, ADR-016 část 1 (podmínka A/B splněna), `AGENTS.md`, README, wiki `whatif-core-rust`, RAG případ `wi-ab-result`. Lint 0 fatal, RAG 29/29, hygiena exit 0. `check.ps1` proběhl jen ve worktree před mergem (17/17), na main po mergi ne: merge přidal jen `experiments/`, worker memory a outbox.
- **WI-017** technicky OK, v `review` (čeká na jízdu uživatele, nemergováno). WI-008 `blocked` (bez předmětu). RG tickety `blocked`.
- Žádný `todo` ticket neexistuje, v této dávce nebylo co předat. Bez pushe na GitHub (uživatel).

## Decisions inbox (user)
- **Odblokuje další práci (doporučení orchestrátora):**
  1. **Přijmout kontrakt `architecture/contracts/PLANET_SECTOR.md`** (WI-024, Proposed) a k němu OQ-32: hash sektoru (gpt07:990) jako bitová shoda pod `runtime_profile` (doporučeno), nebo geometrická tolerance? WI-022 už nebrání, platí větev Rust.
  2. **RG-237** (sjednocení generátoru what_if s novější verzí z race_game: RG-187/192/206, profil V2) je `blocked` vaším pokynem. Stojí na něm tickety 1a -> 1b -> 1c -> 2 z `PLANET_SECTOR` §9. Doporučení: nekopírovat bez historie (ADR-042), odblokovat jako první.
  3. **Vektory V1 pro čas** (podmínka ADR-001 a D-021) potřebují rozhodnout zdroj dat a licence astronomických převodů (ADR-002 Proposed, OQ-33, USER-001). Bez toho ticket nezakládat.
- **ADR-016 část 1:** podmínka vašeho přijetí (D-031) je splněná, zapsáno „Accepted, podmínka A/B splněna“. Jen pro informaci.
- **Pokyn uživatele 2026-11-25:** „po uvolnění ticketů se má orchestrátor vypnout, po dokončení workerů znovu zavolat -> review -> rework/release ticketů -> vypnout“. Supervizor volá orchestrátora jednou za dávku; na workery ani měření nečekej s otevřeným oknem.
- **Pokyn uživatele 2026-11-25 (přes dohled):** „Pak potřebuji zablokovat RG tickety a nechat k práci pouze WI“ a „Budeš moje spojka s PC, jsem v práci a tato session je na /remote-control. Zapni supervizor.“ Výklad dohledu:
  - RG tickety jsou `blocked`, pracuje se jen na WI. Běží supervizor, workery dostává přednostně agy (ke každému handoffu/reworku `launch-line`).
  - Uživatel není u PC, jízdu WI-017 teď neudělá (sonda hotová, jízda je v Pending manual tests). Nekonči kvůli jízdě `WAIT_USER`.
- **Z WI-021, nerozhodnuto (doporučení orchestrátora):**
  - RZ-04 klient je jen původce příkazů, autorita stavu i účinku je server: potvrdit.
  - RZ-06 / USER-008: potvrdit Physics jako jediného skladatele gravitace.
  - Datová páteř (zonio:261) a CC0 pro data: odložit na F4.
- Realita 1 (Zonio lab): reality jsou rozhodnuté (D-029), chybí jen rozsah interaktivity a fyziky. Doptat se až při zakládání ticketu na zobrazovač.
- **`audit/`**: jen rejstřík ID, nebo také zakázaný?
- **WI-008** (poznámky do smazaných W01–W09): zrušit? Doporučení: ano.
- Dílna: katalog `PROVISIONAL`/`CALIBRATED` v realitě 2; platí CC0-only i pro data?

## Pending manual tests
- **WI-017 jízda v motokárové hale** (neblokuje žádný ticket): v `D:/workspace/race_game-worktrees/claude-WI-017` spustit `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-manual.ps1 -Kart`. Otázky: vyjede auto z boxů a dá se objet kolo? Drží bariéry? Nejsou zatáčky R = 5 m moc ostré? Běží obraz plynule?

## Pending from the user
- Push do `projectzonio/what_if`: uživatel 2026-11-24 řekl ne, vše zůstává lokálně.

## Next step
1. **Po přijetí `PLANET_SECTOR` uživatelem:** zapsat D-033, doplnit do kontraktu výsledek WI-022 (`:3`, `:149`, větev C# v témže procesu bezpředmětná) a OQ-32, založit tickety z §9. Ticket 1a čeká na RG-237; drobnosti pro ticket 2 jsou ve `follow-ups.md`.
2. **Po verdiktu jízdy WI-017:** OK -> merge obou větví (`--no-ff`), ověřit, že `workshop-v1` (`d962464`) je předkem what_if main, `pool.py approve WI-017 --evidence agent_pool/shared/reviews/WI-017.md`, wiki `workshop` (`KartTrack.cs`, `sync-car.ps1` + `package-plugins.ps1`, pravidlo platnosti měření), RAG případ. FAIL -> `## Rework 2`, změnit mechanismus, ne záplatovat.
3. Po odpovědích na RZ-04 a RZ-06: zapsat do `DECISION_LOG.md` a `USER_DECISIONS.md`, ADR-003 a ADR-011 podle nich.
4. Bez rozhodnutí uživatele nové tickety nezakládat (nezávislé položky ve `follow-ups.md` jsou drobnosti dokumentů a patří k ticketu, který ty soubory stejně otevře).
5. RG tickety jsou `blocked` (pokyn uživatele). RG-224 (GPU) neběží souběžně s jiným měřením.
