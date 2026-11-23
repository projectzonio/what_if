# WI-016 — Obří mrakodrap ve velkoměstě Planety 2.0: velikost, limity enginu, plán měření

Autor: Claude Sonnet 5.5 (research), 2026-11-23. Ticket `agent_pool/shared/briefs/WI-016.md`. Třídy podle `.planning/what-if/docs/research-rules.md` §1: **V** přečten primární zdroj v této relaci, **M** měření v repu, **E** externí dávka (žádná použita), **O** odhad/odvození. Čísla bez M jsou „návrh, nezměřeno". Výpočty: skript v outboxu (`artifacts/tmp/wi016/calc.py`, výstup `calc.out`). Nic se nestahovalo, žádný Unity build.

## Shrnutí (doporučení, detail v §5)

Věž **160 × 120 m, 108 pater, ≈ 415 m**, sloupy jen po obvodu v halách. Tři zařízení se vejdou, jedno ne: motokárová hala (trať 800 m × 6 m), střelnice **10 / 25 / 50 m** (300 m ne: nevejde se do 160 m, jde na venkovní parcelu u paty, §1), datacentrum 2 patra ≈ 6 900 racků (O). Přesnost floatu ani zakřivení nejsou limit (§2). Skutečné meze: **dohled budovy za 600 m** (nutná landmark LOD vrstva), **hustota velkoměsta vůči rozpočtu sektoru 3 ms** a **obsah pater**. Horní mez věže se potvrdí plánem ≤ 55 min (§6).

## 1. Program pater

| # | Zařízení | Veličina | Hodnota | Třída, zdroj |
|---|---|---|---|---|
| 1.1 | Motokáry | min. délka / šířka trati, licenční třída 3 (CIK-FIA) | 800 m / 6 m; start. rovinka ≥ 7 m | **O** (ze souhrnu vyhledávače; PDF `Appendix 13 - Licence Criteria` jsem nečetl, soubor se nestahuje): https://www.fiakarting.com/sites/default/files/2025-11/Appendix%2013%20-%20Licence%20Criteria.pdf, 2026-11-23 |
| 1.2 | Motokáry | třída 1 / 2 | 1 100 m / 8 m; 1 000 m / 7 m | **O**, tentýž zdroj, tentýž výhrad |
| 1.3 | Motokáry | světlá výška, ochranné bariéry, plocha | světlá výška 12 m (patro hala), bariéra 1,5 m z každé strany + 3 m na boxy; plocha 800 × (6 + 3 + 3) = 9 600 m² = 52 % volné plochy patra (18 480 m²) | **O** (návrh; tato čísla nejsou z předpisu), výpočet `calc.py` |
| 1.4 | Střelnice | vzdálenosti a tolerance | 300 m ±1,00; 50 m ±0,20; 25 m ±0,10; 10 m ±0,05 | **V** https://dlgsc.wa.gov.au/sport-and-recreation/sports-dimensions-guide/shooting, přečteno 2026-11-23: „Shooting distances Distance Variance 300m range ± 1.00m 50m range ± 0.20m 25m range ± 0.10m 10m range ± 0.05m“. Sekundární shrnutí ISSF GTR (WA vláda), ne přímo pravidla ISSF; PDF pravidel jsem nečetl |
| 1.5 | Střelnice | výška středu terče nad podlahou stanoviště | 50 m: 0,75 m; 25 m: 1,40 m; 10 m: 1,40 m (300 m: 3,00 m) | **V** tatáž stránka, „Recommended heights … 300m 3.00m … 50m 0.75m … 25m 1.40m … 10m 1.40m“ |
| 1.6 | Střelnice | stanoviště | stabilní, od čáry 1,20 m dozadu vodorovné; krytí ochranou proti nechtěným výstřelům | **V** tatáž stránka: „From the firing line to approximately 1.20m rearward, the firing point is level in all directions.“ |
| 1.7 | Střelnice | 300 m | „300m ranges are at a minimum 290m open to the sky“ → ve věži (diagonála půdorysu 200 m) nelze | **V** tatáž stránka. Důsledek (O): 300 m jako venkovní parcela u paty (navazující ticket) |
| 1.8 | Střelnice | šířka stanoviště, záchyt, rozvržení | 10 m ≈ 1,0 m / 25 m ≈ 1,5 m / 50 m ≈ 1,6 m na stanoviště; délky bloků 20 + 35 + 65 = 120 m ≤ 160 m, 30 drah 50 m = 48 m šířky; patro 6 m světlé | **O** (šířky z paměti ISSF GTR §6.4, nepřečteno, ověřit; délky = vzdálenost + 10 m zázemí + 5 m záchyt) |
| 1.9 | Datacentrum | výkon racku (AI) | 120 kW na plný rack GB200 NVL72, kapalinové chlazení | **V** https://blogs.nvidia.com/blog/blackwell-platform-water-efficiency-liquid-cooling-data-centers-ai-factories, přečteno 2026-11-23: „full-rack power density of 120 kW“ |
| 1.10 | Datacentrum | rozměr racku NVL72 | 2236 × 600 × 1068 mm | **O**: jediný zdroj Supermicro datasheet (souhrn vyhledávače; stránka vrátila HTTP 403, nečteno) |
| 1.11 | Datacentrum | rozměr racku/ulička (hra) | rack 0,6 × 1,2 m, ulička 1,2 m, hrubá plocha 3,5 m² na rack včetně chlazení a UPS, 65 % volné plochy patra | **O** (návrh, nezměřeno) |
| 1.12 | Datacentrum | počet racků, výkon | 12 012 m² / 3,5 = 3 432 racků/patro, 2 patra = 6 864 racků; průměr 10 kW → 68,6 MW IT, PUE 1,3 → 89 MW | **O**; průměr 10 kW je volba (mix, ne AI rack 120 kW), pro čistě AI racky by 2 patra dala 800 MW |
| 1.13 | Datacentrum | chlazení | kapalinové smyčky + střešní/technické patro; plocha chlazení = 35 % patra (zahrnuto v 1.11) | **O** |
| 1.14 | Paty | trafostanice | 4 × 40 MVA (N+1, ~36 MW při cos φ 0,9) → ≈ 108 MW aktivně; parcela ~ 40 × 60 m | **O** |
| 1.15 | Paty | generátory | 27 × 3,5 MW (N+1), po 100 m² včetně rozestupů = 2 700 m², plus nádrže | **O** |

