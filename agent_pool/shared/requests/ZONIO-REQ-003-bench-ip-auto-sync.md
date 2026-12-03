# ZONIO-REQ-003 — IP brokeru v `.env` při spuštění Dílny z `local_tools` (zonio agent)

- **Od:** orchestrátor what_if, 2026-12-02 ~17:15 (pokyn uživatele 2026-12-02 ~17:00, doslova v `decisions/USER_DECISIONS.md` § „Pokyn uživatele 2026-12-02 ~17:00“: „Dílnu chci zapínat z /local_tools a IP měl změnit zonio agent, má k tomu nástroje.“)
- **Pro:** zonio lane (`D:/workspace/zonio_app`), zonio agent.
- **Blokuje:** spuštění Dílny uživatelem přes `D:/workspace/what_if/local_tools/workshop-lab/Start-Workshop-Lab.cmd` s `upstream: zonio` (výchozí v `settings.json`) a výsledkové testy `run-lab.ps1 -Upstream zonio`. Žádný ticket v poolu na tom nestojí (`-Upstream viz` funguje).

## Stav (ověřeno jen čtením, 2026-12-02 ~17:10)
- `zonio_app/vanilla_v1.11/.env:10` `MQTT_BROKER_URL=192.168.1.100`; notebook má teď IPv4 `172.20.10.5` (+ dvě virtuální `172.30.80.1`, `172.24.112.1`).
- what_if preflight to hlásí jako `env_ip_mismatch` (`what_if/tools/whatif-workshop/zonio-preflight.ps1:348`) a běh skončí INVALID RUN.
- Nástroj existuje: `zonio_app/tools/maintenance/sync-bench-ip.js` (přepisuje `vanilla_v1.11/.env`, `simulace/fw_twin_cpp/.env` a NVS gate; `--dry-run`, `--ip`).
- Spouštěč uživatele `what_if/local_tools/workshop-lab/play.ps1` (osobní, git-ignored) volá `zonio_app/tools/stack/zonio-stack.js` (řádky ~26, 167–170).
- what_if do `zonio_app` nezapisuje a `.env` nepřepisuje (`requests/README.md`, `USER_DECISIONS.md` 2026-12-01).

## Požadavek
1. Teď: srovnat IP benche na aktuální síť nástrojem zonio lane (`sync-bench-ip.js`), včetně sim `.env`.
2. Trvale (návrh, rozhodne zonio lane): aby spuštění zonio stacku z what_if spouštěče nekončilo na změněné DHCP adrese — např. `zonio-stack.js up` sám zkontroluje IP a buď ji srovná, nebo vypíše jediný příkaz k opravě. Rozhraní, které what_if čte (`zonio-stack.js up/down`, porty, `viz/server.mjs`), beze změny.

## Hotovo, když (výsledkový test what_if, spustí orchestrátor sám)
- `pwsh tools/whatif-workshop/zonio-preflight.ps1` (nebo `run-lab.ps1 -Upstream zonio -Scenario console-values.json`) bez `env_ip_mismatch`; `run-lab` verdikt PASS.
- `local_tools/workshop-lab/Start-Workshop-Lab.cmd` doběhne do Dílny s twiny (jízda uživatele, `## Pending manual tests`).
