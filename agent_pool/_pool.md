# What If — live pool

Generováno z task_pool.json. Queue není spuštěný OS proces.

## Stav

{"done": 77, "blocked": 4, "todo": 1}

## Ready (volné)

- WI-081 — Trať v2 v Unity: rampy, mosty s pilíři, podjezdy, sloupce pneumatik a svodidla místo zdí (viditelná v launcheru)

## Rezervace / práce / review / blokery

- WI-008: blocked / — / — — ZRUŠENO uživatelem 2026-11-25 („4. Ano“): W01–W09 jsou smazané a zakázané, ticket je bez předmětu. Neobnovovat (pool nemá stav zrušeno).
- WI-017: blocked / blocked / claude — ZRUŠENO/NAHRAZENO orchestrátorem 2026-12-02 ~17:20: verdikt jízdy uživatele 2026-11-28 = neschválit; pokyn uživatele 2026-12-02 ~17:00 (motokára, spawn na dráze, výtah) řeší WI-077..079 v what_if Unity (klient od WI-027). Kód větví agent/claude/WI-017 přebírá WI-078. Neobnovovat.
- WI-043: blocked / — / — — GATE uživatele (2026-11-27 ~13:30): čeká na dokončení research ticketů WI-041 a WI-042 a následnou ruční validaci návrhu uživatelem (elektrikář z povolání).
- WI-082: blocked / blocked / claude — Přesměrováno uživatelem 2026-12-02 ~20:50: žádné další testy na trati v1. STOP: commitni rozpracované změny na větvi, nespouštěj další lab běhy. Pokračuje po WI-081 (trať v2 ve hře): autopilot/kart-lap/kartMaxY/mutanty rovnou na v2.
