# What If — live pool

Generováno z task_pool.json. Queue není spuštěný OS proces.

## Stav

{"done": 73, "blocked": 3, "todo": 3}

## Ready (volné)

- WI-077 — Motokára v Blenderu: deterministický headless skript, balíček assets/original/whatif-kart (glb + vehicle.json + handling), rendery
- WI-078 — Motokárová trať v what_if Unity: KartTrack z WI-017 do main, KartTrackBuilder na patře 5, cesta od výtahu k boxům

## Rezervace / práce / review / blokery

- WI-008: blocked / — / — — ZRUŠENO uživatelem 2026-11-25 („4. Ano“): W01–W09 jsou smazané a zakázané, ticket je bez předmětu. Neobnovovat (pool nemá stav zrušeno).
- WI-017: blocked / blocked / claude — ZRUŠENO/NAHRAZENO orchestrátorem 2026-12-02 ~17:20: verdikt jízdy uživatele 2026-11-28 = neschválit; pokyn uživatele 2026-12-02 ~17:00 (motokára, spawn na dráze, výtah) řeší WI-077..079 v what_if Unity (klient od WI-027). Kód větví agent/claude/WI-017 přebírá WI-078. Neobnovovat.
- WI-043: blocked / — / — — GATE uživatele (2026-11-27 ~13:30): čeká na dokončení research ticketů WI-041 a WI-042 a následnou ruční validaci návrhu uživatelem (elektrikář z povolání).
