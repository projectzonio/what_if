# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-27 (orchestrátor pod supervizorem): Review + merge + approve `WI-035` (`engine-unity/WhatIf/.gitignore`), aktualizace wiki/RAG (`what-if-unity-vehicle-base.md`, `evaluate_rag.py` 43/43), `pool.py next` prázdné (žádný připravený `todo` ticket).**
- **Schváleno a mergnuto:**
  - `WI-035` (`agent/claude/WI-035`, `agent_pool/shared/reviews/WI-035.md`): `branch-scope.py` exit `0` (`failures=0 unlisted=1`, outbox), do `engine-unity/WhatIf/.gitignore:1-10` doplněny `[Ll]ibrary/`, `[Uu]ser[Ss]ettings/`, `[Tt]emp/`, `[Oo]bj/`, `[Bb]uild/`, `[Bb]uilds/`, `[Ll]ogs/`, `.utmp/` při zachování stávajících pravidel (`:11-25`); `git check-ignore -v` pro všech 8 vzorů exit `0`; `scripts/verify-hygiene.ps1` s dočasnými soubory v `Library/` a `UserSettings/` ve worktree exit `0` (`1865 files clean`, poté uklizeno); `scripts/check.ps1` exit `0` (`37/37 runners passed in 90 s`).
- **Wiki & RAG:** aktualizováno `wiki/entity/what-if-unity-vehicle-base.md` (doplněny `engine-unity/WhatIf/.gitignore` a `agent_pool/shared/reviews/WI-035.md` do `sources:` a popis `.gitignore`), `wiki/log.md`, `agent_pool/shared/follow-ups.md` (`WI-035` označeno `[x]`), přidán případ `wi-unity-gitignore` do `tools/knowledge/rag-evaluation.v1.json`; `brief-graph-check.py WI-035` (`1/1` pokrytí), `lint-wiki.js` (`0` fatal), `build-rag-index.js` (`4639` chunků, `863` zdrojů), `evaluate_rag.py` (`43/43 pass`), `rag-query.js --query "engine-unity/WhatIf/.gitignore"` vrací `what-if-unity-vehicle-base.md` (5.) a `reviews/WI-035.md` (6.).
- **Stav poolu:** `33` `done`, `1` `review` (`WI-017`, čeká na ruční jízdu uživatele v `race_game`, neblokuje), `1` `blocked` (`WI-008`, zrušen uživatelem). `pool.py next`: žádný připravený `todo` ticket; nic nepředáno, protože další tickety čekají na rozhodnutí uživatele v `Decisions inbox` nebo na verdikt `WI-017`.
- **Disk C: (PD-007):** nezapisovat a nemazat. `TEMP`/`TMP`/`TMPDIR` vždy jen pro daný proces na `<worktree>/artifacts/tmp/temp`. Tato relace na C: vědomě nic nezapsala ani nesmazala (kromě systémových logů samotného harnessu).

## Decisions inbox (user)
- **Z `WI-034` (neblokuje ostatní, ale blokuje založení dalšího A/B ticketu):** stávající `D:/workspace/zonio_app/simulace/fw_twin_cpp/build/fw_twin_grow_led_v4_candidate.exe` (`2026-07-21`) vrací `500: {"status":"error"}` na Gate config POST; zda chcete v `zonio_app` přebuildit `*_candidate.exe` ze shodného FW schématu pro úspěšný živý A/B běh nad kandidátem.
- **Neuzavřená otázka k Realitě 1:** zda „Plně interaktivní“ v Unity Realitě 1 znamená jen interaktivní zobrazení (přepínání křivek, časové okno, výběr běhu/událostí — jako `/viewer/` v `WI-033`, v souladu s D-019/D-043), nebo i posílání řídicích zásahů do Zonio simulace (pak je třeba upravit D-019/D-043).
- **Nezodpovězené otázky z 2026-11-25:**
  - `TEMP` v `scripts/_common.ps1` přímo (odpověď ano -> malý ticket `sonnet/medium`).
  - Datová páteř (`zonio:261`), CC0 pro data Dílny (doporučení odložit na F4), katalog `PROVISIONAL`/`CALIBRATED` pro Realitu 2, zda `audit/` je jen rejstřík ID.

## Pending manual tests
- **WI-017 jízda v motokárové hale** (neblokuje žádný ticket): v `D:/workspace/race_game-worktrees/claude-WI-017` spustit `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-manual.ps1 -Kart`. Otázky: vyjede auto z boxů a dá se objet kolo? Drží bariéry? Nejsou zatáčky R = 5 m moc ostré? Běží obraz plynule?

## Pending from the user
- Push do `projectzonio/what_if` i `zonio_app`: nepushovat, vše zůstává lokálně (včetně lokálního commitu `61a133b` v `zonio_app/simulace`).

## Next step
1. **Po verdiktu jízdy `WI-017`:** OK -> přenést/mergnout `KartTrack.cs` + `WorkshopKart` do `what_if`, `pool.py approve WI-017`, aktualizovat wiki `workshop`; FAIL -> `## Rework 2` v `race_game`/`what_if`.
2. **Po odpovědi uživatele na položky v `Decisions inbox`:** založit a předat navazující tickety (přebuildění `*_candidate.exe` v `zonio_app` / rozsah interaktivity Unity Reality 1 / `TEMP` v `scripts/_common.ps1` / otevřené otázky z 2026-11-25).
