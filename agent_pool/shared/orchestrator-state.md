# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-05 ~19:40 (Claude Opus, převzetí od supervizoru; dávka WI-084/095/096 ještě neběžela):**
- K revizi nic nebylo. WI-084, WI-095 a WI-096 jsou předané (`todo`/pending) a supervizor je spustí po této relaci. Znovu se nehandoffují.
- Pokyn uživatele ~19:10 „Mem vrstvu je potřeba zase uklidit, kompletně“ je zpracovaný:
  - `decisions/USER_DECISIONS.md` § 2026-11-28: u D1, E3/E4, průřezů MTP–ELM, topologie záloh, „2–3× 10–15 kW“ a R1/R2/R3 je poznámka „Překonáno/Otevřeno 2026-12-05, D-051“. Text uživatele je beze změny.
  - `wiki/entity/workshop-elektro.md`: na začátku je účinný stav podle D-051 a v §3–§5 je označené, co je překonané. Záznam je ve `wiki/log.md`.
  - Hold PD-010 je ukončený. V `AGENTS.md`, `wi-orchestrator` SKILL §0 a `wiki/concept/memory-layer-hygiene.md` je poznámka „žádný aktivní hold od 2026-12-05“. Mechanismus v `pool.py` zůstává.
  - Kontrola: audit-memory-layer PASS (0 dup, 0 contra, 0 dead paths), lint-wiki 0 fatal, evaluate_rag 110/110.
- Úklid worktree: odstraněny `claude-WI-077, 079, 080, 081, 083`, všechny mergnuté a čisté. U 079/081/083 git hlásil „Filename too long“ (Unity Library), proto `cmd /c rmdir /s /q "\\?\D:\..."` a `git worktree prune`. **WI-078 a WI-082** jsem nechal: oba mají změněný `Workshop.unity` (pravděpodobně uložil editor). Před smazáním zjisti, zda změna nese něco, o co nesmíme přijít.
- Kapacita je plná (1 implementační + 2 research). `pool.py next`: žádný připravený ticket.

### Zonio lookup ledger

| Fáze | Stav a cesta | Důkaz a přechod |
| --- | --- | --- |
| Podklady k AI Bridge | **OK** pro základní postup. Zonio RAG `AI Bridge fw-lab Home Sim Config Gate sandbox Dílna what_if` našel AI Bridge a wiki o Home Sim/Gate. | Otevřeny `.agents/skills/ai-bridge/SKILL.md` a `references/control-api-cheatsheet.md`. Přechod po zmapování sandboxové hranice a lab akcí. |
| Hranice Zonio požadavků | **PARTIAL**. Dotazy `Light light_switch blind_controller native MQTT discovery chip id session Config Gate pending link-bridge press ESP-NOW` a `session-registry scoped snapshot stream default AI bridge mqtt:publish topic owner light_switch v4 simple_button LinkBridge ESP-NOW blind_controller` našly části FW/crypto kontextu. | Rozsah ověřen přímo v `simulace/fw_twin_cpp/viz/{server,session-registry,ai-routes,link-bridge}.mjs`, firmware protokolech a webové obsluze `mqtt:publish`. Index z 2. 12. hlásí stáří. Přechod po založení konkrétních požadavků. |
| Živá shoda spawnu, klientů a FW | **MISS** pro aktuální běh. Handoff dokládá předchozí dílčí cesty. | Další retrieval spouští WI-083 s konkrétní session a rodinou, potom WI-084/WI-085 podle prvního selhání. Zvýraznění routeru použito pro volbu skillu, pracovní postup z `use-zonio-knowledge`, dotažení faktů ze zdrojů. |

## Stav poolu
- Běží: WI-084, WI-095 a WI-096 (předáno 2026-12-05 ~19:10). Blokované: WI-043 (brána elektro), WI-085/088/089/097 (ZONIO-REQ-005/006/007/004) a WI-090 (WI-043). WI-008 a WI-017 se nezměnily (zrušené).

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
- **Validace elektro (bod 12, GATE WI-043):** po WI-095 položit uživateli číslované otázky ze závěru `research/claude/wi095-elektro-r4-odpovedi-20261205.md` (jen 2+ řešení, s výchozí odpovědí). Bez „ano“ WI-043 nestartuje.
- **ZONIO-REQ-004 je teď kritická cesta:** WI-097 (a WI-085 přes ZONIO-REQ-005) čekají na zonio lane.
- **ZONIO-REQ-003 předat zonio lane** (AI dohled nebo uživatel): IP brokeru přes `sync-bench-ip.js`; zonio relace v `D:/workspace/zonio_app` s promptem „Mám požadavek z paralelního projektu. Žádost leží v what_if/agent_pool/shared/requests/ZONIO-REQ-003-bench-ip-auto-sync.md“.
- **ZONIO-REQ-004/005 předat zonio lane** (mezera potvrzena a upřesněna z WI-083). ZONIO-REQ-006/007 předat zonio lane pro dotykový twin a ESP-NOW** (postup a soubory v [rejstříku](requests/README.md)).
- **PD-004 workeři:** `preferred_model=opus` mají i WI-021, WI-024, WI-037, WI-077, WI-080, ačkoli původní záznam vyhrazuje Opus WI-006/WI-010 — potvrdit „Opus na ticket s důvodem v briefu“, nebo vrátit Sonnet.
- **Fáze 0 zúžená (ZONIO-REQ-002, `pool-supervisor.js`):** jen BUG-01 a zkrácení `ORCH_RULES`; po „ano“ napsat request podle `requests/README.md`. Do requestu přidat: `ORCH_RULES` „uvolni do plné kapacity“ má respektovat hold projektu (what_if ho vynucuje `pool.py`, PD-010).
- Audit 2026-12-05: odpovědi uživatele 1–5 zpracovány (D-050, `decisions/USER_DECISIONS.md` „Odpovědi uživatele 2026-12-05“): bez kvóty Claude přepnout na agy; acceptance mění orchestrátor jen při jediném řešení (PD-001); WI-083 je další; `research/gpt/` = výzkum herních mechanik (PD-006); elektro nevalidované, WI-043 čeká na WI-083+.
- **Smazat `C:/agent_pool/` (PD-007 incident WI-077):** jen jeden testovací render motokáry; smazat smí jen uživatel.
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. Zreviduj WI-084, WI-095 a WI-096 podle `wi-orchestrator` §1. U WI-084 spusť sám oracle `zonio-spawn-identity.json`, k tomu mutant a `-Upstream none`. U WI-095/096 otevři aspoň 5 citací. U WI-095 zkontroluj, že každý průřez má zdroj (bod 10).
2. Po WI-095: polož uživateli otázky k bodu 12 (WAIT_USER jen tehdy, když nic jiného neběží). Po „ano“ doplň scope a acceptance WI-043 podle rozpadu E1–E4 z WI-095, spusť `pool.py retry WI-043`, uprav brief a předej ticket. Do `wiki/entity/workshop-elektro.md` doplň výsledek WI-095/096. Poznámky „Překonáno“ v UD § 2026-11-28 nech, jen připiš odkaz na hotový dokument.
3. Po WI-084 `done` uvolni WI-086 (závisí na WI-084), potom WI-087. WI-097/085 až po uzavření ZONIO-REQ-004/005; výsledkový test z „Hotovo, když“ spusť sám.
4. U worktree WI-078/082 rozhodni o změněném `Workshop.unity`, pak je odstraň. Starší worktree `claude-WI-054..076` (done) ukliď stejně, junctiony v `shared-assets` nemaž.
5. Na konci spusť `trim-handover.py` a `wiki-rag-gate.py --end` a tento soubor přepiš.
