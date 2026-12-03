# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-03 (orchestrátor, Claude Opus 5.5, přímo bez subagentů): úklid paměťové vrstvy podle předání uživatele** (`decisions/USER_DECISIONS.md` § „Pokyn uživatele 2026-12-03“, D-049).
- Účinné stavy přesunuty ze přepisovaného inboxu ke stálým vlastníkům: PD-004 (model orchestrátor vs. workeři), PD-008 (orchestrace bez subagentů), PD-010 (hold nových funkčních ticketů, výjimky 17:00 a 19:55), PD-002 (srovnané znění); runner = volba pipeline podle limitů (`runner-agy.md` § Kdo volí runner); D-048, D-049; ADR-017 bod 3 Accepted (D-045) v `decisions/ADR/README.md`; RZ-03/RZ-05 účinný stav D-029; PE registr odlišuje GPT Conditional od přijetí ADR.
- Skilly `wi-orchestrator`, `wi-qa`, runner přílohy, `.claude/agents/*` bez doporučení delegovat; registr `memory-rules.v1.json` hlídá stará znění (`contradicts`) a pravidlo `hold`. `build-rag-index.js` vypisuje `block_reason` v živém stavu ticketu. Historické návrhy (QA plán, buglist, GraphRAG nález, roadmapa, plány race_game) odkazují na účinný verdikt nebo opravu WI-068.
- Předchozí relace (2026-12-02 ~23:20): WI-082 `done`, launcher přebuildován (stamp `39d3d4a1…`); detail v `agent_pool/shared/reviews/WI-082.md`.

## Stav poolu
- Vše `done` kromě `blocked`: WI-008 + WI-017 (zrušeny), WI-043 (GATE elektro). Žádný worker neběží ani není předán.

## Decisions inbox (user)
- Pokyny 2026-12-02 (~14:50, ~17:00, ~19:55, ~20:50, ~21:20) a 2026-12-03 jsou doslova a se zpracováním v `decisions/USER_DECISIONS.md`; účinné stavy u vlastníků (PD-004, PD-008, PD-010, `runner-agy.md`), rejstřík D-048, D-049. Tady se neopakují.
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, velikost věže WI-016. Fáze 2 ADR-018 až před vyřazením race_game. `.env` v `zonio_app` z what_if nepřepisovat.

## Pending manual tests
- WI-056 (done): reálná klávesnice v Dílně — Enter/F1 otevře konzoli, Esc zavře, kurzor se vrátí; při otevřené konzoli zmizí spodní nápověda WASD.
- WI-065 + WI-072 (done): `//spawn weather` → deska uvnitř budovy (slot f0-s0) se štítkem; `//control <unit> bme temp 18.5` → štítek i `//values` 18.5 °C. `//spawn light` + `//control <unit> button press` → `relay ON`/`OFF`.
- WI-066 (done): `//dash` — celoobrazovkový přehled, Esc vrátí do hry se zamčeným kurzorem; prohlížeč se neotevře.
- WI-082 (done): launcher `artifacts/wi015/build` → patro 5 → motokára (F) zezadu u nízké bariéry: kamera nesmí vyskočit nad motokáru.
- WI-081 (done): launcher `artifacts/wi015/build` → patro 5 → trať v2: rampy, dva mosty s pilíři, chodník pod mostem do boxu, sloupce pneumatik a svodidla místo zdí; motokárou (F) z boxu po jižní rovince a přes nadjezd — nespadne z mostu, neprojede bariérou, bez schodů na rampách.
- (WI-078/079 motokára a trať v1: uživatel 19:55 „Motokáry fungují“ → uzavřeno.)

## Pending from the user
- **ZONIO-REQ-003 předat zonio lane** (AI dohled nebo uživatel): IP brokeru přes `sync-bench-ip.js`; zonio relace v `D:/workspace/zonio_app` s promptem „Mám požadavek z paralelního projektu. Žádost leží v what_if/agent_pool/shared/requests/ZONIO-REQ-003-bench-ip-auto-sync.md“.
- **Konec holdu PD-010:** úklid paměťové vrstvy podle předání 2026-12-03 proveden; uvolnění nových funkčních ticketů jen na pokyn uživatele (zapsat do PD-010).
- **PD-004 workeři:** `preferred_model=opus` mají i WI-021, WI-024, WI-037, WI-077, WI-080, ačkoli původní záznam vyhrazuje Opus WI-006/WI-010 — potvrdit „Opus na ticket s důvodem v briefu“, nebo vrátit Sonnet.
- **Fáze 0 zúžená (ZONIO-REQ-002, `pool-supervisor.js`):** jen BUG-01 a zkrácení `ORCH_RULES`; po „ano“ napsat request podle `requests/README.md`.
- Validace elektro návrhu (GATE WI-043) + otázky: WI-057 §7, WI-058 §5, WI-059 §5, WI-060 §6.
- **Smazat `C:/agent_pool/` (PD-007 incident WI-077):** jen jeden testovací render motokáry; smazat smí jen uživatel.
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. Z čerstvé relace spusť `python -X utf8 tools/knowledge/evaluate_rag.py` (případy `mem20261203-*` = ověřovací dotazy předání 2026-12-03, top 1) a podívej se na sousedy grafu zvlášť (`rag-query.js --json`, pole `neighbours`).
2. ZONIO-REQ-003: až zonio lane hlásí hotovo, ověř `git -C D:/workspace/zonio_app log` + `run-lab.ps1 -Upstream zonio -Oracle tools/whatif-workshop/oracle/console-values.json` PASS sám, připiš `## Uzavřeno`.
3. Úklid worktree hotových ticketů vč. `claude-WI-077/078/079/080/081/082` (`wi-cleanup`, junctiony v `shared-assets` nemazat).
4. Nové funkční tickety: hold PD-010 platí do pokynu uživatele. Na konci relace `trim-handover.py`, `wiki-rag-gate.py --end` (exit 0) a přepiš tento soubor.
