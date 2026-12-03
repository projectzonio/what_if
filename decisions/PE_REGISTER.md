# PE register — Planetary Engine PE-001..020

Registr architektonických rozhodnutí baseline. Stav a doporučení pocházejí z Final §7 (`research/gpt/final_for_orchestrator.md:802-826`) a z `architecture/MASTER_BASELINE.md` (MB) §4. Final uvádí, že ID PE nenahrazují původní identifikátory rozhodnutí v GPT dokumentech (`research/gpt/final_for_orchestrator.md:805`).

- **Accepted-conditional** = **převzatý stav GPT** (Final §7 „Conditional“, `research/gpt/final_for_orchestrator.md:802-826`): směr je základ baseline za podmínek ve sloupci „Podmínka“. **Není to formální přijetí ADR** — to dělá jen uživatel (MB §4; PD-001) a jeho stav je ve sloupci „ADR“ → `decisions/ADR/README.md`. Stav PE se tu nemění; rozhodnutí z 2026-11-24 (UD:5-19) se promítají do stavu ADR: ADR-001 Accepted (D-042), ADR-002 Accepted (D-042), ADR-008, ADR-010, ADR-013 Accepted pro rozhodnuté body.
- **Needs research** = kontrakt chybí nebo existuje jen jako neověřený kandidát blokátoru.
- **Rejected** žádné PE nemá. Zamítnuté varianty jsou v MB §4.1.
- Validace V1–V8 podle MB §9 a Final §8 (`research/gpt/final_for_orchestrator.md:844-892`). Žádný scénář zatím neproběhl. Všechna čísla v podkladech jsou návrh, nezměřeno.
- Blokátory: B1 `architecture/blockers/B1-cross-island-interaction.md`, B2 `…/B2-causal-recovery.md`, B3 `…/B3-mutation-activation.md`, B4 `…/B4-cross-domain-transitions.md`. Rozhodnutí uživatele: `decisions/USER_DECISIONS.md` (UD). Rejstřík rozhodnutí a rozporů: `decisions/DECISION_LOG.md` (WI-021).