Rozbor 1.1/1.4 zdrojů: `NVIDIA` a `dlgsc.wa.gov.au` jsou jediné dvě stránky přečtené jako HTML (V). Sekce nenalezené v HTML (ISSF GTR §6.4, CIK-FIA Appendix 13, Supermicro) jsou označeny O s důvodem.

## 2. Limity enginu pro výšku a půdorys

Základ: R = 6 378 000 m (`CubeSphere.Radius`), sektor 256 m, `LoadRadius` 600 m, `UnloadRadius` 760 m (M, `wiki/entity/what-if-planet-runtime.md:38`).

| # | Bod | Fakt (třída, cesta/zdroj) | Důsledek pro budovu |
|---|---|---|---|
| 2.1 | Přesnost a rebase | float32 ulp: 600 m 0,061 mm, 1000 m 0,061 mm, 2000 m 0,122 mm (**O**, odvozeno `calc.py`, bitový krok float32). Unity rebase po 1000 m, 10,78 km jízda, chyba 9e-7 m (**M**, `wiki/entity/what-if-planet-viewer.md:38`). Zakřivení půdorysu 160 m: L²/8R = 0,50 mm (**O**, `calc.py`) | Ani výška 415 m, ani 160 m půdorys nejsou limit. **Rozpor s briefem:** `WI-016.md:23` uvádí ulp 0,12 mm ve 1 000 m a 0,24 mm ve 2 000 m; bitový výpočet dává 0,061 mm (interval 512–1024 m) a 0,122 mm (1024–2048 m), tedy brief je 2× nad. Nemění to závěr |
| 2.2 | Budova přes hranice sektorů | Sektor 65 × 65 vrcholů po 4 m = 256 m s lokálním rámcem (**M**, `wiki/entity/what-if-planet-runtime.md`, `.planning/what-if/docs/what-if-planet-tile-curvature.md:114`: float vrchol v rámci sektoru, švy 1–14 µm). Půdorys 160 × 120 m zasáhne 1–4 sektory | Budova má **vlastní rámec** (jedna kotva, ne per sektor); sektory pod ní dostanou jen rovnou podložku. Švy mezi sektory pod patou: ≤ 14 µm (**M**), neviditelné. Riziko: jádro/výtahy přes rozhraní sektorů, proto server drží budovu jako jeden objekt, ne jako obsah sektoru |
| 2.3 | Dohled a horizont | Geometrický dohled d = √(2Rh): 415 m → 72,7 km, 500 m → 79,9 km, 1000 m → 112,9 km (**O**, `calc.py`, bez refrakce). Za 600 m jen far vrstva, jeden uzel ≈ 512 trojúhelníků, strop 480 uzlů, 223 488 trojúhelníků v letu (**M**, `wiki/entity/what-if-planet-far-layer.md:47`) | Věž za 760 m **zmizí**: domy a obsah blízkých sektorů neexistují za `UnloadRadius`. Nutná **landmark LOD vrstva** (nízká obálka: kvádr + okna jako textura, desítky trojúhelníků) kreslená nezávisle na sektorech do ≥ 75 km. Cena far vrstvy se nemění, landmark je jeden extra drawcall |
| 2.4 | Stíny a far plane | Viewer řídí near/far roviny a mlhu výškou (**M**, `wiki/entity/what-if-planet-viewer.md:49`); konkrétní hodnoty `nearClipPlane`/`farClipPlane`/`shadowDistance` v Unity kódu `Planet/**` jsem nenašel grepem (race_game, `PlanetCore.cs`, `PlanetView.cs`, `PlanetDemo.cs`, `PlanetAtmosphere.cs`) | **Díra ve znalostech** (nezměřeno). Hypotéza (O): far plane musí pokrýt ≥ 75 km pro landmark; stíny věže jen do desítek metrů. Ověří m6 (§6) |
| 2.5 | Noční okna | Viewer nemá textury ani světla budov: planetární barvy „ploché ambientní světlo, bez textur" (**M**, `wiki/entity/what-if-planet-viewer.md:50`) | Okna na landmarku = emisivní textura jedné fasády (O), ne světla; 108 pater × 160 m obvodu na 1 texturu. Náklad nezměřen (m7) |
| 2.6 | Kolize letadlo/raketoplán | Kolider sektoru na hlavním vlákně 2,6–4,8 ms, na vlákně 0,03 ms (**M**, `wiki/entity/what-if-planet-viewer.md:37`). Kolize jen pro blízké sektory | Landmark potřebuje vlastní **kolider** (kvádr, ~10 komponent) nezávislý na sektorech, baked na vlákně. Aerodynamika/raketoplán v repu nenalezena (**O**: neověřeno) |
| 2.7 | Paměť a GPU na UHD | Vrstva planety v letu +0,85 ms P95 (`low`) / +3,23 ms (`max`) nad prázdnou scénou, RAM +44..63 MiB, GPU +11 MiB (**M**, `wiki/entity/what-if-planet-viewer.md:34`); cíl P95 ≤ 16,7 ms (**M**, RG-208, `agent_pool/shared/briefs/WI-016.md:18`) | Zbývá ≈ 13,5 ms (`max`) pro budovu a město. Jedno patro: 336 sloupů + deska + jádro (O, `calc.py`) ≈ desítky tisíc trojúhelníků; řádově < 1 MiB (**O**, nezměřeno) |
| 2.8 | Streamování pater | Interiér se kreslí jen pro aktuální patro (teleport, WI-013 bod 5, `agent_pool/shared/briefs/WI-013.md:23`) | Doporučeno: aktuální patro ± 1 (výhled schodištěm/šachtou), ostatní z landmark obálky; náklad nezávisí na výšce (O, m6). Sloupy po obvodu hal tvoří okno do dalších pater jen u šachet |

