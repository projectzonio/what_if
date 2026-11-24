# ADR-001: Kanonická reprezentace času

- **Stav:** Proposed — čeká na uživatele: OQ-04 epocha a kvantum (`decisions/USER_DECISIONS.md:63-68`)
- **Datum:** 2026-11-16 (šablona), 2026-11-24 (doplněno ve WI-010)
- **PE:** PE-001, PE-002 (`decisions/PE_REGISTER.md`)
- **Rozpory:** C-02 reprezentace kanonického času; INT-01 čas ostrova; R1 kvantum (MB §8)
- **Validace:** V1 Čas (MB §9; `research/gpt/final_for_orchestrator.md:848-853`)
- **Podklad:** `architecture/MASTER_BASELINE.md` (MB) §3.1, §5, §8, §10

## Kontext

- Svět má jednu logickou časovou osu na větev. Regiony postupují nezávisle a ostrov má vlastní posloupnost kroků na sdílené ose, ne vlastní hodiny (Final §2.1, `research/gpt/final_for_orchestrator.md:143-162`; §2.3, `:213-217`; MB §3.1).
- Final §3.1 zavádí pojmy `WorldId`, `BranchId`, `WorldInstant`, `WorldDuration`, `RegionWatermark`, `IslandStep`, `WallClock`, `DomainTick` (`research/gpt/final_for_orchestrator.md:415-425`).
- C-02 je kritický rozpor o reprezentaci času. Final ho řeší jako `i128` kanonicky a kompaktní relativní kód na drátě. Zbývá epocha, kvantum, chování při přetečení a validace astronomických převodů (`research/gpt/final_for_orchestrator.md:548-553`).
- **Rozpor ve zdrojích (R1, MB §8):** Final navrhuje kvantum `q = 1/(1,44 × 10⁹) s` od epochy J2000 TT (`research/gpt/final_for_orchestrator.md:427-429`). GPT-01 doporučuje signed i128 nanosekundy (`research/gpt/gpt01.md:691`, `:1385-1393`). GPT-06 formát kanonického okamžiku nechává otevřený (`research/gpt/gpt06.md:1407-1413`). ADR rozpor nerozhoduje, patří k OQ-04.

## Rozhodnutí (navrhované)

1. Kanonický okamžik je `i128 WorldInstant` na ose větve (`research/gpt/final_for_orchestrator.md:427`; MB §3.1).
2. Epocha J2000 TT a kvantum `q = 1/(1,44 × 10⁹) s` jsou **návrh, nezměřeno** a nejsou přijaté (`research/gpt/final_for_orchestrator.md:429`). Alternativa z GPT-01 jsou nanosekundy (`research/gpt/gpt01.md:1385-1393`). Volba patří uživateli (OQ-04).
3. Kanonická reprezentace a reprezentace numerického solveru zůstávají oddělené. Domény smějí počítat ve vlastní přesnosti a výsledek vztahují ke kanonickému okamžiku (`research/gpt/gpt01.md:1389-1391`).
4. Wire protokol smí kódovat čas kompaktně relativně, se stejnou sémantikou (`research/gpt/final_for_orchestrator.md:431`, `:551`). Detail patří do ADR-012.
5. Lease, timeouty a provozní lhůty běží ve `WallClock`, ne ve `WorldInstant` (Final §2.1, `research/gpt/final_for_orchestrator.md:148-152`; MB §2.1 bod 7). Zrychlení času nesmí měnit síťové timeouty ani délku lease (`research/gpt/gpt01.md:930-937`).
6. Plánovač nezavádí konkurenční reprezentaci času. `SimulationInstant` z GPT-06 je abstrakce mapovaná na `WorldInstant` (`research/gpt/gpt06.md:711-713`; MB §3.1).
7. **Zamítnuto:** nezávislé časové souřadnice ostrova (`research/gpt/final_for_orchestrator.md:153-162`, `:214-217`; MB §4.1). GPT-03 mluví o „vlastní committed simulation timeline“ ostrova (`research/gpt/gpt03.md:61`), Final to vykládá jako lokální posloupnost kroků (R2, MB §8).

## Důsledky

- Jednotka a epocha určují význam každého časového razítka v journalu, přenosech a checkpointech (`decisions/USER_DECISIONS.md:66`). Do rozhodnutí OQ-04 nelze uzavřít přesné testovací vektory pro B1–B4 (`decisions/USER_DECISIONS.md:67`).
- Astronomické časové škály se z `WorldInstant` odvozují mapováním (ADR-002). Kanonický čas sám žádnou astronomickou škálou není.
- Pravidla watermarku a hranice účinnosti (`T > W`, polootevřený interval) stojí na tomto typu. Popisuje je ADR-010 a MB §3.1.
- Chování při přetečení `i128` a rozsah pro relativní wire kód zůstávají otevřené (`research/gpt/final_for_orchestrator.md:553`).

## Stav

**Proposed.** PE-001 a PE-002 jsou ve Final §7 „Conditional“ (`research/gpt/final_for_orchestrator.md:807-808`). Přijetí čeká na OQ-04 (`decisions/USER_DECISIONS.md:63-68`, MB §10) a na projití V1. Doporučení podle UD: vyjít z `i128` a návrh J2000 TT a kvanta ověřit proti astronomickým převodům, plánování a replayi.

## Zdroje

- `research/gpt/final_for_orchestrator.md:143-162`, `:213-217`, `:415-431`, `:548-553`, `:807-808`, `:848-853`
- `research/gpt/gpt01.md:691`, `:930-937`, `:1385-1393`
- `research/gpt/gpt03.md:61`; `research/gpt/gpt06.md:711-713`, `:1407-1413`
- `architecture/MASTER_BASELINE.md` §2.1, §3.1, §4.1, §5 (C-02), §8 (R1, R2), §10
- `decisions/USER_DECISIONS.md:63-68`, `:181-183`
