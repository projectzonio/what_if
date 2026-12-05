# What If — live pool

Generováno z task_pool.json. Queue není spuštěný OS proces.

## Stav

{"done": 80, "blocked": 8, "todo": 9}

## Ready (volné)

- WI-084 — Dílna Zonio: trvalá identita výskytu, revize a readiness (strana What If)
- WI-095 — Elektro R4 (research): zapracovat odpovědi elektrikáře 2026-12-05 (UPS, provoz zdrojů, Solax Ultra, TriplePower, autorita sim, Solax Cloud sim, průřezy) do návrhu R1–R3
- WI-096 — Konstrukce (research): plan_maker — použít, portovat, nebo vyřadit pro stavební část What If

## Rezervace / práce / review / blokery

- WI-008: blocked / — / — — ZRUŠENO uživatelem 2026-11-25 („4. Ano“): W01–W09 jsou smazané a zakázané, ticket je bez předmětu. Neobnovovat (pool nemá stav zrušeno).
- WI-017: blocked / blocked / claude — ZRUŠENO/NAHRAZENO orchestrátorem 2026-12-02 ~17:20: verdikt jízdy uživatele 2026-11-28 = neschválit; pokyn uživatele 2026-12-02 ~17:00 (motokára, spawn na dráze, výtah) řeší WI-077..079 v what_if Unity (klient od WI-027). Kód větví agent/claude/WI-017 přebírá WI-078. Neobnovovat.
- WI-043: blocked / — / — — GATE elektro: odpovědi uživatele 2026-12-05 body 3–11 (D-051) se zapracují ve WI-095/WI-096; pak uživatel potvrdí validaci (bod 12 zatím bez odpovědi) a orchestrátor doplní scope a acceptance. PD-010 zrušen.
- WI-085: blocked / — / — — Čeká na ZONIO-REQ-005 (mezera potvrzena WI-083) a WI-084.
- WI-088: blocked / — / — — Čeká také na potvrzený kontrakt a živý důkaz ZONIO-REQ-006.
- WI-089: blocked / — / — — Čeká také na potvrzený kontrakt a živý důkaz ZONIO-REQ-007.
- WI-090: blocked / — / — — Před startem musí WI-043 projít elektro validací uživatele a implementační bránou.
- WI-097: blocked / — / — — Čeká na ZONIO-REQ-004 (scoped lifecycle a Gate v Zonio sim, předává uživatel/AI dohled zonio lane) a na WI-084.
