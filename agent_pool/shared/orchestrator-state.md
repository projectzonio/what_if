# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-05 ~22:50 (Claude Opus, spuštěno supervizorem; review WI-086 Rework 1):**
- **WI-086 schválen.** Merge `73e71ce`, review `agent_pool/shared/reviews/WI-086.md`. `orch-check` 5/5, `check.ps1` 48/48. Serverové testy WI-086 reviewer pustil 37×, FAIL v žádném. Oracle `spawn-catalog-placement.json -Upstream viz` 3× PASS, mutant `catalog-altg-broken` FAIL, `-Upstream none` INVALID RUN, `zonio-spawn-identity.json` PASS. Wiki `workshop-units.md` má sekci WI-086 a doplněné `sources:`, RAG případ `wi086-catalog-placement`, `wiki-rag-gate` PASS 115/115.
- Nález → `follow-ups.md`: `ZonioTelemetryTests` (`TelemetryMockUpstream.Start`) občas padne s `HttpListenerException` (2/37 běhů). Jde o předexistující závod o port, mimo WI-086.
- **WI-087 předán** (opus/high, GPU, runner auto). Brief § „Prepared handoff — 2026-12-05“ obsahuje pasti WI-084/086 a rozšířený ownership (`ZonioRequestStore/UnitRegistry/ControlClient.cs`, Console, `ZonioWorkshopClient.cs`, `WorkshopSpawn*` testy). Přílohy `artifacts/handoffs/zonio-dilna-20261205/` jsou zkopírované do worktree.
- Úklid z předchozích relací platí: adresáře worktree WI-078/082 zůstaly (dlouhé cesty), WI-054..076 jsou dál zaregistrované. Worktree WI-084 a WI-086 jsou mergnuté a lze je odstranit.

### Zonio lookup ledger

| Fáze | Stav a cesta | Důkaz a přechod |
| --- | --- | --- |
| Podklady k AI Bridge | **OK** pro základní postup. Zonio RAG `AI Bridge fw-lab Home Sim Config Gate sandbox Dílna what_if` našel AI Bridge a wiki o Home Sim/Gate. | Otevřeny `.agents/skills/ai-bridge/SKILL.md` a `references/control-api-cheatsheet.md`. Přechod po zmapování sandboxové hranice a lab akcí. |
| Hranice Zonio požadavků | **PARTIAL**. Dotazy `Light light_switch blind_controller native MQTT discovery chip id session Config Gate pending link-bridge press ESP-NOW` a `session-registry scoped snapshot stream default AI bridge mqtt:publish topic owner light_switch v4 simple_button LinkBridge ESP-NOW blind_controller` našly části FW/crypto kontextu. | Rozsah ověřen přímo v `simulace/fw_twin_cpp/viz/{server,session-registry,ai-routes,link-bridge}.mjs`, firmware protokolech a webové obsluze `mqtt:publish`. Index z 2. 12. hlásí stáří. Přechod po založení konkrétních požadavků. |
| Živá shoda spawnu, klientů a FW | **MISS** pro aktuální běh. Handoff dokládá předchozí dílčí cesty. | Další retrieval spouští WI-083 s konkrétní session a rodinou, potom WI-084/WI-085 podle prvního selhání. Zvýraznění routeru použito pro volbu skillu, pracovní postup z `use-zonio-knowledge`, dotažení faktů ze zdrojů. |

## Stav poolu
- Běží (předán ~22:50): WI-087. Další připravený není: WI-097/085 čekají na ZONIO-REQ-004/005, ostatní na uživatele nebo zonio lane.
- Blokované: WI-043 (bod 12), WI-085/088/089/097 (ZONIO-REQ-005/006/007/004), WI-090 (WI-043). WI-008 a WI-017 se nezměnily.

