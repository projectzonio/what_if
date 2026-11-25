# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-25 dopoledne (orchestrátor pod supervizorem): review WI-023 kolo 1 -> Rework 1.**
- **WI-023** je v `in_progress` (rework, sonnet/medium, agy; prompt `WI-023-rework.md`). Větev měla merge z main `76c897f`. Původní acceptance splněná a brány zelené kromě `check.ps1`, který se nespouštěl (jen `.md`). Vráceno, protože MB:57-61 a K1–K3, K8 popisují staré názvy z B3/B4 a řádky, které brief nevyjmenoval (B1–B4 tabulky USER-*, MB §3, §4, §6), vedou rozhodnuté věci jako otevřené. Tabulka po řádcích: brief `## Rework 1`, nálezy `reviews/WI-023.md`.
- **WI-024** přešel během této relace do `review` (`e9824c7`), tato relace ho nerevidovala. Supervizor pro něj má orchestrátora ve frontě.
- **WI-017** technicky OK, zůstává v `review` (čeká jen na jízdu uživatele, nemergováno; `reviews/WI-017.md`).
- **WI-022** pool vede jako `in_progress`, ale v 10:00 žádné měření neběželo: worktree čistý na `72af070`, bez `results`, poslední zápis 8:14, zámky volné. Převzetí zajišťuje dohled (pokyn v inboxu), znovu nezakládat.
- **WI-025** má hotový brief, stav `todo`; `pool.py next` WAIT (kapacita 4/6, implementační slot drží WI-022). Předat až po měření WI-022.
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
3. **Review WI-024** (opus/high; hned, je v `review`): 5 citací kódu + 5 citací gpt; po approve wiki stránka pro `architecture/contracts/` a řádek v `architecture/README.md` (README píše WI-023, proto až po jeho merge).
   **Review WI-023 po Rework 1:** počty řádků proti `b27ec8b` (MB 333 + doplněk, B1 97, B2 110, B3 91, B4 141, UD 252), každý hunk stejný počet řádků, grepy z oddílu Rework 1, tabulka `soubor:řádek | D-xxx`. Pak merge, approve, `DECISION_LOG.md` RZ-07 uzavřít, wiki `planetary-engine-research` (stav MB, R8, K1–K3 sjednocené), follow-ups WI-006, WI-010, WI-021 a D-029 k MB odškrtnout, RAG případ.
   `check.ps1` pustit až tehdy, kdy měření WI-022 neběží.
4. Po skončení měření WI-022 `pool.py handoff WI-025` + `launch-line WI-025 --model sonnet --effort medium`.
5. RG tickety jsou `blocked` (pokyn uživatele). RG-224 (GPU) neběží souběžně s měřením WI-022.
