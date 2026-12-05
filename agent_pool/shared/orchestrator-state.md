# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-05 ~16:57 (Claude Opus, spuštěno supervizorem):** v dávce nebylo nic k review. WI-083 dostal brief `## Prepared handoff — 2026-12-05`: pořadí oracle kroků (umí jen `{lastUnit}`), nezávislý MQTT klient ve scratch, preflight a ZONIO-REQ-003 = INVALID RUN, rozpočet 4 lab běhy po ≤ 300 s. Vlastnictví rozšířeno o volitelný `tools/whatif-workshop/oracle/zonio-mqtt-diag.json`. Proběhl `pool.py handoff WI-083`. Do worktree byly zkopírovány gitignorované vstupy `artifacts/handoffs/zonio-dilna-20261205/`. Launch-line: sonnet, effort high, `--gpu yes` (run-lab spouští Unity přehrávač, supervizor to z briefu nepoznal). Další tickety uvolnit nešlo: zbytek drží hold PD-010 nebo blokery.

**2026-12-05 (Claude Opus, úklid paměťové vrstvy):** hold PD-010 vynucuje `pool.py` (`execution_policy.hold`, test `tests/knowledge/test_pool_hold.py`). `wi-qa` offline = `zonioPosts == 0`. RAG značka historie, eval `mem20261205-*`.

**2026-12-05 (Codex):** z handoffu Zonio Dílna založeny WI-083 až WI-094 a ZONIO-REQ-004 až 007 (podklady `artifacts/handoffs/zonio-dilna-20261205/`, jen hlavní checkout + worktree WI-083).

### Zonio lookup ledger

| Fáze | Stav a cesta | Důkaz a přechod |
| --- | --- | --- |
| Podklady k AI Bridge | **OK** pro základní postup. Zonio RAG `AI Bridge fw-lab Home Sim Config Gate sandbox Dílna what_if` našel AI Bridge a wiki o Home Sim/Gate. | Otevřeny `.agents/skills/ai-bridge/SKILL.md` a `references/control-api-cheatsheet.md`. Přechod po zmapování sandboxové hranice a lab akcí. |
| Hranice Zonio požadavků | **PARTIAL**. Dotazy `Light light_switch blind_controller native MQTT discovery chip id session Config Gate pending link-bridge press ESP-NOW` a `session-registry scoped snapshot stream default AI bridge mqtt:publish topic owner light_switch v4 simple_button LinkBridge ESP-NOW blind_controller` našly části FW/crypto kontextu. | Rozsah ověřen přímo v `simulace/fw_twin_cpp/viz/{server,session-registry,ai-routes,link-bridge}.mjs`, firmware protokolech a webové obsluze `mqtt:publish`. Index z 2. 12. hlásí stáří. Přechod po založení konkrétních požadavků. |
| Živá shoda spawnu, klientů a FW | **MISS** pro aktuální běh. Handoff dokládá předchozí dílčí cesty. | Další retrieval spouští WI-083 s konkrétní session a rodinou, potom WI-084/WI-085 podle prvního selhání. Zvýraznění routeru použito pro volbu skillu, pracovní postup z `use-zonio-knowledge`, dotažení faktů ze zdrojů. |

## Stav poolu
- WI-083 je předaný (queued, worktree `claude-WI-083`) a čeká na spuštění supervizorem. WI-084 až WI-094 jsou `blocked` podle PD-010. Elektro WI-090 závisí na blokovaném WI-043. WI-008 a WI-017 se nezměnily.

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
- **ZONIO-REQ-004/005 předat zonio lane podle reprodukce WI-083. ZONIO-REQ-006/007 předat zonio lane pro dotykový twin a ESP-NOW** (postup a soubory v [rejstříku](requests/README.md)).
- **Konec holdu PD-010:** úklid paměťové vrstvy podle předání 2026-12-03 proveden; uvolnění nových funkčních ticketů jen na pokyn uživatele (zapsat do PD-010).
- **PD-004 workeři:** `preferred_model=opus` mají i WI-021, WI-024, WI-037, WI-077, WI-080, ačkoli původní záznam vyhrazuje Opus WI-006/WI-010 — potvrdit „Opus na ticket s důvodem v briefu“, nebo vrátit Sonnet.
- **Fáze 0 zúžená (ZONIO-REQ-002, `pool-supervisor.js`):** jen BUG-01 a zkrácení `ORCH_RULES`; po „ano“ napsat request podle `requests/README.md`. Do requestu přidat: `ORCH_RULES` „uvolni do plné kapacity“ má respektovat hold projektu (what_if ho vynucuje `pool.py`, PD-010).
- Audit 2026-12-05: odpovědi uživatele 1–5 zpracovány (D-050, `decisions/USER_DECISIONS.md` „Odpovědi uživatele 2026-12-05“): bez kvóty Claude přepnout na agy; acceptance mění orchestrátor jen při jediném řešení (PD-001); WI-083 je další; `research/gpt/` = výzkum herních mechanik (PD-006); elektro nevalidované, WI-043 čeká na WI-083+.
- Validace elektro návrhu (GATE WI-043) + otázky: WI-057 §7, WI-058 §5, WI-059 §5, WI-060 §6.
- **Smazat `C:/agent_pool/` (PD-007 incident WI-077):** jen jeden testovací render motokáry; smazat smí jen uživatel.
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. Zrevidovat WI-083 (`orch-check.py WI-083 --worktree D:/workspace/what_if-worktrees/claude-WI-083`). Otevřít ≥ 5 citovaných `path:lines` v `architecture/workshop/ZONIO-MQTT-DIAGNOSTIC.md` a příkazy nezávislého MQTT klienta spustit sám (PD-009). Run-lab s `console-values-light.json` zopakovat sám. INVALID RUN kvůli IP benche = ZONIO-REQ-003, ne FAIL workera. Po schválení podle doložené hranice upřesnit ZONIO-REQ-004/005 a briefy WI-084/WI-085 a založit wiki stránku k dokumentu.
2. ZONIO-REQ-003: až zonio lane nahlásí hotovo, ověř `git -C D:/workspace/zonio_app log` a sám spusť `run-lab.ps1 -Upstream zonio -Oracle tools/whatif-workshop/oracle/console-values.json` (PASS). Pak připiš `## Uzavřeno`.
3. Ukliď worktree hotových ticketů, včetně `claude-WI-077..082` (`wi-cleanup`). Junctiony v `shared-assets` nemaž.
4. Funkční tickety WI-084+ uvolňuj jen podle PD-010 (pokyn uživatele) a závislostí. Bránu WI-043 zachovej. Na konci relace spusť `trim-handover.py` a `wiki-rag-gate.py --end` a tento soubor přepiš.