## Decisions inbox (user)
- Pokyn 2026-12-05 ~19:10 („Mem vrstvu je potřeba zase uklidit, kompletně“) je zpracovaný 2026-12-05 ~19:40, viz Resume here. Doslova a se zpracováním: `decisions/USER_DECISIONS.md` § „Pokyn uživatele 2026-12-05 ~19:10“.
- Pokyn 2026-12-05 ~18:30 (PD-010 zrušen, elektro body 3–11) zpracován: D-051, `decisions/USER_DECISIONS.md` § „Pokyn uživatele 2026-12-05 ~18:30“.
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
- **Validace elektro (bod 12, GATE WI-043): otázky Q1–Q9 položeny 2026-12-05 ~20:00** (závěrečný blok relace, text v `research/claude/wi095-elektro-r4-odpovedi-20261205.md` §Z2). Bez „ano“ WI-043 nestartuje.
- **Stahování (WI-095):** datasheety SolaX X3-Ultra a TriplePower a KB k paralelu do `artifacts/tmp/solax-manuals/`, k tomu ČEZ Připojovací podmínky VN a PPDS Příloha 4. Bez nich zůstávají parametry `neověřeno` a Q1 nejde ověřit.
- **WI-098 QK2–QK5** (konstrukce v1, detail `research/claude/wi098-konstrukce-model.md` §5): QK2 stavba okamžitá (A, výchozí) / postupná s materiálem (B); QK3 budovu mění kdokoli v Dílně (A, výchozí) / jen vlastník (B); **QK4 architektura → ADR:** konstrukční žurnál v C# `WhatIf.Workshop.Server` s JSON kontraktem (A, výchozí) / rovnou v Rust jádře (B); QK5 odebrání se závislostmi odmítnout (A, výchozí) / kaskáda (B). Chybějící vstupy: pravidla krabic, lišt a chrániček; katalog skladeb zdí a desek; ceny ve výkazu ano/ne. Po odpovědích ADR konstrukce (K0) a tickety K1–K3.
- **WI-096 Q1** (plan_maker pro podnikání: (a) nechat, (b) opravit v zonio lane, (c) archivovat; výchozí a) a **Q2** (konstrukce v1 = budova + elektro; výchozí ano, WI-098 s ním počítá).
- **ZONIO-REQ-004 je teď kritická cesta:** WI-097 (a WI-085 přes ZONIO-REQ-005) čekají na zonio lane.
- **ZONIO-REQ-003 předat zonio lane** (AI dohled nebo uživatel): IP brokeru přes `sync-bench-ip.js`; zonio relace v `D:/workspace/zonio_app` s promptem „Mám požadavek z paralelního projektu. Žádost leží v what_if/agent_pool/shared/requests/ZONIO-REQ-003-bench-ip-auto-sync.md“.
- **ZONIO-REQ-004/005 předat zonio lane** (mezera potvrzena a upřesněna z WI-083). ZONIO-REQ-006/007 předat zonio lane pro dotykový twin a ESP-NOW** (postup a soubory v [rejstříku](requests/README.md)).
- **PD-004 workeři:** `preferred_model=opus` mají i WI-021, WI-024, WI-037, WI-077, WI-080, ačkoli původní záznam vyhrazuje Opus WI-006/WI-010 — potvrdit „Opus na ticket s důvodem v briefu“, nebo vrátit Sonnet.
- **Fáze 0 zúžená (ZONIO-REQ-002, `pool-supervisor.js`):** jen BUG-01 a zkrácení `ORCH_RULES`; po „ano“ napsat request podle `requests/README.md`. Do requestu přidat: `ORCH_RULES` „uvolni do plné kapacity“ má respektovat hold projektu (what_if ho vynucuje `pool.py`, PD-010).
- Audit 2026-12-05: odpovědi uživatele 1–5 zpracovány (D-050, `decisions/USER_DECISIONS.md` „Odpovědi uživatele 2026-12-05“): bez kvóty Claude přepnout na agy; acceptance mění orchestrátor jen při jediném řešení (PD-001); WI-083 je další; `research/gpt/` = výzkum herních mechanik (PD-006); elektro nevalidované, WI-043 čeká na WI-083+.
- **Smazat `C:/agent_pool/` (PD-007 incident WI-077):** jen jeden testovací render motokáry; smazat smí jen uživatel.
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. Zreviduj WI-087: `orch-check.py WI-087`. `WhatIf.Workshop.Server.Tests` spusť sám aspoň 10× (TEMP na D:). Oracle `zone-fixture-mounts.json -Upstream viz` 3×, mutant z outboxu musí dát FAIL, `-Upstream none` INVALID RUN, `spawn-catalog-placement.json` a `zonio-spawn-identity.json` dál PASS. Ověř, že nová pole jdou přes `CloneUnit`/`CloneResponse`. Pokud žaluzie skončí INVALID RUN kvůli chybějící podpoře ve `viz`, zapiš mezeru do ZONIO-REQ-007. Po approve doplň wiki (`workshop-units.md` + případně nová stránka Fixtures) a RAG případ.
2. WI-097/085 uvolni až po uzavření ZONIO-REQ-004/005. Follow-up `TelemetryMockUpstream` retry založ jako malý ticket (sonnet/low), až bude volná kapacita a nebude kolidovat s WI-087 (`tests/WhatIf.Workshop.Server.Tests/`).
3. Po odpovědích k bodu 12 (přijdou přes Decisions inbox): zapiš je do UD, D-xxx a briefu WI-043. Do scope WI-043 zapracuj WI-095 Z1/§6, WI-096 T1/T2 a R3 z WI-098, pak `pool.py retry WI-043` a handoff. Napiš nový ZONIO-REQ FVE multi-inverter (`follow-ups.md`).
4. Po odpovědích QK2–QK5: napiš ADR konstrukce (K0) jako `Proposed`/`Accepted` podle verdiktu a založ K1 (`wi098` §3).
5. Starší worktree WI-054..076 prověř (mergnuté, čisté → `git worktree remove`), worktree WI-084 a WI-086 po ověření odstraň. Zbylé adresáře WI-078/082 smaž, až to půjde (dlouhé cesty).
6. Na konci spusť `trim-handover.py` a `wiki-rag-gate.py --end`, pak tento soubor přepiš.
