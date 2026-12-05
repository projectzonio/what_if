# Požadavky do jiných repozitářů (ZONIO-REQ-xxx)

Vlastník postupu. what_if do `D:/workspace/zonio_app` nezapisuje (AGENTS.md, ZONIO-REQ-001); `zonio_app` nemá pool v pool-supervisoru. Ticket, který stojí na změně v Zoniu, se odblokuje požadavkem, ne zápisem z what_if. Ověřeno na ZONIO-REQ-001 (2026-12-01 → 2026-12-02).

## Životní cyklus
1. **Založení (orchestrátor what_if):** soubor `ZONIO-REQ-<nnn>-<slug>.md` zde. Obsah: Od / Pro / Blokuje (tickety a acceptance), `## Stav` s ověřenými `path:řádky` v `zonio_app` (jen čtení), `## Požadavek` (co, ne jak; tvar rozhraní, který what_if čte, beze změny), `## Hotovo, když` = výsledkový test **what_if**, který reviewer spustí sám (PD-009). Ticket zůstává v `review`/`blocked`; v `orchestrator-state.md` § Pending from the user řádek „ZONIO-REQ-<nnn> předat zonio lane“.
2. **Předání (uživatel nebo AI dohled):** zonio relace v `D:/workspace/zonio_app` s promptem „Mám požadavek z paralelního projektu. Žádost leží v what_if/agent_pool/shared/requests/<soubor>“. Orchestrátor what_if smí sám spawnout zonio agenta jen s výslovným povolením uživatele pro konkrétní požadavek (2026-12-02 pro ZONIO-REQ-001 a integraci).
3. **Vyřízení (zonio lane, jejich repo a pravidla):** oprava + test v `zonio_app`, zápis do zonio wiki (u ZONIO-REQ-001 `wiki/concept/crypto-protocol-v2-chip-id-nonce.md`) s commity, které to nesou.
4. **Uzavření (orchestrátor what_if):** z git logu `zonio_app` (a vnořených repo, např. `simulace/`) ověř, že commit je na HEAD (`git merge-base --is-ancestor <commit> HEAD`), spusť výsledkový test z „Hotovo, když“ sám, a do požadavku připiš `## Uzavřeno <datum>` (commity, příkaz, verdikt, nálezy). Pak review/approve blokovaného ticketu podle `wi-orchestrator`.
5. **Dopady zpět:** změny v Zoniu, které what_if nečekal (nová verze FW rodiny, zrušené topicy, nové pojistky), zapiš jako nález do review ticketu a do briefů dotčených navazujících ticketů; nic z toho se neopravuje v `zonio_app` z what_if.

## Rejstřík
| ID | Pro | Blokovalo | Stav |
| --- | --- | --- | --- |
| ZONIO-REQ-001 | fw-lab tap crypto v2 deviceId | WI-064 → WI-065 → WI-066/WI-072 | uzavřeno 2026-12-02 (simulace `8aadd31`, `de94804`; review `reviews/WI-064.md`) |
| ZONIO-REQ-003 | IP brokeru v `.env` při spuštění Dílny z `local_tools` (zonio agent, `sync-bench-ip.js`) | spuštění uživatelem s `upstream: zonio`, `run-lab -Upstream zonio` | otevřeno 2026-12-02, předat zonio lane |
| [ZONIO-REQ-004](ZONIO-REQ-004-scoped-session-gate.md) | Scoped lifecycle a korelace Gate | WI-084 | mezera potvrzena WI-083 (2026-12-05), upřesněno; předat zonio lane |
| [ZONIO-REQ-005](ZONIO-REQ-005-mqtt-dashboard-discovery.md) | Zonio web a nezávislý MQTT dashboard | WI-085 | mezera potvrzena WI-083 (2026-12-05), upřesněno vč. `deviceId = chipId << 8` u ESP32; předat zonio lane |
| [ZONIO-REQ-006](ZONIO-REQ-006-touch-twin-mqtt.md) | Dotykový twin a MQTT vazba | WI-088 | připraveno k předání do Zonio lane |
| [ZONIO-REQ-007](ZONIO-REQ-007-espnow-light-blind.md) | Nativní ESP-NOW pro světlo a žaluzii | WI-089 | připraveno, navazuje na ZONIO-REQ-006 |
