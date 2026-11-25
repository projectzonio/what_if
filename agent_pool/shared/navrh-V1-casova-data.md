# Návrh: data a licence pro časové vektory V1

> **Stav 2026-11-25 13:40:** otázky 2, 3 a 4 zodpovězené (D-036, D-037). Otázka 1 zodpovězena týž den: varianta A (D-039), SPICE a JPL až s nebeskou mechanikou. Část ERFA + přestupné sekundy je WI-026.

Orchestrátor, 2026-11-25. Čtení na telefonu ~3 min. Nic není rozhodnuté ani stažené, ticket V1 neexistuje.

**Stačí odpovědět například:** „A, USER-001 obojí, stahování ano“.

## O co jde
Formát času (D-021: `i128`, J2000 TT, dílek q = 0,694 ns) je přijatý podmíněně. Podmínka jsou testovací vektory astronomických převodů. K nim je potřeba nezávislý zdroj správných hodnot, a to je výběr dat a licencí (OQ-33), tedy vaše rozhodnutí.

Dnes to nic nebrzdí. Bez V1 ale zůstává formát času podmíněný a ADR-002 `Proposed`.

## Co jsem zjistil
- **Převody škál v cizích testech jsou hrubší než dílek q.** V ERFA mají toleranci 1e-12 dne = 86 ns = asi 124 dílků. (Jen funkce rozdílu TDB má 1e-15 s, ta ale hlídá svůj vlastní model.) SPICE uvádí u TDB přesnost asi 30 µs = asi 43 200 dílků (násobky dílku jsou můj výpočet).
- **Přesnost dílku jde dokázat výpočtem bez cizích dat:** TT − TAI = 32,184 s je přesně 46 344 960 000 dílků (výpočet), celé sekundy UTC vycházejí také přesně.
- **Server jede 1:1 s reálným časem (D-016).** Hodiny počítače dávají UTC, převod UTC → TT tedy potřebujeme tak jako tak, i kvůli přestupným sekundám (můj závěr, v `research/gpt` takto napsaný není).
- **UT1 (natočení Země):** vzorce jdou zkoušet i bez dat, vektory ERFA mají rozdíl jako vstup. Skutečné hodnoty jsou jen u IERS.
- `gpt01.md:1251-1260` chce porovnání i s NASA SPICE a efemeridami JPL. Varianta A to nesplní celé, B ano.

## Varianta A — ERFA + tabulka přestupných sekund
- **Data:** čísla z testů knihovny ERFA a soubor `leap-seconds.list`.
- **Licence:** ERFA je BSD (přiložit text licence a autory). `leap-seconds.list` z IANA je podle své hlavičky public domain.
- **Cena:** malé textové soubory, zdarma. Tabulku je nutné občas obnovit, dnešní verze platí do 28. 6. 2027.
- **Pokrývá:** TAI, TT, UTC, TDB, TCB, TCG a vzorce UT1.
- **Nepokrývá:** polohy planet, skutečné UT1, orientaci Země, vlastní čas (relativitu).

## Varianta B — A + NASA SPICE a efemeridy JPL
- **Data navíc:** SPICE (CSPICE) a `de440s.bsp` (31 MB; plná `de440.bsp` 114 MB).
- **Licence (pravidla NAIF):** zdarma i komerčně. Soubory s daty se smějí šířit jen nezměněné. Samotný nezměněný balík SPICE se bez souhlasu NAIF zrcadlit nesmí, přibalit ho k vlastnímu nástroji ano.
- **Cena:** stažení na D:, data mimo git (do repa jen manifest s hashem a licencí), práce s napojením. Velikost CSPICE neověřena.
- **Přínos:** druhý nezávislý zdroj a polohy planet. Na přesnost času moc nepřidá (30 µs).
- **Kdy:** hodí se, až se bude psát nebeská mechanika.

## Varianta C — B + IERS (skutečná rotace Země)
- **Data navíc:** tabulky orientace Země (UT1, pohyb pólu), např. `finals2000A`.
- **Licence: neověřeno.** Na stránce dat IERS jsem podmínky nenašel a právní stránka vrátila 404. Před použitím je nutné je dohledat nebo se zeptat.
- **Cena:** tabulka se podle USNO mění týdně, takže každý přehraný výpočet musí nést její verzi.
- **Kdy:** až bude potřeba přesná poloha Země vůči nebi.

## Doporučení
**Teď A.** Zavře podmínku formátu času s nejmenší licenční zátěží a bez velkých souborů. B založit s nebeskou mechanikou, C až po ověření licence IERS.

Znamená to zúžit V1 na: přesný výpočet pro TT/TAI/UTC + vektory ERFA. Porovnání se SPICE a JPL se odloží, neruší. To je změna rozsahu, proto ji potřebuji od vás potvrdit.

## Na co odpovědět
1. **Varianta A, B, nebo C?** (doporučuji A)
2. **USER-001: reálná i fiktivní tělesa?** Doporučuji obojí: reálná Sluneční soustava jako reference, fiktivní svět nemusí mít vazbu na pozemský čas (`gpt01.md:758-760`).
3. **Smí se to stáhnout na D:?** A: pár textových souborů. B: navíc CSPICE a 31 MB.
4. **Smí být v repu data s licencí BSD a public domain?** Dnešní pravidlo „jen CC0“ platí pro herní obsah; zda i pro data, jste nerozhodl. Doporučuji ano, s licenčním záznamem u každé sady.

## Co nemám ověřené
- Licence dat IERS a současné znění licence souborů JPL mimo pravidla NAIF.
- Přesnost modelu TDB v ERFA: test jen hlídá shodu s jeho vlastním výsledkem.
- Vhodnou toleranci pro TDB, TCB a UT1. Navrhne ji ticket, hodnota bude „návrh, nezměřeno“.
- Licence jsem četl přes souhrn stránky, ne jako právník. Před vložením do repa je ticket opíše doslova z originálu.

## Zdroje
Projekt: ADR-001, ADR-002, `decisions/USER_DECISIONS.md:16`, `research/gpt/gpt01.md:732-782, 1246-1260`, `research/gpt/gpt07.md:1367-1375`, `research/gpt/final_for_orchestrator.md:739-752`.

Web (čteno 2026-11-25):
- ERFA licence: https://raw.githubusercontent.com/liberfa/erfa/master/LICENSE
- ERFA testy: https://raw.githubusercontent.com/liberfa/erfa/master/src/t_erfa_c.c · konstanty (32,184 s): https://raw.githubusercontent.com/liberfa/erfa/master/src/erfam.h
- Přestupné sekundy: https://ftp.iana.org/tz/code/leap-seconds.list
- Pravidla NAIF: https://naif.jpl.nasa.gov/naif/rules.html · přesnost času SPICE: https://naif.jpl.nasa.gov/pub/naif/toolkit_docs/C/req/time.html
- Velikosti DE440: https://naif.jpl.nasa.gov/pub/naif/generic_kernels/spk/planets/
- IERS (bez podmínek): https://www.iers.org/IERS/EN/DataProducts/EarthOrientationData/eop.html · týdenní `finals2000A`: https://maia.usno.navy.mil/ser7/readme (jen ze souhrnu vyhledávače)
