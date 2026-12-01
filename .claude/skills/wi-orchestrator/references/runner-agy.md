# Runner agy (Antigravity CLI) — příloha skillů wi-orchestrator a wi-worker

Jádro skillů a `AGENTS.md` je psané neutrálně („zapiš soubor nástrojem pro zápis souborů“, „spusť na pozadí s notifikací“). Tady je, co to znamená v agy. Protějšek pro Claude Code: `runner-claude.md`.

## Kdo volí runner

- Uživatel doslova (2026-12-01): „směrování na agy byl dočasný bypass kvůli claude limitům. Agy je volitelné, podle claude limitů.“ Výchozí runner je tedy Claude Code; agy přichází na řadu, když limity Claude nestačí (dřív „pouze agy“ od 2026-11-27 platilo jen jako obchvat vyčerpané týdenní kvóty Claude).
- Runner volí pool-supervisor podle kvót obou runnerů a podle `agent_pool/supervisor.json` (`orchestrator.runner`, `worker.runner`: auto|agy|claude; `routing.prefer`). `PS usage --fresh` ukáže kvóty a kam půjde worker (`PS` = `node D:/workspace/zonio_app/tools/agents/pool-supervisor.js`).
- `launch-line` vypíše oba příkazy: sonnet = `agy --model gemini-4-hydrogen-medium`, opus = `agy --model gemini-4-hydrogen-high`; agy pracuje pod pool agentem `claude` ve stejném worktree (pool agenta `gemini` nezná). `--runner claude` jen s důvodem v briefu (např. WI-054: mění se vrstva, kterou agy čte); `--gpu yes` pro měření, které potřebuje volný notebook, ale nespouští Unity.

## Co dělat místo nástrojů Claude Code

| jádro říká | v agy |
| --- | --- |
| načti skill `wi-…` | skill není příkaz: přečti `.claude/skills/<jméno>/SKILL.md` (supervizor to připomíná poznámkou `AGY_ORCH_NOTE`, `pool-supervisor.js:1131`) |
| zapiš soubor nástrojem pro zápis | souborový nástroj agy; nikdy obsah nad ~6 kB přes příkaz shellu (Windows usekne příkazovou řádku, `wiki/concept/agent-harness-traps.md`) |
| běh nad ~2 min na pozadí s notifikací | `agy -p` tah skončí až po svých úlohách na pozadí: dlouhý běh přes `tools/review/run-bg.ps1` + `tools/review/wait-run.ps1 -TimeoutS 2700` (exit 2 = čekej znovu), ne tah, který visí hodiny |
| subagenti (PD-008) | v agy je nepoužívej (berou tutéž kvótu, `AGY_ORCH_NOTE`); delegaci nech na relaci Claude |
| otázka uživateli | jen do outboxu nebo handoveru, `agy -p` je neinteraktivní |
| pokračování relace | `--conversation <id>`; neexistující id tiše založí novou konverzaci s rc 0 |

Zdroj tvrzení o agy: `D:/workspace/zonio_app/tools/agents/pool-supervisor.js` (`AGY_ORCH_NOTE`), `agy-runner.js`; ověřeno nad dočasným projektem 2026-11-25, nad skutečným ticketem what_if série WI-030..053 (výsledky: `research/claude/env-gaps-20261129.md` §2).
