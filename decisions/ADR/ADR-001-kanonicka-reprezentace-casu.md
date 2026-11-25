# ADR-001: Kanonická reprezentace času

- **Stav:** Accepted — OQ-04 rozhodnuto orchestrátorem z delegace uživatele 2026-11-24 (`decisions/USER_DECISIONS.md:16`): `i128 WorldInstant`, J2000 TT, q = 1/(1,44 × 10⁹) s; podmínka testovacích vektorů splněna WI-026 (ERFA + přestupné sekundy, D-036; `agent_pool/shared/reviews/WI-026.md`) a zrušena D-042; SPICE/JPL odloženo k nebeské mechanice (D-039); přetečení a wire kód otevřené · DECISION_LOG (`decisions/DECISION_LOG.md`): D-021, D-042
- **Datum:** 2026-11-16 (šablona), 2026-11-24 (doplněno ve WI-010)
- **PE:** PE-001, PE-002 (`decisions/PE_REGISTER.md`)
- **Rozpory:** C-02 reprezentace kanonického času; INT-01 čas ostrova; R1 kvantum (MB §8)
- **Validace:** V1 Čas (MB §9; `research/gpt/final_for_orchestrator.md:848-853`)
- **Podklad:** `architecture/MASTER_BASELINE.md` (MB) §3.1, §5, §8, §10

## Kontext

- Svět má jednu logickou časovou osu na větev. Regiony postupují nezávisle a ostrov má vlastní posloupnost kroků na sdílené ose, ne vlastní hodiny (Final §2.1, `research/gpt/final_for_orchestrator.md:143-162`; §2.3, `:213-217`; MB §3.1).
- Final §3.1 zavádí pojmy `WorldId`, `BranchId`, `WorldInstant`, `WorldDuration`, `RegionWatermark`, `IslandStep`, `WallClock`, `DomainTick` (`research/gpt/final_for_orchestrator.md:415-425`).
- C-02 je kritický rozpor o reprezentaci času. Final ho řeší jako `i128` kanonicky a kompaktní relativní kód na drátě. Zbývá epocha, kvantum, chování při přetečení a validace astronomických převodů (`research/gpt/final_for_orchestrator.md:548-553`).
- **Rozpor ve zdrojích (R1, MB §8):** Final navrhuje kvantum `q = 1/(1,44 × 10⁹) s` od epochy J2000 TT (`research/gpt/final_for_orchestrator.md:427-429`). GPT-01 doporučuje signed i128 nanosekundy (`research/gpt/gpt01.md:691`, `:1385-1393`). GPT-06 formát kanonického okamžiku nechává otevřený (`research/gpt/gpt06.md:1407-1413`). R1 je uzavřen rozhodnutím OQ-04 (`decisions/USER_DECISIONS.md:16`): nanosekundy jsou zamítnuty, protože nedělí 1/60 s ani 1/90 s beze zbytku.

## Rozhodnutí

