# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-24 večer (orchestrátor race_game, cross-repo; uživatel: „Priorita jsou WI-xxx tickety“).**
- **WI-010 je schválený po Rework 1** (merge `1ef6618`, `reviews/WI-010.md`).
  - Kolo 1 vrátil orchestrátor: doplňky briefu přibyly po odbočení větve.
  - Po reworku jsou přijatá ADR-001 (conditional V1), 008, 010 a 013, ostatní jsou Proposed. Rust je v ADR-004/005/015 a všech 72 odkazů na `USER_DECISIONS.md:NN` sedí na sekce.
  - Wiki `planetary-engine-research` má `PE_REGISTER.md` v `sources:`. RAG má případ `wi-pe-register` a `wi-canonical-time` přijímá ADR-001/MB; vyhodnocení 20/20.
- **WI-021 je předaný** (Opus, effort high, `claude-WI-021`).
  - Brief má sekci „Prepared handoff — 2026-11-24“: značky „rozhodnuto -> D-xxx“ připisovat na konec existujících řádků, protože na ně odkazují ADR; R8 zapsat jako rozpor; ADR-042 bod 7 dostane vlastní D-xxx.
  - Do startovního promptu byl ručně doplněn řádek: `research/claude/**` se smí citovat (make-prompt ho neuvádí).
- **Rozhodnutí uživatele 2026-11-24 (race_game ADR-042 bod 7):**
  - Jízdní jádro bez KN5 se přesune do What If (`WhatIf.Vehicle*`, `com.whatif.vehicle`) a race_game ho odebírá přes tag.
  - Zlepšení jízdy z NightRaceru se commitne sem.
  - Zapsáno na konci `decisions/USER_DECISIONS.md`. Hranici vymezí RG-237 v race_game.
  - **Bez pushe na GitHub** (uživatel: „bez push na github“).
- **WI-017 běží** (sonnet, GPU; race_game worktree `claude-WI-017`). Auto jede přes dočasný most `WorkshopKart`, který po přesunu jízdního jádra odpadne.
- WI-011 a WI-012 čekají na WI-021. Toolchain Rust pro WI-011 je v `D:\tools\rust`.

## Decisions inbox (user)
- **Specifikace dvojí Dílny** (uživatel slíbil „po 5“). Pak založit tickety pro zobrazovač Zonio lab a pro kopii ve What If.
- Kdy spustit výzkum T1–T7 (návrat bubliny na čas světa). V režimu Zonio lab možná zbytečné, ověřit se specifikací.
- **`audit/`**: jen rejstřík ID, nebo také zakázaný?
- Dílna: výklad offline/online; platí CC0-only i pro data?

## Pending from the user
- Push do `projectzonio/what_if`: uživatel 2026-11-24 řekl ne, vše zůstává lokálně.

## Next step
1. **Review WI-017**, až přijde do `review`:
   - Test trati: determinismus, uzavřenost, odstupy, skutečná délka proti 800 m.
   - Tag `workshop-v1` na commitu větve, race_game `WHATIF_REF`.
   - Grep `Kn5|NightRacer|Assembly-CSharp` v `Assets/Scripts/Workshop/` = 0, compile-check 0, m5 P95, snímky.
   - Jízda `tools/whatif-workshop/run-manual.ps1 -Kart` z race_game worktree WI-017, verdikt do `reviews/WI-017.md`.
   - Merge obou větví; tag `workshop-v1` musí ukazovat na commit v what_if main.
2. **Review WI-021**:
   - Pokrytí grepu rozhodnutí v `research/gpt` a `research/claude`, vyloučený podíl 0.
   - Rozpory Rust/C++, Dílna a R8 s oběma citacemi.
   - Odkazy ADR -> `USER_DECISIONS.md:NN` sedí (skript `D:\workspace\race_game\artifacts\tmp\check_wi010.py <worktree>`).
   - Hygiene exit 0.
   - Po approve přidat `decisions/DECISION_LOG.md` do `sources:` stránky `planetary-engine-research` a přidat případ RAG.
3. Po WI-021: handoff WI-012 a WI-011. Další Dílna po WI-017: střelnice nebo datacentrum (zatím bez ticketu, založit podle WI-016 §6).
4. RG tickety se řídí handoverem race_game. RG-224 (GPU) neběží souběžně s WI-017.
