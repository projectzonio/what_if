# Runner Claude Code — příloha skillů wi-orchestrator a wi-worker

Jádro skillů a `AGENTS.md` je psané neutrálně. Tady je, co to znamená v Claude Code (Windows notebook). Protějšek: `runner-agy.md` (tam i kdo runner volí). Měřené pasti: `wiki/concept/agent-harness-traps.md`.

| jádro říká | v Claude Code |
| --- | --- |
| načti skill `wi-…` | nástroj Skill (nabízí ho sám podle `description`) |
| zapiš soubor nástrojem pro zápis | Write (nový/celý soubor), Edit (úprava); harness odmítne zápis do souboru, který relace nečetla → nejdřív Read; heredoc jen pro krátké vstupy (~6 kB) |
| běh nad ~2 min na pozadí s notifikací | `run_in_background: true` u skutečného příkazu; uvnitř žádné `&`, `nohup`, `Start-Process`, `Start-Job` (notifikace pak nepřijde, RG-152 a 2026-11-16) ani příkaz čekající na stdin; foreground `sleep` je blokovaný |
| čekej na podmínku | Monitor je deferred: nejdřív ToolSearch `select:Monitor`, pak Monitor s `description` + `command`; ať vypíše jen konec nebo selhání (každý řádek budí model) |
| subagenti (PD-008) | nástroj Agent se `subagent_type: wi-explore` nebo `wi-verify` (model ve frontmatteru); jiný typ jen s `model` ve volání, jinak ho hook `pin-subagent-model.js` odmítne (D-047) |
| otázka uživateli | v pipeline ne AskUserQuestion uprostřed práce: outbox / blok na konci (PD-001) |
| scratch | session scratchpad Claude Code leží na C: → nepoužívat (PD-007); scratch do `<worktree>/artifacts/tmp/` |
| transcripty | `~/.claude/projects/D--workspace-what-if*` (jen čtení, export skill `wi-knowledge`) |
| PowerShell skript | `powershell -NoProfile -ExecutionPolicy Bypass -File <ps1>` (`LocalMachine = AllSigned`) |
