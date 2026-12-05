---
type: concept
sources:
  - tools/knowledge/audit-memory-layer.py
  - tools/knowledge/memory-rules.v1.json
  - tests/knowledge/test_audit_memory_layer.py
  - .claude/skills/wi-cleanup/SKILL.md
  - .claude/skills/wi-orchestrator/references/runner-claude.md
  - .claude/skills/wi-orchestrator/references/runner-agy.md
  - .agents/skills.json
  - .claude/agents/wi-explore.md
  - .claude/agents/wi-verify.md
  - AGENTS.md
  - .planning/what-if/docs/decisions.md
  - research/claude/env-gaps-20261129.md
updated: 2026-12-05
last_verified: 2026-12-03
status: implemented
aliases:
  - paměťová vrstva
  - mem vrstva
  - úklid paměťové vrstvy
  - rozpory a duplicity v pravidlech
  - hledání rozporů a duplikací
  - audit pravidel
  - memory layer hygiene
  - duplicate rules
  - instruction contradictions
  - vlastník pravidla
  - runner Claude agy
  - pojmenovaní subagenti
  - subagenti v orchestraci
---

# Hygiena paměťové vrstvy (jeden vlastník na pravidlo)

**Paměťová vrstva** = to, co agent čte při převzetí a co ho řídí: `AGENTS.md`, skilly
`.claude/skills/wi-*`, `agent_pool/README.md`, `.planning/what-if/README.md` a procesní
rozhodnutí PD-xxx v `.planning/what-if/docs/decisions.md`.

## Proč (nález 2026-11-29)

Audit orchestrátora (`research/claude/env-gaps-20261129.md` §3) našel převzetí ≈ 44 kB,
z toho ~35 % opakovaných pravidel (zdroje 5×, autonomie 4×, kapacita 4×, model 4×,
C:/TEMP 5×), kopie, které si odporovaly (skill tvrdil „no Unity ride“ po PD-009, „subagenti
jen Sonnet“ po PD-008), mrtvé cesty a názvy nástrojů Claude Code v jádru, kterým agy
nerozumí. Uživatel 2026-11-29: „založit cleanup (hledání rozporů a duplikací v mem vrstvě)“.

## Mechanismus (WI-054)

- **Registr** `tools/knowledge/memory-rules.v1.json`: pravidlo = `id`, `owner`
  (`soubor#kotva`), `signature` (regexy, které všechny sedí na každé znění pravidla),
  `facts` (hodnoty, které musí být všude stejné), `contradicts` (známé opačné znění),
  `allowed_pointers`. Plné znění stojí jen u vlastníka, jinde odkaz (`PD-002 — …`).
- **Nástroj** `tools/knowledge/audit-memory-layer.py` (stdlib, `--json`, `--root`,
  `--registry`): duplicity (blok mimo vlastníka delší než `pointer_max_chars`), rozpory,
  mrtvé cesty v backtickách (šablony `<x>`, `{a,b}`, `WI-0xx`, `01..08` se rozvinou na glob;
  výjimky s důvodem v registru), bajty převzetí orchestrátora a workera. Výsledek
  PASS / FAIL / **INVALID RUN** (chybí registr či soubor, kotva se posunula, signatura
  nesedí na vlastního vlastníka = audit svůj předmět nevidí, nikdy PASS).
- **Test** `tests/knowledge/test_audit_memory_layer.py`: vadné fixtury (duplicita, různé
  hodnoty, opačné znění, mrtvá cesta) → FAIL, chybějící vstupy → INVALID RUN, a skutečný
  registr nad repem → PASS (hlídá, že se vrstva znovu nerozjede).
- **Postup** skill `wi-cleanup`; orchestrátor audit pouští při převzetí (`wi-orchestrator` krok 0.4).

## Neutrální jádro a runner přílohy

Jádro píše „nástroj pro zápis souborů“, „běh na pozadí s notifikací“. Co to znamená
v konkrétním runneru: `.claude/skills/wi-orchestrator/references/runner-claude.md`
(Write/Edit, `run_in_background`, Monitor) a `runner-agy.md` (skilly přes
`.agents/skills.json`, `--conversation`). `runner-agy.md` § „Kdo volí runner“ je
vlastník pravidla o runneru: Claude Code / agy volí pipeline automaticky podle
aktuálních limitů (uživatel 2026-12-03; dřívější „Claude výchozí, agy podle limitů“
z 2026-12-01 je historie). Volba runneru není model orchestrace (PD-004).

agy samo načítá `AGENTS.md` (hierarchicky ke kořeni repa) a skilly z `.agents/`;
`.agents/skills.json` s cestou `.claude/skills` mu zpřístupní `wi-*` bez kopie. Ověřeno
2026-12-01 dvěma dotazy agy 1.5.16: se souborem nabídl `wi-cleanup, wi-knowledge,
wi-orchestrator, wi-worker`, bez něj jen vestavěné skilly. `.claude/agents/` ani hooky
Claude Code agy nečte.

## Subagenti (PD-008): orchestrace bez nich

**Účinný stav 2026-12-03:** orchestrační relace pracuje přímo (Opus), bez paralelních
subagentů; hloubka a práce do repa jdou přes ticket. Důvod (uživatel 2026-12-02 a
2026-12-03, zkušenost, ne měření): pět paralelních Sonnet High agentů s 60–120 k kontextu
stálo za validaci dvou ticketů ≈ 14 USD, přímý běh Opus High obvykle 4–7 USD.

Historie: WI-054 zavedl `.claude/agents/wi-explore.md` a `wi-verify.md`, WI-055
`wi-qa-run.md` (vzor Zonio, [[external-tools-zonio]]); definice a hook D-047 zůstávají,
v orchestraci se nevolají.

## Novější pokyn má přednost (2026-12-03)

Při rozporu dvou pokynů uživatele ke stejné věci platí novější. Vlastník pravidla (PD-xxx)
nechá původní záznam, připíše účinný stav s datem a řekne, co nahrazuje; kopie jinde jsou
jen odkaz. Registr hlídá známá stará znění polem `contradicts` (subagenti, výchozí runner)
a pravidlo `hold` (PD-010).

## Hold vynucuje pool (2026-12-05)

Hold uživatel ukončil 2026-12-05 ~18:30 (D-051) a klíč je smazaný. Mechanismus zůstává pro případný další hold.
Pravidlo zůstává v PD-010; `task_pool.json` `execution_policy.hold` nese jen jeho stav (role, výjimky).
`pool.py next` hlásí HOLD a `queue`/`handoff` nový ticket té role odmítnou, takže ho neobejde ani
pokyn supervizoru „uvolni do plné kapacity“ (`ORCH_RULES` v `pool-supervisor.js`, jiné repo).
Test `tests/knowledge/test_pool_hold.py`.

## Mimo rozsah auditu

Briefy, prompty a `agent_pool/shared/orchestrator-state.md` (stav relace, vlastní ho
orchestrátor) se neskenují; rozpor v nich jde orchestrátorovi.

Související: [[agent-skills]], [[orchestration-workflow]], [[agent-harness-traps]],
[[source-precedence]].