Pozn.: `.planning/what-if/docs/what-if-planet-surface.md` v tomto worktree neobsahuje sekci Planet 2.0 (soubor je v `race_game/.planning/race-game/docs/what-if-planet-surface.md:140-153`); brief cituje cestu, která zde neexistuje.

## 3. Hratelnost

| # | Téma | Odvození | Třída |
|---|---|---|---|
| 3.1 | Pěší vzdálenost na patře | Jádro 36 × 20 m uprostřed, od okraje jádra k rohu 79,6 m = ≈ 57 s při 1,4 m/s (`calc.py`) | O |
| 3.2 | Výtahy | 8 výtahových šachet + 2 schodiště v jádře; teleport 0 s, `doorReachMeters` 2,0 m (WI-013 bod 5). 8 šachet kryje 4 rohy jádra × 2 | O (návrh) |
| 3.3 | Motokára v hale | Hala 160 × 120 × 12 m, trať 800 m, jeden pás 9 600 m² z 18 480 m²; arcade fyziku auta použít beze změny (existující, nezměřeno v hale); P95 uvnitř haly = m5 | O |
| 3.4 | Výhled z oken | Ve 12m hale okna po obvodu (sloupy jen po obvodu); výhled na město 415 m dolů, dohled 72,7 km (§2.3) | O |
| 3.5 | Co vidí hráč z 1 km | Věž 415 m = zorný úhel ≈ 22°; obálka + noční okna + majáky; z 10 km ≈ 2,4°, ze 50 km ≈ 0,5° (`atan(415/d)`, O) | O |

