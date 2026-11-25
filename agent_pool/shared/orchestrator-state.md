# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-25 po 14:13 (orchestrátor pod supervizorem): odpovědi uživatele zapsané, WI-026 vydán rework 2 (jen formátování).**
- **WI-026:** kolo 2 = technicky OK (`agent_pool/shared/reviews/WI-026.md`), brány a sondy sedí na `743bf65`. `rustfmt 1.11.0` (stejný commit jako rustc 1.100.0) je nainstalovaný v `D:/tools/rust`; na nových souborech hlásí rozdíly (astro 7, leap 6, testy 32), ve starém `lib.rs` 12 (výjimka briefu). Ticket `in_progress`, brief `## Rework 2`, model sonnet medium, main mergnutý do větve. Formátuje worker, protože orchestrátor vlastní úpravu nesmí schválit. Sondy kola 2: `artifacts/tmp/wi026-review/` (`r2/`, `probe.rs`, `mut.py`, `rc.py`, `oracle.py`), git-ignored.
- **Disk C: (PD-007):** nezapisovat a nemazat. Orchestrátor pracuje v Bash bez heredoců a PowerShellu, scratch v `artifacts/tmp`, `TEMP`/`TMP`/`TMPDIR` jednoho procesu na `D:/workspace/what_if/artifacts/tmp/temp`. Je v `AGENTS.md`, skillu `wi-worker` a briefu WI-026.
- **Zápisy na C: v této relaci, přiznané:** před zákazem `check.ps1`, hygiene a PowerShell s TEMP na C:, here-documenty Git Bash a soubor `/tmp/o.txt`, který jsem i smazal. Po zákazu jeden dotaz nástroje PowerShell na proměnné (než jsem přešel na Bash). Neměřeno, co píše sám harness (transcripty, snapshoty shellu) a dotnet (`C:/Users/Lukas/.dotnet`, NuGet).
- **Zapsáno:** D-041 (rustfmt na D:), D-042 (ADR-001 bez podmínky a ADR-002 `Accepted`, **účinné až schválením WI-026**), D-043 (fyzika reality 1 mimo server); dříve D-039 (V1 varianta A, SPICE/JPL odloženo k nebeské mechanice) a D-040 (bez časové kapsle a bubliny, nahrazuje výklad kapsle v D-038). ADR-001, ADR-002, README ADR, MB §10, UD, wiki a RAG případ `wi-decisions-039-040` srovnané. ADR-002 zůstává `Proposed`, ADR-001 `Accepted (conditional)`, dokud WI-026 neprojde.
- **WI-017** technicky OK, v `review` (čeká na jízdu, nemergováno). **WI-008** `blocked` = zrušen. Žádný jiný připravený ticket. Bez pushe na GitHub (uživatel).

## Decisions inbox (user)
- **Odpovědi uživatele 2026-11-25 po 14:13 (přes dohled), doslova:** „1. Rust na disk D, disk C čeká fyzická výměna (kondice 85%, je na konci životnosti- proto je zákaz zápisu. Mazání z disku C je ještě horší, než zápis) / 2. Ano / 3. Ano“. Výklad dohledu:
  - Zpracováno 2026-11-25: 1 -> D-041 a PD-007, 2 -> D-042, 3 -> D-043. Znovu se neptat.
- **Nové otázky (z této relace, zatím bez odpovědi, nic neblokují):** (1) `AGENTS.md` ř. 16 dřív zakazoval měnit `$env:TEMP`. To by zápis na C: vynucovalo (`check.ps1` a testy tam soubory tvoří a mažou), proto je nově povolené jen pro jeden proces a jen do `<worktree>/artifacts/tmp/temp`. Souhlas? (2) Má se přesměrování TEMP vložit přímo do `scripts/_common.ps1` (check, build, test, hygiene pak na C: do TEMP nesáhnou bez ohledu na to, kdo je spustí)? Doporučeno ano, malý ticket. (3) Mimo What If: transcripty a snapshoty Claude Code (`C:/Users/Lukas/.claude`, TEMP) a cache dotnet/NuGet se zapisují na C: i dál; přesun (např. `CLAUDE_CONFIG_DIR`, `NUGET_PACKAGES`) je změna prostředí uživatele.
- **RG-237 („2. Ne“, 2026-11-25):** zůstává `blocked`, neobcházet (nekopírovat generátor bez historie), race_game pipeline zůstává OFF. Znovu se neptat, dokud se uživatel neozve.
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
1. **Review WI-026 kolo 3** (až doběhne): `git diff 743bf65..větev -- rust` smí měnit jen `src/astro.rs`, `src/leap.rs`, `tests/v1_vectors.rs` a jen formát (ověř přeformátováním `743bf65` týmž rustfmt z D: do `artifacts/tmp`: výsledek musí být bajtově shodný s větví); `cargo fmt --check -p whatif-time` = rozdíly jen v `lib.rs` (12); branch-scope, test, clippy, `gen_v1_vectors.py --check`, check (jednou, TEMP na D:), hygiene. Sondy a mutace se neopakují. OK -> `git merge --no-ff`, `pool.py approve WI-026 --reviewer claude-opus-orchestrator --evidence agent_pool/shared/reviews/WI-026.md`, wiki `whatif-core-rust` (řádek `whatif-time`, moduly `astro` a `leap`, data a licence, do `sources:`; past UT1 s dut1 v přestupné sekundě), index, log, RAG případ.
2. **Hned po schválení WI-026 (D-042):** ADR-001 `Accepted` bez podmínky vektorů (zbytek: přetečení a wire kód), ADR-002 `Accepted` (otevřené: relativistická konvence, IERS, umístění převodů, SPICE/JPL odloženo D-039); README ADR ř. 17–18, DECISION_LOG vazba ADR -> D a D-021, MB ř. 88, 172, 214, 308, `PE_REGISTER.md` ř. 5 a 14, UD značka u OQ-04, wiki `planetary-engine-research` ř. 45 a 51.
3. **Po verdiktu jízdy WI-017:** OK -> merge obou větví (`--no-ff`), ověřit, že `workshop-v1` (`d962464`) je předkem what_if main, `pool.py approve WI-017 --evidence agent_pool/shared/reviews/WI-017.md`, wiki `workshop` (`KartTrack.cs`, `sync-car.ps1` + `package-plugins.ps1`, pravidlo platnosti měření), RAG případ. FAIL -> `## Rework 2`, změnit mechanismus, ne záplatovat.
4. **Až uživatel odblokuje RG-237:** založit tickety 1a–5 z `PLANET_SECTOR` §9 v tom pořadí; drobnosti pro ticket 2 jsou ve `follow-ups.md`. Dřív ne.
5. Bez rozhodnutí uživatele nové tickety nezakládat (položky ve `follow-ups.md` jsou drobnosti dokumentů a patří k ticketu, který ty soubory stejně otevře).
