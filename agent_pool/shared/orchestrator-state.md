# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-25 10:25 (orchestrátor pod supervizorem): review WI-024 kolo 2 -> rework 2.**
- **WI-024** `in_progress` (Rework 2, opus/high; větev po merge main `b458d48`). Kolo 1 je zapracované, hash ale nebyl jednoznačný: `NoWater` = -9999 a ne NaN, `failed_sources`, pořadí jen slovy; dále šev `LakeFix`, pravidla V2. Mechanismus změněn: §4 = rozpis po bajtech. Detail `reviews/WI-024.md` kolo 2, seznam ověřených citací tamtéž.
- **WI-022** převzal supervizor v 10:09 (agy, pid 9260, gpu=yes), měření tedy může běžet. `check.ps1`, `dotnet`, `cargo` a Unity pouštět jen po jeho skončení.
- **WI-017** technicky OK, zůstává v `review` (čeká jen na jízdu uživatele, nemergováno; `reviews/WI-017.md`).
- **WI-025** má hotový brief, stav `todo`; `pool.py next` WAIT (kapacita 4/6: WI-022 = 3, WI-024 = 1). Předat až po měření WI-022, i kdyby `next` hlásil START.
- `check.ps1` v tomto kole nespuštěn (diff WI-024 je jen `.md`, zelený na `e9824c7`).
- Bez pushe na GitHub (uživatel).

## Decisions inbox (user)
- **Pokyn uživatele 2026-11-25 (přes dohled):** „Pak potřebuji zablokovat RG tickety a nechat k práci pouze WI“ a „Budeš moje spojka s PC, jsem v práci a tato session je na /remote-control. Zapni supervizor.“ Výklad dohledu:
  - RG tickety jsou `blocked`, pracuje se jen na WI. Běží supervizor, workery dostává přednostně agy (ke každému handoffu/reworku `launch-line`).
  - Uživatel není u PC, jízdu WI-017 teď neudělá (sonda hotová, jízda je v Pending manual tests). Nekonči kvůli jízdě `WAIT_USER`.
  - WI-022 má hotovou implementaci i checksumy a čeká na klidný notebook (worktree `72af070`, outbox). Převezme ho supervizor až po sondě WI-017, nezakládej ho znovu.
- **Z WI-024 (není blokující, doporučení orchestrátora):**
  - Sjednocení generátoru what_if s novější verzí z race_game (RG-187/192/206, profil V2) patří k RG-237, a ten je `blocked` vaším pokynem. Headless podloží silnic na něm stojí. Doporučení: nekopírovat bez historie (ADR-042), RG-237 odblokovat jako první, až RG znovu poběží.
  - Hash sektoru (gpt07:990, OQ-32): bitová shoda pod `runtime_profile` (doporučeno), nebo geometrická tolerance? Odpověď stačí po dokončení WI-024 a WI-022.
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
1. **Po verdiktu jízdy WI-017:** OK -> merge obou větví (`--no-ff`), ověřit, že `workshop-v1` (`d962464`) je předkem what_if main, `pool.py approve WI-017 --evidence agent_pool/shared/reviews/WI-017.md`, wiki `workshop` (`KartTrack.cs`, `sync-car.ps1` + `package-plugins.ps1`, pravidlo platnosti měření), RAG případ. FAIL -> `## Rework 2`, změnit mechanismus, ne záplatovat.
2. **Review WI-022 (A/B Rust vs C#):** shoda checksumů, A/A ≤ 2 %, vyloučený podíl 0, přepočítat r ze surových `results/*.json`, pravidlo z briefu beze změny prahů, výsledek jako nový D-xxx (D-018, D-031, ADR-016 část 1, `AGENTS.md`, wiki `whatif-core-rust`).
3. **Review WI-024 po Rework 2:** acceptance z oddílu Rework 2 (každý skalár §3 v rozpisu §4 nebo v tabulce mimo hash, NaN jen jako zákaz, `road_indices` = 0, každá citace race_game má `rg:`); zkontrolovat projitím rozpisu po bajtech, jestli z něj jde hash spočítat bez dotazu. Citace ověřené v `reviews/WI-024.md` (kolo 1 a 2) znovu neotvírat, jen změněné. Další kolo nevracet kvůli drobnostem: kontrakt je Proposed a ticket 2 ho stejně upřesní, zbytek dát do follow-ups. `check.ps1` jen když WI-022 neměří. Po approve wiki stránka pro `architecture/contracts/` a řádek v `architecture/README.md`, vazby v `what-if-planet-anchors`/`what-if-planet-runtime`, RAG případ.
4. Po skončení měření WI-022 `pool.py handoff WI-025` + `launch-line WI-025 --model sonnet --effort medium`.
5. RG tickety jsou `blocked` (pokyn uživatele). RG-224 (GPU) neběží souběžně s měřením WI-022.