## 4. Velkoměsto v Planetě 2.0

Dnes: `SettlementClass { Village, Town, City }` s poloměry 450 / 900 / 1400 m (**M**, `src/WhatIf.Planet.Anchors/Settlements.cs:34`), cell level 11/10/9 (4,9 / 9,8 / 19,6 km, `Settlements.cs:30`), sklon ≤ 0,12 / 0,09 / 0,07 (`Settlements.cs:36`; čísla řádků orientační), město = uliční síť + nízké domy (RG-182, RG-194, viz brief). Wiki stránka o sídlech neexistuje (mezera, outbox).

| # | Co chybí | Návrh (O, nezměřeno) |
|---|---|---|
| 4.1 | Třída | `Metropolis` (nad `City`): poloměr 2 500 m, cell level 8 (39 km), nejvýš 1 na 78 km, SlopeMax ≤ 0,03 |
| 4.2 | Bloky | Rastr 120 × 120 m (ulice 12 m), jádro 600 m: výškové budovy jako low-poly obálky (kvádr, 2 LOD: 8 a 36 trojúhelníků), výška 60–200 m; okraj = dnešní nízké domy |
| 4.3 | Místo | `p20_city` (−0,293332, −0,648376, −0,702541): 18,7 m nad mořem, pobřežní nížina, reliéf 2,3 m (**M**, `race_game/.planning/race-game/docs/what-if-planet-surface.md:148`) → vhodné (rovina), ale pobřeží (`Coast`): podložka dál od vody; nutné ověřit, že tam kotva `City/Metropolis` vůbec vznikne (nezměřeno) |
| 4.4 | Rozpočet 3 ms | Sektor sídla měřil 3,14 ms = FAIL, hustota města zatěží rozpočet jako první (`agent_pool/shared/briefs/WI-016.md:16`, RG-167 e10). Střední část města: jedna instancovaná obálka na blok, ne jednotlivé domy; věž **není v sektoru**, je to serverový objekt s landmarkem (§2.2). Cíl: cold worst ≤ 3 ms jako práh m4 |

## 5. Doporučení: jedna specifikace

Půdorys 160 × 120 m (19 200 m²), 108 pater (index 0–107), **≈ 415 m** (`calc.py`: 8 + 2·5 + 2·5 + 12 + 6 + 47·3,6 + 2·5 + 51·3,6 + 6 = 414,8 m, desky v `floorHeight`; **O**). Přízemí 8 m (vstupní hala, `groundFloorHeight`). Pásy:

| Pás | fromFloor | floorCount | floorHeight | columnSpacing | slotKinds | Důvod |
|---|---|---|---|---|---|---|
| tech-base | 1 | 2 | 5,0 | 8 | `plant` | rozvodny, UPS, výměníky |
| datacenter | 3 | 2 | 5,0 | 9 | `rack_hall`, `cooling` | 3 432 racků/patro (O, §1.12) |
| karting | 5 | 1 | 12,0 | 0 | `kart_track`, `pit` | hala bez sloupů, trať 800 m |
| shooting | 6 | 1 | 6,0 | 0 | `range_10`, `range_25`, `range_50` | 120 m ≤ 160 m |
| tech-mid | 54 | 2 | 5,0 | 8 | `plant` | mezipatro, chlazení |
| tech-top | 107 | 1 | 6,0 | 8 | `plant`, `antenna` | střecha, majáky |

Ostatní patra: holá, výchozí `floorHeight` 3,6, `columnSpacing` 8.