1. Kanonický okamžik je `i128 WorldInstant` na ose větve (`research/gpt/final_for_orchestrator.md:427`; MB §3.1).
2. Epocha J2000 TT a kvantum `q = 1/(1,44 × 10⁹) s` (`research/gpt/final_for_orchestrator.md:427-429`). **Accepted** podle OQ-04 (`decisions/USER_DECISIONS.md:16`) a D-042: 1,44 × 10⁹ = 2¹¹·3²·5⁷, takže kroky 50, 60, 90, 120, 144, 240 Hz i 1 ms jsou celé počty kvant; rozsah `i128` při tomto q je podle UD ≈ 1,2 × 10²⁹ s. Podmínka testovacích vektorů astronomických převodů (V1, MB §9) je splněná pro ERFA a přestupné sekundy: všech 21 vektorů se rovná na kvantum (WI-026). Výkon změřený není.
2a. **Zamítnuto (R1):** signed `i128` nanosekundy z GPT-01 (`research/gpt/gpt01.md:691`, `:1385-1393`), protože nedělí 1/60 s ani 1/90 s beze zbytku (`decisions/USER_DECISIONS.md:16`).
3. Kanonická reprezentace a reprezentace numerického solveru zůstávají oddělené. Domény smějí počítat ve vlastní přesnosti a výsledek vztahují ke kanonickému okamžiku (`research/gpt/gpt01.md:1389-1391`).
4. Wire protokol smí kódovat čas kompaktně relativně, se stejnou sémantikou (`research/gpt/final_for_orchestrator.md:431`, `:551`). Detail patří do ADR-012.
5. Lease, timeouty a provozní lhůty běží ve `WallClock`, ne ve `WorldInstant` (Final §2.1, `research/gpt/final_for_orchestrator.md:148-152`; MB §2.1 bod 7). Zrychlení času nesmí měnit síťové timeouty ani délku lease (`research/gpt/gpt01.md:930-937`).
6. Plánovač nezavádí konkurenční reprezentaci času. `SimulationInstant` z GPT-06 je abstrakce mapovaná na `WorldInstant` (`research/gpt/gpt06.md:711-713`; MB §3.1).
7. **Zamítnuto:** nezávislé časové souřadnice ostrova (`research/gpt/final_for_orchestrator.md:153-162`, `:214-217`; MB §4.1). GPT-03 mluví o „vlastní committed simulation timeline“ ostrova (`research/gpt/gpt03.md:61`), Final to vykládá jako lokální posloupnost kroků (R2, MB §8).

## Důsledky

- Jednotka a epocha určují význam každého časového razítka v journalu, přenosech a checkpointech (`decisions/USER_DECISIONS.md:84`). Přesné testovací vektory pro B1–B4 se odvozují z přijaté jednotky a epochy (`decisions/USER_DECISIONS.md:85`, `:16`); vektory astronomických převodů prošly (WI-026).
- Astronomické časové škály se z `WorldInstant` odvozují mapováním (ADR-002). Kanonický čas sám žádnou astronomickou škálou není.
- Pravidla watermarku a hranice účinnosti (`T > W`, polootevřený interval) stojí na tomto typu. Popisuje je ADR-010 a MB §3.1.
- Chování při přetečení `i128` a rozsah pro relativní wire kód zůstávají otevřené (`research/gpt/final_for_orchestrator.md:553`).

## Stav

**Accepted** — OQ-04 (`decisions/USER_DECISIONS.md:16`, sekce OQ-04 `:81-86`), bez podmínky vektorů D-042 (2026-11-25, účinné schválením WI-026).

- **Accepted:** body 1–2a — `i128 WorldInstant`, J2000 TT, q = 1/(1,44 × 10⁹) s; R1 uzavřen, nanosekundy zamítnuty. Vektory ERFA + přestupné sekundy splněny (WI-026), porovnání se SPICE a JPL odloženo k nebeské mechanice (D-039).
- **Accepted (USER-002, USER-003):** jedna osa na větev, kterou řídí čas serveru 1:1 s reálným časem (`decisions/USER_DECISIONS.md:10`; podrobně ADR-010).
- **Zůstává Proposed (conditional):** chování při přetečení `i128` a rozsah relativního wire kódu (`research/gpt/final_for_orchestrator.md:553`; ADR-012); body 3–6 podléhají V1.

PE-001 a PE-002 jsou ve Final §7 „Conditional“ (`research/gpt/final_for_orchestrator.md:807-808`).

## Zdroje

- `research/gpt/final_for_orchestrator.md:143-162`, `:213-217`, `:415-431`, `:548-553`, `:807-808`, `:848-853`
- `research/gpt/gpt01.md:691`, `:930-937`, `:1385-1393`
- `research/gpt/gpt03.md:61`; `research/gpt/gpt06.md:711-713`, `:1407-1413`
- `architecture/MASTER_BASELINE.md` §2.1, §3.1, §4.1, §5 (C-02), §8 (R1, R2), §10
- `decisions/USER_DECISIONS.md:10`, `:16`, `:81-86`, `:201-203`
