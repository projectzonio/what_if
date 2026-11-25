# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-25 dopoledne (orchestrátor pod supervizorem): review WI-017 po Rework 1, předány WI-023 a WI-024.**
- **WI-017 technicky OK, zůstává v `review`** (čeká jen na jízdu uživatele, nemergováno). Review `reviews/WI-017.md`: brány zelené v obou repech, auto jede (465,8 a 466,5 m za 60 s, `stuck` 0), levá bariéra je. Vlastní m5: P95 2,68 a 2,66 ms, limit 16,7. Absolutní čísla nejsou rozpočet: bez uživatele u PC není ověřené, že se snímky prezentovaly na displej.
- Sonda skončila a zámky `race_game/.git/nightracer-{slot,measure}.lock` jsou volné. **WI-022 může měřit** (`launch-line --gpu yes` zapsán). Pool ho vede jako `in_progress`, okno supervizoru nemá; převzetí relace zajišťuje dohled (pokyn v inboxu), znovu nezakládat.
- **Předáno** (Research, spolu jeden slot, bez GPU, bez `check.ps1`/`dotnet`/`cargo` kvůli měření WI-022): **WI-023** úklid MB a B1–B4 (sonnet/medium), **WI-024** kontrakt sektoru planety (opus/high).
- **WI-025** (obsah venkovních parcel jako data) má hotový brief a je ve stavu `todo`. Předat až po skončení měření WI-022.
- Bez pushe na GitHub (uživatel).

## Decisions inbox (user)
- **Pokyn uživatele 2026-11-25 (přes dohled):** „Pak potřebuji zablokovat RG tickety a nechat k práci pouze WI“ a „Budeš moje spojka s PC, jsem v práci a tato session je na /remote-control. Zapni supervizor.“ Výklad dohledu:
  - RG tickety jsou `blocked`, pracuje se jen na WI. Běží supervizor, workery dostává přednostně agy (ke každému handoffu/reworku `launch-line`).
  - Uživatel není u PC, jízdu WI-017 teď neudělá (sonda hotová, jízda je v Pending manual tests). Nekonči kvůli jízdě `WAIT_USER`.
  - WI-022 má hotovou implementaci i checksumy a čeká na klidný notebook (worktree `72af070`, outbox). Převezme ho supervizor až po sondě WI-017, nezakládej ho znovu.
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
3. **Review WI-023, WI-024** (`check.ps1` pouští orchestrátor, až měření WI-022 neběží). WI-023: počty řádků MB/B1–B4/UD beze změny, 5 odkazů z ADR. WI-024: 5 citací kódu + 5 citací gpt; wiki stránka pro `architecture/contracts/`.
4. Po skončení měření WI-022 `pool.py handoff WI-025` + `launch-line WI-025 --model sonnet --effort medium`.
5. RG tickety jsou `blocked` (pokyn uživatele). RG-224 (GPU) neběží souběžně s měřením WI-022.
