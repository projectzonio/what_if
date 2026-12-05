# What If — provozní agent pool

Backlog žije v `.planning/what-if/task_pool.json`; tato složka obsahuje předání agentům. Všechny příkazy spouštět z `D:\workspace\what_if` (z worktree čte i zapisuje `pool.py` hlavní checkout). Python standard library, bez npm a bez závislosti na Zonio. Převzato z race_game `agent_pool` (2026-11-16), bez Unity a bez slotu notebooku.

```text
agent_pool/
  _pool.md                     aktuální přehled (generovaný)
  jobs/                        přehled dispatchů (generovaný)
  events.jsonl                 jeden řádek JSON na přechod stavu
  shared/briefs/WI-*.md        brief ticketu (šablona _template.md)
  shared/prompts/              šablony worker-start / worker-rework / orchestrator-review + vygenerované prompty
  shared/reviews/              acceptance review orchestrátora
  shared/orchestrator-state.md předání orchestrace (## Resume here, ## Decisions inbox, ## Next step)
  shared/follow-ups.md         nálezy bez ticketu
  shared/requests/             požadavky do jiných repozitářů (ZONIO-REQ-xxx; postup v README.md tam)
  agents/claude/{inbox,outbox,state,logs,memory}
  scripts/pool.py              status, rezervace, lifecycle, validace, next, handoff
```

Pool agent je jen `claude`. Runner (Claude Code nebo agy) je na agentovi nezávislý: agy pracuje pod agentem `claude` ve stejném worktree; kdo runner volí, viz `.claude/skills/wi-orchestrator/references/runner-agy.md`.

## Základní příkazy

```powershell
python -X utf8 agent_pool/scripts/pool.py status          # stav ticketů a dispatchů
python -X utf8 agent_pool/scripts/pool.py next            # ready tickety: START/WAIT/HOLD + důvod (kapacita, disjunktní write scope, hold)
python -X utf8 agent_pool/scripts/pool.py handoff WI-002  # queue + worktree + startovací prompt; nic nespouští
python -X utf8 agent_pool/scripts/pool.py claim WI-002    # worker po handoffu
python -X utf8 agent_pool/scripts/pool.py review WI-002 --evidence agent_pool/agents/claude/outbox/<job>_WI-002.md   # worker na konci; evidence musí být commitnutá na větvi
python -X utf8 agent_pool/scripts/pool.py review WI-002 --amend --evidence <další soubor>
python -X utf8 agent_pool/scripts/pool.py rework WI-002 --reason "verdikt doslova"
python -X utf8 agent_pool/scripts/pool.py review-template WI-002 > agent_pool/shared/reviews/WI-002.md   # kostra review s řádkem na každé acceptance kritérium
python -X utf8 agent_pool/scripts/pool.py approve WI-002 --reviewer claude-opus-orchestrator --evidence agent_pool/shared/reviews/WI-002.md
python -X utf8 agent_pool/scripts/pool.py block|retry|cancel WI-002 --reason "..."
python -X utf8 agent_pool/scripts/pool.py validate        # DAG, stavy, evidence
python -X utf8 agent_pool/scripts/pool.py render          # TASKS.md, tasks/*.md, _pool.md z task_pool.json
python -X utf8 agent_pool/scripts/test_pool.py            # testy poolu (disposable temp pool)
```

`ready` = todo, všechny dependencies done, žádný pending dispatch. `queue` vytvoří časovaný job a rezervuje ticket doporučenému agentovi/modelu; proces se tím nespouští.

## Kapacita a rozsah

- Kapacita: PD-005. `next` ji počítá v jednotkách sám (`SLOTS`; implementační worker 3, `Research` 1).
- Vlastněné cesty z `### Exact write ownership` v briefu musí být disjunktní vůči aktivním ticketům (`next` hlásí WAIT s důvodem). Sdílený `agent_pool/agents/claude/memory/MEMORY.md` se do vlastnictví nepíše.
- `### Exact write ownership` a `## Prepared handoff` musí být commitnuté v briefu před `handoff`.
- Hold (PD-010): stav v `task_pool.json` `execution_policy.hold` (`rule`, `since`, `roles`, `exceptions`); `next` hlásí HOLD, `queue` a `handoff` nový ticket té role mimo výjimky odmítnou. Rework, review, approve a už zařazený ticket neblokuje. Konec holdu: klíč smazat a pokyn uživatele zapsat do PD-010.

## Spuštění workerů

Kdo spouští: `AGENTS.md` (worker launch preference). Orchestrátor uživateli vypíše startovací prompt (`python -X utf8 -I tools/review/make-prompt.py start WI-0xx --print`), složku, ve které se má relace otevřít, a řádek `launch-line` s modelem a effortem. Povolení queue/claim dává uživatel tím, že prompt vloží; vypsání promptu samo nic nespouští.

## Práce → review → schválení

Worker: claim → práce → outbox → commit → `review --evidence` úplně na konci. Orchestrátor: `tools/review/branch-scope.py`, `scripts/check.ps1`, `scripts/verify-hygiene.ps1`, kontrola citací výzkumného výstupu, výsledkový test (PD-009), merge, `approve` s vlastním review souborem. `approve` znamená potvrzení všech acceptance; obsah důkazu ověřuje reviewer, nástroj ho neposuzuje (formu review hlídá brána níže). Failed výsledek nikdy nezíská done; `block --reason` + outbox s otázkou a doporučením (blokující otázka uprostřed práce je zakázaná).

**Brána `approve` (WI-062):** první `--evidence` je review soubor (šablona `shared/reviews/_TEMPLATE.md`, vyplněná `pool.py review-template WI-0xx`). Jeho sekce `## Acceptance` má jeden řádek seznamu (`1.`, `-`) na každé kritérium z `task_pool.json` `acceptance`, ve stejném pořadí; odsazené řádky a `<!-- komentáře -->` se nepočítají. Řádek začíná verdiktem a za ním je důkaz (příkaz + výsledek nebo cesta): `PASS — …`, `FAIL — …`, `NEMĚŘENO VÝJIMKA: <důvod>`, `VÝJIMKA: <důvod> — …`. `approve` skončí chybou (exit 1, vypíše kritérium) při chybějící sekci, jiném počtu řádků, jiném číslu řádku, `FAIL`, `NEMĚŘENO` bez `VÝJIMKA:`, `VÝJIMKA:` bez důvodu, `PASS` bez důkazu a nevyplněném `<<…>>`. Tickety `done` se zpětně nekontrolují (`validate` obsah review nečte). Stav poolu po session commitne orchestrátor; `tools/review/trim-handover.py` končí exit 3 se seznamem necommitnutých souborů poolu.

Po pádu writeru může zůstat `agent_pool/.task_pool.lock`; smazat ho jen po ověření, že žádný `pool.py` neběží.
