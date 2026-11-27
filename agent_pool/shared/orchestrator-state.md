# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-27 (orchestrátor pod supervizorem): RG-237 je v `race_game` schválený (`82e6df00`), v `what_if` přidány tickety `WI-027..WI-032` a předána první dávka `WI-027`, `WI-028`, `WI-029` do plné kapacity (5/6 jednotek).**
- **Předaná dávka (čeká na doběhnutí workerů pod supervizorem):**
  - `WI-027` (`Implementation`, 3 j., `sonnet/medium`, `--gpu no`, worktree `D:/workspace/what_if-worktrees/claude-WI-027`): import výstupu RG-237 z `race_game` (`engine-unity/WhatIf`, `WhatIf.WorldGen`, `NightRacer.*`, nástroje, `WhatIf.sln`, `scripts/test.ps1`, `verify-hygiene.ps1`, `compile-check.ps1`).
  - `WI-028` (`Research`, 1 j., `sonnet/medium`, `--gpu no`, worktree `D:/workspace/what_if-worktrees/claude-WI-028`): Zonio Lab Realita 1 — lokální baseline, tabulka zdrojů pravdy a čtecí kontrakt `ZonioReadObserver` + `/v0/zonio/*` (`architecture/workshop/ZONIO-REALITY1-BASELINE.md`).
  - `WI-029` (`Research`, 1 j., `sonnet/medium`, `--gpu no`, worktree `D:/workspace/what_if-worktrees/claude-WI-029`): Zonio Lab Realita 1 — protokol opakovatelného A/B experimentu `Grow LED + weather` a evidence pro pool (`architecture/workshop/ZONIO-AB-EXPERIMENT-PROTOCOL.md`).
- **Navazující fronta v `task_pool.json` (`todo`, čekají na závislosti):** `WI-030` (`WhatIf.Workshop.Server` `ZonioReadObserver` + `/v0/zonio/*` + `/viewer/`, závisí na `WI-028`), `WI-031` (`tools/zonio-lab/` A/B runner, závisí na `WI-029`), `WI-032` (Unity Dílna Realita 1 uGUI panel + 3D stůl + 5stavový automat, závisí na `WI-027`, `WI-030`).
- **Stav ostatních ticketů:** `WI-017` v `review` (čeká na ruční jízdu uživatele v `race_game`, neblokuje); `WI-008` `blocked` (zrušen). `codex-AL-07` worktree (`codex/al-07-registry-validation`) nedotčen.
- **Nástroje orchestrátora upravené na `main` (`f2d9c47`):** `tools/review/branch-scope.py` (`engine-unity/WhatIf/`, výjimka `assets/original/` s `PROVENANCE.json` do 10 MB) a `tools/knowledge/brief-graph-check.py` (`engine-unity/WhatIf/`).
- **Disk C: (PD-007):** nezapisovat a nemazat. `TEMP`/`TMP`/`TMPDIR` vždy jen pro daný proces na `<worktree>/artifacts/tmp/temp`. Tato relace sama na C: vědomě nic nezapsala ani nesmazala (kromě systémových logů samotného harnessu).

## Decisions inbox (user)
- **2026-11-26 (research/gemini/zonio-lab-reality1-20261126.md, `0cbbcbe`):** podklad k Realitě 1 Zonio Labu (simulace v `npm`, backend `what_if` jen čte, Unity + `.js` zobrazovač, bez WebView). Není zdroj pravdy; po review `WI-028` a `WI-029` předložit uživateli jen ty volby, které skutečně potřebují jeho slovo (čtecí cesta `:4174` vs `:3000` proxy, tolerance A/A, případné změny v `zonio_app`, brána k fyzickému HW testu).
- **2026-11-25 ~17:10 (přes dohled), doslova:** „Pipeline nightracer zapni, pouze ticket RG-237, který blokuje WI tickety. Po merge 237 stop RG pipeline a pokračuj ve WI. Ve WI chci nasadit zonio sim- tímto směrem vydávat tickety. Orchestrátor mulže aktivovat zonio agenta pro info o sim ( v případě potřeby).“
  - **Hlavní směr:** nasazení Zonio sim (Realita 1 Dílny, D-019, D-029, D-038, D-043) do What If + import RG-237. Tickety `1a–5` z `PLANET_SECTOR.md` §9 počkají, pokud je směr nepotřebuje.
  - **Zonio agent / čtení `zonio_app`:** jen čtení, `zonio_app` neměnit, žádný build, žádné povely simulaci ani skutečným jednotkám. Změny v `zonio_app` jen navrhnout uživateli.
