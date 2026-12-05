# Runner agy (Antigravity CLI) — příloha skillů wi-orchestrator a wi-worker

Jádro skillů a `AGENTS.md` je psané neutrálně („zapiš soubor nástrojem pro zápis souborů“, „spusť na pozadí s notifikací“). Tady je, co to znamená v agy. Protějšek pro Claude Code: `runner-claude.md`.

## Kdo volí runner

- **Účinný stav (uživatel 2026-12-03, nahrazuje „výchozí Claude, agy jen při nedostatku limitů“ z 2026-12-01):** runner Claude Code / agy vybírá pipeline (pool-supervisor) automaticky podle aktuálních limitů, které sama odečítá. Pevný výchozí runner ani „agy jen jako fallback“ se neuvádí; odkaz jinde = odkaz sem. Volba runneru není model orchestrace (ten: PD-004).
- Historie: 2026-11-27 „pouze agy“ (obchvat vyčerpané kvóty Claude); 2026-12-01 doslova „směrování na agy byl dočasný bypass kvůli claude limitům. Agy je volitelné, podle claude limitů.“ a „cíl je využívat agy a claude workery paralelně“ (D-046).
- Mechanismus: pool-supervisor podle kvót obou runnerů a podle `agent_pool/supervisor.json` (what_if od 2026-12-01: `orchestrator.runner` a `worker.runner` = `auto`, `routing.prefer` = `claude`, `routing.strategy` = `spread`). Spread: worker jde runneru s menším počtem živých workerů vůči `routing.slots`, při shodě tomu, kdo má o ≥ `balanceMarginPct` (20 p. b.) menší spotřebu kvóty, jinak `prefer`. Se stropem 2 workery tak běží jeden Claude a jeden agy; runner bez kvóty se přeskočí. Orchestrátor jde na `prefer` (Claude), na agy jen když Claude kvótu nemá. **Otevřené (audit 2026-12-05):** agy mapuje `opus` na Gemini Hydrogen, PD-004 chce orchestraci přímo na Opus; zda se bez kvóty Claude čeká, nebo agy orchestraci smí převzít, rozhodne uživatel. Do rozhodnutí konfigurace beze změny.
- Přepnutí: `PS model --project D:/workspace/what_if --strategy spread|prefer --prefer claude|agy [--slots claude=N,agy=N|none]`, menu „Přepnout modely / runner“. `PS usage --fresh` ukáže kvóty a kam půjde 1. a 2. worker (`PS` = `node D:/workspace/zonio_app/tools/agents/pool-supervisor.js`).
- `launch-line` vypíše oba příkazy: sonnet = `agy --model gemini-4-hydrogen-medium`, opus = `agy --model gemini-4-hydrogen-high`; agy pracuje pod pool agentem `claude` ve stejném worktree (pool agenta `gemini` nezná). `--gpu yes` pro měření, které potřebuje volný notebook, ale nespouští Unity.
- **Vynucení runneru** (`launch-line --runner claude|agy`) jen s důvodem v briefu; jinak rozhoduje supervizor. Odvození orchestrátora 2026-12-01 (ne slova uživatele): `--runner claude` pro ticket, který mění vrstvu, kterou agy čte (AGENTS.md, skilly, PD-xxx), pro návrh, těžkou diagnózu a druhý rework; agy dostane ticket s jasným briefem a výsledkovým testem (PD-009), který reviewer spustí sám. Důvod: `research/claude/env-gaps-20261129.md` §2 — série WI-030..053 prošla review bez výsledkového testu, orchestrátoři na agy schvalovali na číslech z logů workera; hlavní mezera bylo prostředí, kvalita modelu ji zhoršila.

## Co agy načte samo

Ověřeno 2026-12-01 (agy 1.5.16, vestavěný skill `agy-customizations`, živý dotaz v `D:/workspace/what_if` s `.agents/skills.json` a bez něj):
- `AGENTS.md` hierarchicky od pracovní složky ke kořeni repa — jádro dostane bez pokynu.
- Skilly `wi-*`: `.agents/skills.json` deklaruje `.claude/skills`, agy je nabízí podle `description` (jeden vlastník, žádná kopie). Bez souboru vidí jen vestavěné skilly. Worktree ho má až po `git merge main` s tímto souborem.
- `.claude/agents/*.md`, hooky a `settings*.json` Claude Code agy nečte.

## Co dělat místo nástrojů Claude Code

| jádro říká | v agy |
| --- | --- |
| načti skill `wi-…` | aktivuj ho (nabízí ho `.agents/skills.json`); když ho nevidíš, přečti `.claude/skills/<jméno>/SKILL.md` |
| zapiš soubor nástrojem pro zápis | souborový nástroj agy; nikdy obsah nad ~6 kB přes příkaz shellu (Windows usekne příkazovou řádku, `wiki/concept/agent-harness-traps.md`) |
| běh nad ~2 min na pozadí s notifikací | `agy -p` tah skončí až po svých úlohách na pozadí: dlouhý běh přes `tools/review/run-bg.ps1` + `tools/review/wait-run.ps1 -TimeoutS 2700` (exit 2 = čekej znovu), ne tah, který visí hodiny |
| subagenti (PD-008) | nepoužívej: orchestrace běží bez subagentů (PD-008); v agy navíc berou tutéž kvótu (`AGY_ORCH_NOTE` v `pool-supervisor.js`) |
| otázka uživateli | jen do outboxu nebo handoveru, `agy -p` je neinteraktivní |
| pokračování relace | `--conversation <id>`; neexistující id tiše založí novou konverzaci s rc 0 |
| scratch, TEMP | stejně jako v Claude Code: `<worktree>/artifacts/tmp/`, TEMP jen pro jeden proces (PD-007) |

## Povinnosti tahu na agy

- Outbox začni řádkem `Runner: agy (<model slug>)`; reviewer podle něj ví, na čem ticket běžel.
- Kontroly z `wi-worker` (check, hygiene, branch-scope) dokonči a výsledek zapiš dřív, než zavoláš `pool.py review`. Výsledkový test (PD-009) spusť sám a jeho výstup přilož; mock-zelený běh ho nenahrazuje.
- Nejasnost nebo chybějící vstup: otázka s možnostmi do outboxu a `pool.py block`, ne odhad.
- Orchestrátor na agy (Claude bez kvóty): review a handoff podle `wi-orchestrator`; co PD-001 vyhrazuje uživateli, jen do decisions inboxu.

Zdroj tvrzení o agy: `D:/workspace/zonio_app/tools/agents/pool-supervisor.js` (`AGY_ORCH_NOTE`, `runnerOrder`), `agy-runner.js`; ověřeno nad dočasným projektem 2026-11-25, nad skutečnými tickety what_if série WI-030..053 (výsledky: `research/claude/env-gaps-20261129.md` §2).
