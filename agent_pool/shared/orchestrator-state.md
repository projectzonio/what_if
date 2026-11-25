# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-25 odpoledne (orchestrátor pod supervizorem): WI-026 schválen a mergnutý, D-042 provedeno. Nic neběží a žádný ticket není připravený.**
- **WI-026 `done`** (`agent_pool/shared/reviews/WI-026.md` kolo 3): rework 2 = čisté `rustfmt` (přeformátované `743bf65` je bajtově shodné s větví), brány zelené ve worktree i na main po merge (17/17, hygiene 688 souborů, lint 0 fatal, RAG 35/35).
- **D-042 účinné:** ADR-001 `Accepted` bez podmínky vektorů (otevřené: přetečení, wire kód, body 3–6 V1), ADR-002 `Accepted` (otevřené: IERS, relativistická konvence, umístění převodů; SPICE/JPL odloženo D-039). Srovnané: ADR, README ADR, DECISION_LOG, MB ř. 88, 167, 172, 214, 308, PE_REGISTER, UD, wiki `whatif-core-rust` a `planetary-engine-research`. Stav PE-002 zůstává `Accepted-conditional` (tak ho má Final §7).
- **RG-237 uvolněn uživatelem** (inbox níže, 14:50). Tady se teď nic nezakládá: RG-237 je ticket race_game (příprava, do what_if nezapisuje).
- **WI-017** technicky OK, v `review` (čeká na jízdu, nemergováno). **WI-008** `blocked` = zrušen. Bez pushe na GitHub (uživatel).
- **Disk C: (PD-007):** nezapisovat a nemazat. Postup, který se osvědčil: Bash bez heredoců, soubory přes Write do `artifacts/tmp`, `TEMP`/`TMP`/`TMPDIR` jednoho procesu na `D:/workspace/what_if/artifacts/tmp/temp`. Tato relace sama na C: vědomě nic nezapsala ani nesmazala; neměřeno, co píše harness a dotnet.

## Decisions inbox (user)
- **2026-11-25 14:50 (přes dohled), doslova:** „Ok, tg-237 můžeš uvolnit“. RG-237 je v race_game od teď `todo` (nahrazuje „2. Ne“); brief chybí a pipeline race_game je OFF. Pozor: RG-237 je jen příprava (whitelist, dry-run filter-repo), do what_if nezapisuje. Import je samostatný WI ticket a teprve po něm může 1a (`PLANET_SECTOR` §9). Nic nezakládat předem, po schválení RG-237 zadat import.
- **Odpovědi uživatele 2026-11-25 po 14:13 (přes dohled), doslova:** „1. Rust na disk D, disk C čeká fyzická výměna (kondice 85%, je na konci životnosti- proto je zákaz zápisu. Mazání z disku C je ještě horší, než zápis) / 2. Ano / 3. Ano“. Výklad dohledu:
  - Zpracováno 2026-11-25: 1 -> D-041 a PD-007, 2 -> D-042, 3 -> D-043. Znovu se neptat.
- **Nové otázky (z minulé relace, 2026-11-25, zatím bez odpovědi, nic neblokují):** (1) `AGENTS.md` ř. 16 dřív zakazoval měnit `$env:TEMP`. To by zápis na C: vynucovalo (`check.ps1` a testy tam soubory tvoří a mažou), proto je nově povolené jen pro jeden proces a jen do `<worktree>/artifacts/tmp/temp`. Souhlas? (2) Má se přesměrování TEMP vložit přímo do `scripts/_common.ps1` (check, build, test, hygiene pak na C: do TEMP nesáhnou bez ohledu na to, kdo je spustí)? Doporučeno ano, malý ticket. (3) Mimo What If: transcripty a snapshoty Claude Code (`C:/Users/Lukas/.claude`, TEMP) a cache dotnet/NuGet se zapisují na C: i dál; přesun (např. `CLAUDE_CONFIG_DIR`, `NUGET_PACKAGES`) je změna prostředí uživatele.
- **Pokyn uživatele 2026-11-25:** „po uvolnění ticketů se má orchestrátor vypnout, po dokončení workerů znovu zavolat -> review -> rework/release ticketů -> vypnout“. Na workery ani měření nečekej s otevřeným oknem.
- **Pokyn uživatele 2026-11-25 (přes dohled):** „Pak potřebuji zablokovat RG tickety a nechat k práci pouze WI“ a „Budeš moje spojka s PC, jsem v práci a tato session je na /remote-control. Zapni supervizor.“ Výklad dohledu: RG tickety `blocked`, jen WI; workery dostává přednostně agy (`launch-line` ke každému handoffu/reworku); uživatel není u PC, jízdu WI-017 teď neudělá („6. Nejsem u pc“), nekonči kvůli ní `WAIT_USER`.
- Datová páteř (zonio:261) a CC0 pro data Dílny: doporučení odložit na F4; D-036 se týká jen dat s licencí BSD a public domain, ne CC-BY / ShareAlike ani herního obsahu.
- Realita 1 (Zonio lab): reality jsou rozhodnuté (D-029, D-038) a fyzika také (D-043), chybí jen rozsah interaktivity. Doptat se až při zakládání ticketu na zobrazovač.
- **`audit/`**: jen rejstřík ID, nebo také zakázaný?
- Dílna: katalog `PROVISIONAL`/`CALIBRATED` v realitě 2.

## Pending manual tests
- **WI-017 jízda v motokárové hale** (neblokuje žádný ticket): v `D:/workspace/race_game-worktrees/claude-WI-017` spustit `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-manual.ps1 -Kart`. Otázky: vyjede auto z boxů a dá se objet kolo? Drží bariéry? Nejsou zatáčky R = 5 m moc ostré? Běží obraz plynule?

## Pending from the user
- Push do `projectzonio/what_if`: uživatel 2026-11-24 řekl ne, vše zůstává lokálně.

## Next step
1. **Po verdiktu jízdy WI-017:** OK -> merge obou větví (`--no-ff`), ověřit, že `workshop-v1` (`d962464`) je předkem what_if main, `pool.py approve WI-017 --evidence agent_pool/shared/reviews/WI-017.md`, wiki `workshop` (`KartTrack.cs`, `sync-car.ps1` + `package-plugins.ps1`, pravidlo platnosti měření), RAG případ. FAIL -> `## Rework 2`, změnit mechanismus, ne záplatovat.
2. **Až bude RG-237 schválený v race_game** (pipeline race_game je OFF, brief tam chybí, do té doby nic): založit WI ticket na import sjednoceného generátoru podle jeho výstupu; po něm teprve 1a–5 z `PLANET_SECTOR` §9 v tom pořadí. Drobnosti pro ticket 2 jsou ve `follow-ups.md`.
3. **Po odpovědi na otázku 2 v inboxu** (TEMP v `scripts/_common.ps1`): ano -> malý ticket (sonnet low).
4. Bez rozhodnutí uživatele nové tickety nezakládat (položky ve `follow-ups.md` jsou drobnosti a patří k ticketu, který ty soubory stejně otevře).
