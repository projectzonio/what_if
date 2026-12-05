# What If — live pool

Generováno z task_pool.json. Queue není spuštěný OS proces.

## Stav

{"done": 80, "blocked": 9, "todo": 6, "review": 2}

## Ready (volné)


## Rezervace / práce / review / blokery

- WI-008: blocked / — / — — ZRUŠENO uživatelem 2026-11-25 („4. Ano“): W01–W09 jsou smazané a zakázané, ticket je bez předmětu. Neobnovovat (pool nemá stav zrušeno).
- WI-017: blocked / blocked / claude — ZRUŠENO/NAHRAZENO orchestrátorem 2026-12-02 ~17:20: verdikt jízdy uživatele 2026-11-28 = neschválit; pokyn uživatele 2026-12-02 ~17:00 (motokára, spawn na dráze, výtah) řeší WI-077..079 v what_if Unity (klient od WI-027). Kód větví agent/claude/WI-017 přebírá WI-078. Neobnovovat.
- WI-043: blocked / — / — — GATE elektro: odpovědi uživatele 2026-12-05 body 3–11 (D-051) se zapracují ve WI-095/WI-096; pak uživatel potvrdí validaci (bod 12 zatím bez odpovědi) a orchestrátor doplní scope a acceptance. PD-010 zrušen.
- WI-084: blocked / blocked / claude — scripts/check.ps1 failed on 2 out-of-ownership tests (ZonioUnitBridgeTests.cs:171, ZonioTelemetryTests.cs:295) expecting pre-WI-084 online-before-MQTT; see agent_pool/agents/claude/outbox/20261205T181010070344Z_WI-084.md
- WI-085: blocked / — / — — Čeká na ZONIO-REQ-005 (mezera potvrzena WI-083) a WI-084.
- WI-088: blocked / — / — — Čeká také na potvrzený kontrakt a živý důkaz ZONIO-REQ-006.
- WI-089: blocked / — / — — Čeká také na potvrzený kontrakt a živý důkaz ZONIO-REQ-007.
- WI-090: blocked / — / — — Před startem musí WI-043 projít elektro validací uživatele a implementační bránou.
- WI-095: review / complete / claude —
- WI-096: review / complete / claude —
- WI-097: blocked / — / — — Čeká na ZONIO-REQ-004 (scoped lifecycle a Gate v Zonio sim, předává uživatel/AI dohled zonio lane) a na WI-084.
