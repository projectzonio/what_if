# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-05 (Claude Opus, úklid paměťové vrstvy podle auditu `artifacts/tmp/project-memory-cleanup-audit-20261205.md`):** hold PD-010 vynucuje `pool.py` (`execution_policy.hold`: role Implementation/Architecture, výjimky WI-077..082; `next` HOLD, `queue`/`handoff` odmítnou; test `tests/knowledge/test_pool_hold.py`). `wi-qa` offline = `zonioPosts == 0`. PD-001/PD-006 nesou otevřené výklady, WI-043 `block_reason` cituje rozpor validace. RAG: úryvky bez frontmatteru, značka historie, eval kontroluje znění a hrany (`mem20261205-*`). Sdílená paměť `D--workspace` má účinné odkazy.

**2026-12-05 (Codex): z handoffu Zonio Dílna založeny WI-083 až WI-094 a ZONIO-REQ-004 až 007.**

- Podklady jsou v hlavním checkoutu pod `artifacts/handoffs/zonio-dilna-20261205/` (`01-nalezy.md`, `02-plan-realizace.md`). Rozsah, DAG, vlastněné cesty a výsledkové testy jsou v poolu a odpovídajících briefech. WI-083 izoluje závadu od spawnu po FW reakci. WI-084 až WI-089 a WI-093 pokrývají identitu, MQTT klienty, umístění, montáž, vazby a hologram. WI-090 až WI-092 pokrývají elektro graf, kabeláž a osvětlení; WI-094 je společný scénář.
- Předchozí rozhodnutí o paměťové vrstvě jsou u vlastníků v PD-002/004/008/010 a `decisions/USER_DECISIONS.md` (D-049). Launcher WI-082 má poslední změřenou evidenci v `agent_pool/shared/reviews/WI-082.md`.

### Zonio lookup ledger

| Fáze | Stav a cesta | Důkaz a přechod |
| --- | --- | --- |
| Podklady k AI Bridge | **OK** pro základní postup. Zonio RAG `AI Bridge fw-lab Home Sim Config Gate sandbox Dílna what_if` našel AI Bridge a wiki o Home Sim/Gate. | Otevřeny `.agents/skills/ai-bridge/SKILL.md` a `references/control-api-cheatsheet.md`. Přechod po zmapování sandboxové hranice a lab akcí. |
| Hranice Zonio požadavků | **PARTIAL**. Dotazy `Light light_switch blind_controller native MQTT discovery chip id session Config Gate pending link-bridge press ESP-NOW` a `session-registry scoped snapshot stream default AI bridge mqtt:publish topic owner light_switch v4 simple_button LinkBridge ESP-NOW blind_controller` našly části FW/crypto kontextu. | Rozsah ověřen přímo v `simulace/fw_twin_cpp/viz/{server,session-registry,ai-routes,link-bridge}.mjs`, firmware protokolech a webové obsluze `mqtt:publish`. Index z 2. 12. hlásí stáří. Přechod po založení konkrétních požadavků. |
| Živá shoda spawnu, klientů a FW | **MISS** pro aktuální běh. Handoff dokládá předchozí dílčí cesty. | Další retrieval spouští WI-083 s konkrétní session a rodinou, potom WI-084/WI-085 podle prvního selhání. Zvýraznění routeru použito pro volbu skillu, pracovní postup z `use-zonio-knowledge`, dotažení faktů ze zdrojů. |

## Stav poolu
- WI-083 je `todo` jako výzkum. WI-084 až WI-094 jsou `blocked` podle PD-010. Elektro WI-090 přímo závisí na stále blokovaném WI-043 a další kabelové kroky na WI-090. Dřívější blokery WI-008 a WI-017 bez změny. Nové tickety nemají dispatch.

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
- **Audit 2026-12-05, rozhodnutí uživatele:** (1) bez kvóty Claude orchestraci čekat, nebo smí agy (Gemini Hydrogen místo Opus, PD-004 vs `runner-agy.md` § Kdo volí runner); (2) platí race_game „Standing mandate“ měnit acceptance experimentů i tady (PD-001); (3) hold PD-010 drží Implementation + Architecture, Research (WI-083) projde — potvrdit; (4) PD-006 vs `research-rules.md` §9 = dva druhy výstupu — potvrdit; (5) elektro gate WI-043: `USER_DECISIONS.md:314` „prošel“ vs `:299`/`:330` „blokováno“.
- Validace elektro návrhu (GATE WI-043) + otázky: WI-057 §7, WI-058 §5, WI-059 §5, WI-060 §6.
- **Smazat `C:/agent_pool/` (PD-007 incident WI-077):** jen jeden testovací render motokáry; smazat smí jen uživatel.
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. Připrav WI-083 k samostatnému předání. V živém sandboxu dolož první přerušený článek a podle výsledku upřesni připravené ZONIO-REQ-004/005. Ověř kompatibilitu prostředí přes Zonio preflight a respektuj případnou překážku z ZONIO-REQ-003.
2. ZONIO-REQ-003: až zonio lane hlásí hotovo, ověř `git -C D:/workspace/zonio_app log` + `run-lab.ps1 -Upstream zonio -Oracle tools/whatif-workshop/oracle/console-values.json` PASS sám, připiš `## Uzavřeno`.
3. Úklid worktree hotových ticketů vč. `claude-WI-077/078/079/080/081/082` (`wi-cleanup`, junctiony v `shared-assets` nemazat).
4. Funkční tickety uvolňuj podle PD-010 a závislostí. U kabeláže zachovej bránu WI-043. Na konci relace `trim-handover.py`, `wiki-rag-gate.py --end` (exit 0) a přepiš tento soubor.
