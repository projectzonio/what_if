# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-02 ~23:20 (orchestrátor pod pipeline, Claude Opus 5.5):**
- **WI-082 schválen (`done`)**, merge do `main`, review `agent_pool/shared/reviews/WI-082.md`. Reviewer sám: `orch-check` 5/5, `compile-check` 0 chyb, `build-client` exit 0 (stamp `39d3d4a1…`), `kart-lap` reality2 PASS 34/34, mutanty `kart-track-flat` a `kart-autopilot-off` FAIL na kroku 19 `kartMaxY>=8.0` (actual 0,01), `kart-track-walk` reality1 PASS (`zonioPosts=0`, local posts=1), `console-values -Upstream none` INVALID RUN jako před; reality1 `kart-lap` PASS z kola 1 (rework mimo něj nesahal). Screenshoty most + bariéra prohlédnuty.
- Wiki `workshop-qa-lab` + `whatif-kart` (sekce WI-082), `log.md`, RAG případ `wi082-kart-lap-autopilot`; `wiki-rag-gate` 3/3 (97/97). Follow-upy `follow-ups.md:165/:183/:193` uzavřeny. Launcher `artifacts/wi015/build` na `main` přebuildován (stamp `39d3d4a1…`).
- `pool.py next`: nic připraveno → žádný handoff.

## Stav poolu
- Vše `done` kromě `blocked`: WI-008 + WI-017 (zrušeny), WI-043 (GATE elektro). Žádný worker neběží ani není předán.

## Decisions inbox (user)
- **2026-12-02 ~21:20 (přes AI dohled), DOSLOVNĚ:** „worker jede už 3. jízdu staré trati, orchestrátor ho nekiknul“ a „Ano, připiš to“. **Zpracováno 22:15:** WI-082 pokračuje jen na v2 po WI-081 (brief `## Návrat po WI-081`).
- **2026-12-02 ~20:50** nepálit tokeny na v1 → zpracováno (`USER_DECISIONS.md`, výše).
- **2026-12-02 ~19:55** trať v2 → zpracováno (`USER_DECISIONS.md`). Hold 14:50 pro tuto práci zrušen; ostatní nové funkční tickety dál blokované do dokončení mem vrstvy.
- **2026-12-02 ~17:00 a ~14:50:** zpracováno → `USER_DECISIONS.md`. Platí: orchestrace Opus, subagenti v orchestraci NE, BUG-01 + zkrácení `ORCH_RULES` jen prozkoumat.
- Starší (2026-12-01/02) zpracováno v `USER_DECISIONS.md`. `.env` v `zonio_app` z what_if nepřepisovat.
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016. Fáze 2 ADR-018 až před vyřazením race_game.

## Pending manual tests
- WI-056 (done): reálná klávesnice v Dílně — Enter/F1 otevře konzoli, Esc zavře, kurzor se vrátí; při otevřené konzoli zmizí spodní nápověda WASD.
- WI-065 + WI-072 (done): `//spawn weather` → deska uvnitř budovy (slot f0-s0) se štítkem; `//control <unit> bme temp 18.5` → štítek i `//values` 18.5 °C. `//spawn light` + `//control <unit> button press` → `relay ON`/`OFF`.
- WI-066 (done): `//dash` — celoobrazovkový přehled, Esc vrátí do hry se zamčeným kurzorem; prohlížeč se neotevře.
- WI-082 (done): launcher `artifacts/wi015/build` → patro 5 → motokára (F) zezadu u nízké bariéry: kamera nesmí vyskočit nad motokáru.
- WI-081 (done): launcher `artifacts/wi015/build` → patro 5 → trať v2: rampy, dva mosty s pilíři, chodník pod mostem do boxu, sloupce pneumatik a svodidla místo zdí; motokárou (F) z boxu po jižní rovince a přes nadjezd — nespadne z mostu, neprojede bariérou, bez schodů na rampách.
- (WI-078/079 motokára a trať v1: uživatel 19:55 „Motokáry fungují“ → uzavřeno.)

## Pending from the user
- **ZONIO-REQ-003 předat zonio lane** (AI dohled nebo uživatel): IP brokeru přes `sync-bench-ip.js`; zonio relace v `D:/workspace/zonio_app` s promptem „Mám požadavek z paralelního projektu. Žádost leží v what_if/agent_pool/shared/requests/ZONIO-REQ-003-bench-ip-auto-sync.md“.
- **Mem vrstva „nebyla dostatečná“ (14:50):** co chybí, uživatel neřekl. Doporučení: audit podle `wi-cleanup`; návrh uživateli, ticket až na pokyn.
- **Fáze 0 zúžená (ZONIO-REQ-002, `pool-supervisor.js`):** jen BUG-01 a zkrácení `ORCH_RULES`; po „ano“ napsat request podle `requests/README.md`.
- Validace elektro návrhu (GATE WI-043) + otázky: WI-057 §7, WI-058 §5, WI-059 §5, WI-060 §6.
- **Smazat `C:/agent_pool/` (PD-007 incident WI-077):** jen jeden testovací render motokáry; smazat smí jen uživatel.
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. ZONIO-REQ-003: až zonio lane hlásí hotovo, ověř `git -C D:/workspace/zonio_app log` + `run-lab.ps1 -Upstream zonio -Oracle tools/whatif-workshop/oracle/console-values.json` PASS sám, připiš `## Uzavřeno`.
2. Úklid worktree hotových ticketů vč. `claude-WI-077/078/079/080/081/082` (`wi-cleanup`, junctiony v `shared-assets` nemazat).
3. Nové funkční tickety jen na pokyn uživatele (hold z 14:50 na mem vrstvu platí); mem vrstva: audit podle `wi-cleanup` a návrh uživateli. Na konci relace `trim-handover.py`, `wiki-rag-gate.py --end` (exit 0) a přepiš tento soubor.
