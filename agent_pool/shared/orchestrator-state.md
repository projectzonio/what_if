# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-02 ~16:05 (orchestrátor pod pipeline, Claude Opus 5.5, effort medium = TEST uživatele; review WI-076 rework 1):**
- **WI-076 → done** (merge do main, approve commit `14bb9ef`, review `agent_pool/shared/reviews/WI-076.md`). Reviewer sám: ve worktree `console-dash-offline.json` `-Upstream none` PASS exit 0 (offline výjimka v checks), `dash-empty` FAIL 1, na viz INVALID RUN 3, `console-dash.json` viz PASS 24 kroků; na main `placement-ignore-slot` na `console-values.json` FAIL 1; poškozený stamp → oba `measure-reality1*` exit 1 bez slot locku; `compile-check.ps1` 0; `check.ps1` s přejmenovaným `artifacts/wi015/build` 47/47 a pod smyčkou 8× `dotnet build` 47/47. Řádek 7 (`build-client.ps1`) jako VÝJIMKA — rework nemění Unity, stamp ok. `artifacts/wi015/build` v main je aktuální (stamp `f655bd82…` ok), obnova netřeba.
- `orch-check` ve worktree padal jen na DUP z main `a84ba8d`, opraveno už `953b107`.
- Wiki `workshop-qa-lab.md` (expectUpstream, review v `sources:`), `log.md`, RAG případ `wi076-offline-oracle`; follow-up „stamp až po slotu“ označen vyřešený.
- **Nové tickety nevydány** (pokyn uživatele 14:50: mem vrstva má přednost); `pool.py next` = žádný připravený.

## Stav poolu
- `in_progress`: žádný. `review`: WI-017 (stopka uživatele 2026-11-28).
- `todo`: žádný. `blocked`: WI-008 (zrušen), WI-043 (GATE uživatele: validace elektro návrhu).

## Decisions inbox (user)
- **2026-12-02 ~17:00 (přes AI dohled), DOSLOVNĚ:** „založ tickety pro agy- vytvoření motokáry v blenderu. Ať vypadá hezky, ve hře použít lak z /race_game, motokáru spawnout na dráze a přístup z výtahu. Dílnu chci zapínat z /local_tools a IP měl změnit zonio agent, má k tomu nástroje.“
  - Výklad: (1) Výslovný pokyn zakládat tickety ruší blok z 14:50 jen pro tuto práci; ostatní nové tickety dál blokované, mem vrstva má přednost. (2) Tickety pro runner agy (Blender: model motokáry vzhledově pěkný; lak/materiál převzít z race_game, najdi kde; spawn motokáry na dráze; přístup z výtahu). Rozpad na tickety a pořadí je na tobě. (3) Dílna se má zapínat z `/local_tools` (cesta neupřesněna, dohledej; nejspíš launcher/skript do local_tools) a nesoulad IP (`.env` v zonio_app) má řešit zonio agent, který na to má nástroje; zonio agenta spawnuj podle trvalého pravidla z mem vrstvy (povolení platí), `zonio_app` z what_if je jinak read-only a `.env` nepřepisuj sám. (4) Subagenti v orchestraci dál NE, Opus medium test běží.
- **2026-12-02 ~14:50 (přes AI dohled):** zpracováno → `USER_DECISIONS.md` § „Pokyn uživatele 2026-12-02 ~14:50“. Platí: orchestrace Opus (medium = test), subagenti v orchestraci NE (BUG-02 vypuštěn), BUG-01 + zkrácení `ORCH_RULES` jen prozkoumat, nové tickety blokované do dokončení mem vrstvy.
- **2026-12-02 ~12:30**, **2026-12-01 ~22:50 „A“**, **2026-12-01 ~16:10/16:20**: zpracováno (`USER_DECISIONS.md`). `.env` v `zonio_app` z what_if nepřepisovat; IP přepisuje uživatel (`sync-bench-ip.js`).
- **2026-12-01 16:05:** orchestraci vede okno supervizoru, ruční relace jen AI dohled.
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016; WI-017 rework až po stopce. Fáze 2 ADR-018 až před vyřazením race_game.

## Pending manual tests
- WI-017 (stopka uživatele 2026-11-28) — nic na něm nezávisí.
- WI-056 (done): reálná klávesnice v Dílně — Enter/F1 otevře konzoli, Esc zavře, kurzor se vrátí; při otevřené konzoli zmizí spodní nápověda WASD.
- WI-065 + WI-072 (done): `//spawn weather` → deska uvnitř budovy (slot f0-s0) se štítkem; `//control <unit> bme temp 18.5` → štítek i `//values` 18.5 °C. `//spawn light` + `//control <unit> button press` → `relay ON`/`OFF`.
- WI-066 (done): `//dash` — celoobrazovkový přehled, Esc vrátí do hry se zamčeným kurzorem; prohlížeč se neotevře.

## Pending from the user
- **Mem vrstva „nebyla dostatečná“ (14:50):** co konkrétně chybí, uživatel neřekl. Doporučení: další krok = audit podle skillu `wi-cleanup` (`audit-memory-layer.py` je PASS, orch takeover 28893 B) se zaměřením na velikost převzetí a duplicity mezi `ORCH_RULES` supervizoru a skillem; výsledek jako návrh uživateli, ticket až na jeho pokyn.
- **Fáze 0 zúžená (ZONIO-REQ-002, `pool-supervisor.js`):** jen BUG-01 (lehčí profil / kvótové volení modelu orchestrátora) a zkrácení `ORCH_RULES`; bez subagentů. Po „ano“ orchestrátor napíše request podle `agent_pool/shared/requests/README.md`.
- Validace elektro návrhu (GATE WI-043) + otázky: WI-057 §7, WI-058 §5, WI-059 §5, WI-060 §6.
- `zonio_app/vanilla_v1.11/.env` `MQTT_BROKER_URL` vs. Wi-Fi → `run-lab -Upstream zonio` končí `env_ip_mismatch`; přepis `sync-bench-ip.js --ip <ip>` dělá uživatel (`-Upstream viz` funguje).
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. Čekej na pokyn uživatele k mem vrstvě (viz Pending from the user): po něm napiš ticket/request; do té doby nové funkční tickety NEVYDÁVEJ (pokyn 14:50). Kandidáti na později: placement na střed slotu + krok oraclu „teleport k `{lastUnit}`“ (`follow-ups.md` § WI-072), `ElevatorPanel`, rozpad WI-043.
2. Follow-upy: `follow-ups.md` § WI-064/065/066/072 a § „Z review WI-075 / WI-076“ (flaky `unitsDelta` po offline běhu, osiřelý slot lock po `build-client.ps1`); úklid worktree hotových ticketů (WI-054..076 kromě 017; `wi-cleanup`, junctiony v `shared-assets` nemazat — `git worktree remove` na junction smaže cíl).
3. Test effort medium: porovnej `loop-stats.py --session <id>` relací 2026-12-02 ~15:00 (high), ~16:00 a ~16:05 (medium).
4. Na konci relace `trim-handover.py`, `wiki-rag-gate.py --end` (exit 0) a přepiš tento soubor.