- **Nezodpovězené otázky z 2026-11-25 (neblokují):**
  - `TEMP` v `scripts/_common.ps1` přímo (odpověď ano -> malý ticket `sonnet/low`).
  - Rozsah interaktivity zobrazovače v Realitě 1 (D-043) — doptat se při zakládání dalších interaktivních kroků po `WI-030`/`WI-032`.
  - Datová páteř (`zonio:261`), CC0 pro data Dílny (doporučení odložit na F4), katalog `PROVISIONAL`/`CALIBRATED` pro realitu 2, zda `audit/` je jen rejstřík ID.

## Pending manual tests
- **WI-017 jízda v motokárové hale** (neblokuje žádný ticket): v `D:/workspace/race_game-worktrees/claude-WI-017` spustit `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-manual.ps1 -Kart`. Otázky: vyjede auto z boxů a dá se objet kolo? Drží bariéry? Nejsou zatáčky R = 5 m moc ostré? Běží obraz plynule?

## Pending from the user
- Push do `projectzonio/what_if`: uživatel 2026-11-24 řekl ne, vše zůstává lokálně.

## Next step
1. **Zrevidovat doběhnutou dávku `WI-027`, `WI-028`, `WI-029`:**
   - **`WI-027`:** zkontrolovat čistotu historie (0 `kn5|ac_|car-profile`), odstranění 5 probe souborů a `scene.meta`, `scripts/check.ps1`, `scripts/verify-hygiene.ps1`, `branch-scope.py`, `WhatIf.sln`, 4× `compile-check.ps1`. Po approve aktualizovat wiki (`what-if-project`, `workshop`, nová stránka pro importovaný Unity/Vehicle základ) + `lint-wiki.js` + `build-rag-index.js` + `evaluate_rag.py`.
   - **`WI-028`:** ověřit ≥ 5 citací `path:line` v `zonio_app` a soulad DTO s `ProtocolModels.cs` (`JsonUtility`). Po approve propsat do `wiki/entity/workshop.md`, sepsat brief a uvolnit `WI-030` (`WhatIf.Workshop.Server` `ZonioReadObserver` + `/v0/zonio/*` + `/viewer/`).
   - **`WI-029`:** ověřit ≥ 5 citací v `run-grow-led-soak.mjs` a `soak/*`. Pokud protokol ukáže mezeru vyžadující úpravu `zonio_app`, předložit ji uživateli (`WAIT_USER` jen pokud bez ní `WI-031` nemůže běžet); jinak sepsat brief a uvolnit `WI-031` (`tools/zonio-lab/` A/B runner).
2. **Po approve `WI-027` a `WI-030`:** sepsat brief a uvolnit `WI-032` (Unity Dílna Realita 1 uGUI panel + 3D pracovní stůl + 5stavový NPC automat, `--gpu yes`).
3. **Po verdiktu jízdy `WI-017`:** OK -> přenést/mergnout `KartTrack.cs` + `WorkshopKart` do `what_if`, `pool.py approve WI-017`, aktualizovat wiki `workshop` (`KartTrack.cs`, pravidlo platnosti měření); FAIL -> `## Rework 2` v `race_game`/`what_if`.
4. **Po odpovědi uživatele na `TEMP` v `scripts/_common.ps1`:** ano -> malý ticket (`sonnet/low`).