```json
{
  "id": "building.skyscraper.v0",
  "width": 160.0, "depth": 120.0,
  "floorCount": 108,
  "groundFloorHeight": 8.0, "floorHeight": 3.6, "slabThickness": 0.3,
  "columnSpacing": 8.0,
  "core": {
    "x": 62.0, "y": 50.0, "width": 36.0, "depth": 20.0,
    "shafts": [
      {"id": "e1", "kind": "elevator"}, {"id": "e2", "kind": "elevator"},
      {"id": "e3", "kind": "elevator"}, {"id": "e4", "kind": "elevator"},
      {"id": "e5", "kind": "elevator"}, {"id": "e6", "kind": "elevator"},
      {"id": "e7", "kind": "elevator"}, {"id": "e8", "kind": "elevator"},
      {"id": "s1", "kind": "stair"},    {"id": "s2", "kind": "stair"}
    ]
  },
  "bands": [
    {"fromFloor": 1,   "floorCount": 2, "floorHeight": 5.0,  "columnSpacing": 8, "slotKinds": ["plant"]},
    {"fromFloor": 3,   "floorCount": 2, "floorHeight": 5.0,  "columnSpacing": 9, "slotKinds": ["rack_hall", "cooling"]},
    {"fromFloor": 5,   "floorCount": 1, "floorHeight": 12.0, "columnSpacing": 0, "slotKinds": ["kart_track", "pit"]},
    {"fromFloor": 6,   "floorCount": 1, "floorHeight": 6.0,  "columnSpacing": 0, "slotKinds": ["range_10", "range_25", "range_50"]},
    {"fromFloor": 54,  "floorCount": 2, "floorHeight": 5.0,  "columnSpacing": 8, "slotKinds": ["plant"]},
    {"fromFloor": 107, "floorCount": 1, "floorHeight": 6.0,  "columnSpacing": 8, "slotKinds": ["plant", "antenna"]}
  ]
}
```

Pole `core.x/y/width/depth` a jména šachet jsou návrh; skutečné tvary určuje `BuildingSpec`/`CoreSpec` z WI-013 (brief `WI-013.md:20`), WI-014 je dosadí. Zdroj čísel pásů: tabulka výše, `calc.py`; třída **O**. Parcela u paty: trafostanice 40 × 60 m, generátory 2 700 m² + nádrže (§1.14–1.15, O), 300 m střelnice jako venkovní parcela (§1.7).

## 6. Plán měření horní meze (celkem ≈ 55 min, ≤ 1 h)

| ID | Metrika | Práh (PASS) | Nástroj | Čas |
|---|---|---|---|---|
| m1 | Ulp, rebase a poloha vrcholu věže (415 m, rohy půdorysu) | chyba ≤ 0,2 mm | C# test v `tests/` (po WI-013), bez Unity | 2 min |
| m2 | Generování budovy 108 pater, počet slotů/sloupů, determinismus | čas, počet sloupů reportovat; 2 běhy shodný hash | `BuildingGenerator` (WI-013 škálový test) | 3 min |
| m3 | Landmark z 10 / 50 / 100 km na `planet-max` | P95 ≤ 16,7 ms; věž viditelná (≥ 1 px šířky) | Unity `planet-max` běh (navazující ticket) | 12 min |
| m4 | Stavba sektoru velkoměsta, cold worst | ≤ 3 ms | `WhatIf.Planet.Runtime.Experiment` | 8 min |
| m5 | P95 uvnitř motokárové haly s autem | ≤ 16,7 ms | Unity, jeden scénář | 10 min |
| m6 | Interiér bare floor ± 1 + shadow/far plane na 73 km | P95 ≤ 16,7 ms; bez ořezu věže | Unity | 8 min |
| m7 | Noční okna emissive na `low`/`max` | + ≤ 0,3 ms P95 oproti dni (návrh) | Unity | 5 min |
| m8 | Kolize letadla s landmarkem | 100 % zásahů z 5 směrů | Unity/Runtime test | 4 min |
| m9 | Přidání věže do far vrstvy a hranice sektorů | 0 děr, 0 porušení pokrytí | `Runtime.Experiment` | 3 min |

Součet 3+2+12+8+10+8+5+4+3 = 55 min (O, nezměřeno). Všechny prahy kromě P95 ≤ 16,7 ms (RG-208, M) jsou návrh.

### Navazující tickety (návrh názvu, owner, závislosti)

| Návrh | Název | Owner | Závisí na |
|---|---|---|---|
| WI-017 | Třída sídla `Metropolis` + low-poly obálky bloků v Planetě 2.0 | Sonnet, C# | — |
| WI-018 | Umístění věže (`p20_city`) + landmark LOD vrstva a kolider | Sonnet, C# + Unity | WI-014, WI-017 |
| WI-019 | Motokárová hala v Unity (trať 800 m, auto) | Sonnet, Unity | WI-013, WI-015 |
| WI-020 | Měřicí běh m1..m9 | Sonnet | WI-017..019 |
| WI-021 | Střelnice 300 m a parcela trafostanice/generátorů u paty | Sonnet | WI-014 |

## Pro uživatele a orchestrátora
- **Uživatel:** potvrdit velikost 160 × 120 × ≈ 415 m, 2 datová patra a 300 m střelnici venku; vše je návrh.
- Nenalezeno v kódu: hodnoty near/far/shadow v Unity `Planet/**` (§2.4); sekce o sídlech/městech ve wiki; brief cituje v tomto worktree neexistující cestu k Planet 2.0.