| PE | Název | Doporučení (Final §7) | Stav (převzatý z Final §7, ne přijetí ADR) | ADR | Blokátor | Validace | Otevřené rozhodnutí uživatele | Podmínka | Zdroj |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| PE-001 | Kanonická časová osa | Jedna logická osa na větev | Accepted-conditional | ADR-001, ADR-010 | – | V1 | – (USER-002/003 rozhodnuty, UD:10, UD:25; ADR-010 Accepted) | Čas serveru 1:1, jedna rychlost na sdílenou větev (Accepted); bez bublin, i v kampani (D-029) | Final:807; `:143-162` |
| PE-002 | Reprezentace času | `i128 WorldInstant` | Accepted-conditional | ADR-001, ADR-002, ADR-012 | – | V1 | – (OQ-04 rozhodnut, UD:16; ADR-001 a ADR-002 Accepted, D-042) | `i128`, J2000 TT, q = 1/(1,44 × 10⁹) s; R1 uzavřen; vektory ERFA splněny (WI-026); přetečení a wire kód otevřené | Final:808; `:427-431` |
| PE-003 | Regionální postup | Nezávislé potvrzené watermarky | Accepted-conditional | ADR-010 | B3 (definice `W`, B3:16), B2 (monotonie, B2:25) | V1 | – | Definice `W` a monotonie při obnově | Final:809; `:148-151` |
| PE-004 | Prostorové souřadnice | Hierarchie frame/cell/local | Accepted-conditional | ADR-007, ADR-002 | – | V2 | – (USER-001 rozhodnut D-037: obojí); OQ-05 jako validační parametr (UD:210) | Velikost buňky `2^15 m` je návrh, nezměřeno | Final:810; `:432-446` |
| PE-005 | Gravitace | Specializovaní provideři, jednotné skládání | Accepted-conditional | ADR-003 | – | V2 | USER-008 (UD:104-109) | Znaménkové konvence C-07; vlastník skládání rozhodnut D-035 (Physics) | Final:811; `:165-189`, `:580-585` |
| PE-006 | Fyzikální autorita | Nezávislá autorita ostrova | Accepted-conditional | ADR-006, ADR-004 | B1 | V3 | OQ-06 (UD:32-37), OQ-19 (UD:132-137) | Protokol kontaktu (PE-017) a migrace; rozpor R3 | Final:812; `:190-221` |
| PE-007 | Identita entity | Trvalá, nezávislá na reprezentaci | Accepted-conditional | ADR-005 | B4 (B4:60) | V5, V6 | – | Formát ID a jedinečnost napříč větvemi | Final:813; `:224-240` |
| PE-008 | Stav entity | Verzovaný, komponentově vlastněný | Accepted-conditional | ADR-005 | B4 (B4:17-19) | V3, V6 | – | Komponentová autorita (INT-06) | Final:814; `:241-256` |
| PE-009 | Plánovač | Hierarchický multirate | Accepted-conditional | ADR-010 | – | V1 | – (USER-003 uzavřen, strop 1×, UD:10) | Vynucení limitů domén (INT-10); rozpor R6 | Final:815; `:293-327` |
| PE-010 | Determinismus | Tříúrovňový kontrakt D1–D3 | Accepted-conditional | ADR-015 | B2 (B2:28) | V5 | OQ-32 (UD:146-151), OQ-24 (UD:139-144) | Rozdělení D2/D3; recovery kontrakt | Final:816; `:330-361` |
| PE-011 | Mutace | Journal + aktivace podle závislostí | Accepted-conditional | ADR-013 | B3 | V4 | – (USER-005, USER-004 rozhodnuty, UD:18-19; ADR-013 Accepted) | Kandidát B3 projde V4 | Final:817; `:259-290` |
| PE-012 | Distribuovaná migrace | Oddělené přenosy regionu, entity a domény | Accepted-conditional | ADR-009, ADR-004 | B1 (B1:19, B1:40) | V3, V5 | – | Atomický přenos ostrova (C-05); převod nezávislý na backendu (INT-11); pořadí fencingu K9/R7 | Final:818; `:482-493` |
| PE-013 | Obnova | Konzistentní kauzální řez | Needs research | ADR-008 | B2 | V5 | OQ-24 (UD:139-144); USER-009 rozhodnut (UD:17; ADR-008 Accepted) | Kandidát B2 projde V5 | Final:819; `:506-520` |
| PE-014 | Fidelity | Doménové přechody se zachováním veličin | Accepted-conditional | ADR-014 | B4 | V6 | OQ-18 (UD:167-172) | Kontrakty vazby mezi modely (Final §5.3) | Final:820; `:364-407`, `:680-698` |
| PE-015 | Replikace | Autoritativní snapshoty s časem a revizí | Accepted-conditional | ADR-011, ADR-012 | B3 (B3:18) | V8 | USER-010 (UD:125-130) | Cílové platformy klienta | Final:821; `:521-530` |
| PE-016 | Vazba na prostředí | Verzované časové vzorky | Accepted-conditional | ADR-007, ADR-014 | B3 (B3:26, B3:44), B4 (B4:42) | V7 | USER-006 (UD:111-116), USER-007 (UD:118-123), OQ-18 (UD:167-172), OQ-33 zbytek po D-036 (UD:160-165) | Zpětná vazba entit (INT-09) | Final:822; `:458-481` |
| PE-017 | Interakce mezi ostrovy | Explicitní protokol autority interakce | Needs research | ADR-006 | B1 | V3 | OQ-06 (UD:32-37) | Kandidát B1 projde V3 | Final:823; `:637-659` |
| PE-018 | Mezidoménové transakce | Explicitní transakce/sága | Needs research | ADR-014 | B4 (B4:45-56) | V4, V6 | – (USER-004, USER-005 rozhodnuty, UD:18-19; víceregionální až s PE-018) | Kandidát B4 projde V4/V6 | Final:824; `:713-725` |
| PE-019 | Větvení | Identita, historie a replay podle větve | Needs research | ADR-008 (fork) — **samostatné ADR chybí** | B2 (B2:56), B4 (B4:65-70) | V5 | Operace odvozených větví (UD:153-158); USER-001 rozhodnut D-037 | `ForkRecord` (MB §3.10); merge a povýšení otevřené | Final:825; `:699-712` |
| PE-020 | Přetížení | Explicitní politika degradace a selhání | Needs research | **žádné ADR** | – (žádný kandidátní kontrakt) | – | OQ-19 (UD:132-137) | Politika degradace chybí; blokátory uplatňují fail-closed (MB §3.12) | Final:826; `:753-763` |

## Souhrn

- Accepted-conditional: PE-001..012, PE-014, PE-015, PE-016 (15).
- Needs research: PE-013, PE-017, PE-018, PE-019, PE-020 (5).
- Shoda s Final §7: „Conditional“ → Accepted-conditional, „Needs research“ beze změny (`research/gpt/final_for_orchestrator.md:807-826`; MB §12 bod 1).
- **Doporučení pro uživatele (MB §4):** PE-013, PE-017 a PE-018 převést na Accepted-conditional až po projití hlavních bran B2 V5, B1 V3 a B4 V4/V6. Final podmiňuje formální baseline rozhodnutími a validačními kritérii u kritických rozporů (`research/gpt/final_for_orchestrator.md:986-988`). Změna stavu PE je rozhodnutí uživatele.
- **Mezery v ADR:** PE-019 (větvení) má jen část ve ADR-008 a PE-020 (přetížení) nemá ADR ani kandidátní kontrakt. Návrh na nové ADR patří orchestrátorovi.

## Odkazy

- ADR index: `decisions/ADR/README.md`
- Baseline: `architecture/MASTER_BASELINE.md` §4, §9, §10
- Rozhodnutí uživatele: `decisions/USER_DECISIONS.md`
