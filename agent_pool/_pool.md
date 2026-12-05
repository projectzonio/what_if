# What If — live pool

Generováno z task_pool.json. Queue není spuštěný OS proces.

## Stav

{"done": 79, "blocked": 14, "todo": 1}

## Ready (volné)

- WI-083 — Dílna Zonio P0: živá reprodukce MQTT od herního spawnu po externí příkaz

## Rezervace / práce / review / blokery

- WI-008: blocked / — / — — ZRUŠENO uživatelem 2026-11-25 („4. Ano“): W01–W09 jsou smazané a zakázané, ticket je bez předmětu. Neobnovovat (pool nemá stav zrušeno).
- WI-017: blocked / blocked / claude — ZRUŠENO/NAHRAZENO orchestrátorem 2026-12-02 ~17:20: verdikt jízdy uživatele 2026-11-28 = neschválit; pokyn uživatele 2026-12-02 ~17:00 (motokára, spawn na dráze, výtah) řeší WI-077..079 v what_if Unity (klient od WI-027). Kód větví agent/claude/WI-017 přebírá WI-078. Neobnovovat.
- WI-043: blocked / — / — — GATE elektro: WI-041/042 a R1–R3 (WI-057..060) jsou done. Stav validace je rozporný, rozhodne uživatel: USER_DECISIONS.md:314 „GATE prošel“ vs :299/:330 „blokováno do validace“. Dál otázky WI-057 §7, WI-058 §5, WI-059 §5, WI-060 §6, rozpad na E-tickety, PD-010 (2026-12-05).
- WI-084: blocked / — / — — PD-010: nové funkční tickety čekají na pokyn uživatele k uvolnění. Po WI-083 ověř, zda scoped lifecycle a korelaci Gate pokrývají rozhraní již dostupná v Zonio. Při mezeře vyčkej na ZONIO-REQ-004.
- WI-085: blocked / — / — — PD-010: nové funkční tickety čekají na pokyn uživatele k uvolnění. Po WI-083 ověř nativní cestu. Pokud v ní zůstane mezera, čeká WI-085 na vyřízení ZONIO-REQ-005.
- WI-086: blocked / — / — — PD-010: nové funkční tickety čekají na pokyn uživatele k uvolnění.
- WI-087: blocked / — / — — PD-010: nové funkční tickety čekají na pokyn uživatele k uvolnění.
- WI-088: blocked / — / — — PD-010: nové funkční tickety čekají na pokyn uživatele k uvolnění. Čeká také na potvrzený kontrakt a živý důkaz ZONIO-REQ-006.
- WI-089: blocked / — / — — PD-010: nové funkční tickety čekají na pokyn uživatele k uvolnění. Čeká také na potvrzený kontrakt a živý důkaz ZONIO-REQ-007.
- WI-090: blocked / — / — — PD-010: nové funkční tickety čekají na pokyn uživatele k uvolnění. Před startem musí WI-043 projít elektro validací i implementační bránou.
- WI-091: blocked / — / — — PD-010: nové funkční tickety čekají na pokyn uživatele k uvolnění.
- WI-092: blocked / — / — — PD-010: nové funkční tickety čekají na pokyn uživatele k uvolnění.
- WI-093: blocked / — / — — PD-010: nové funkční tickety čekají na pokyn uživatele k uvolnění.
- WI-094: blocked / — / — — PD-010: nové funkční tickety čekají na pokyn uživatele k uvolnění.
