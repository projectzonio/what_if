---
type: entity
sources:
  - tools/knowledge/README.md
  - tools/knowledge/build-rag-index.js
  - tools/knowledge/rag-query.js
  - tools/knowledge/code-graph-cs.js
  - tools/knowledge/lint-wiki.js
  - tools/knowledge/evaluate_rag.py
  - tools/knowledge/rag-evaluation.v1.json
  - tools/knowledge/_lib/project-root.js
  - tools/knowledge/test_rag_staleness.py
  - agent_pool/shared/reviews/WI-068.md
  - research/claude/graphrag-research-20261201.md
  - tools/knowledge/brief-graph-check.py
  - tools/knowledge/test_brief_graph_check.py
  - tools/knowledge/fixtures/impact/code-graph.json
  - tools/review/make-prompt.py
  - tools/review/test_make_prompt.py
  - agent_pool/shared/reviews/WI-069.md
  - tools/knowledge/test_rag_symbol_rank.py
  - agent_pool/shared/reviews/WI-071.md
  - tools/knowledge/wiki-rag-gate.py
  - tools/knowledge/test_wiki_rag_gate.py
updated: 2026-12-05
last_verified: 2026-12-03
status: implemented
aliases:
  - rag
  - graphrag lite
  - second brain
  - rag-query
  - jak hledat v projektu
---

# RAG / GraphRAG-lite (`tools/knowledge`)

Lexikální vyhledávání nad dokumentací, briefy, review, pamětí agentů, wiki,
skilly a kódem. Bez npm závislostí, výstup v `artifacts/knowledge/` (gitignored,
**každý worktree má vlastní index**).

```powershell
node tools\knowledge\rag-query.js --query "<dotaz>" --top 8   # první krok místo čtení stromu
node tools\knowledge\code-graph-cs.js <Symbol>                # volající/volaní C# symbolu
node tools\knowledge\lint-wiki.js --write-report              # integrita wiki
python -X utf8 tools\knowledge\evaluate_rag.py                # regrese vyhledávání
python -X utf8 -I tools\knowledge\wiki-rag-gate.py [--end]    # sloučená dávková brána (lint, build, eval; --end navíc audit-memory + trim-handover --check)
```

## Co vrací a co ne

- **Chunk je navigace, ne důkaz** — otevři `path:start-end` a čti zdroj.
- **Stav ticketu** (dotaz `RG-0xx stav`) vrací chunk `main:.planning/race-game/task_pool.json`:
  jeden na ticket, čtený **živě z main checkoutu**, kde `pool.py` pool mutuje.
  `tasks/RG-0xx.md` ve worktree nese stav z okamžiku odbočení větve — pro stav
  mu nevěř. Výpis všech ticketů podle stavu není otázka pro RAG:
  `python -X utf8 agent_pool/scripts/pool.py status` (v main checkoutu).
- **C# karty** (`Code graph`) jsou lexikální: přetížení a dynamické volání
  nerozliší.
- **Dovednostní karty** (`Skill cards`, od 2026-10-24) stojí hned pod hlavičkou: max. 2
  skilly z `.claude/skills` se zdůvodněním — chunk skillu ve výsledcích, wiki stránka ve
  výsledcích cituje skill v `sources` (hrana grafu; stránka citující > 2 skilly je rozcestník
  a nepočítá se), nebo ≥ 2 společné termy dotazu s popisem skillu. Registr: [[agent-skills]].
  Změna skillu přestaví index stejně jako změna wiki.

## Čerstvost indexu

`rag-query.js` index před dotazem sám přestaví (~5 s), když se změnil Git HEAD
worktree, hash `task_pool.json` v main checkoutu, některá `wiki/*.md` je novější
než index, nebo je starší než 24 h. `--no-rebuild` to vypne. Do 2026-10-19
jen varoval po 24 h: index second-brain worktree z 2026-10-11 hlásil RG-077/078
jako `todo` osm dní po jejich dokončení.

## Měřítka (2026-10-19, worktree na `main` 0ec19e9)

2 821 chunků / 591 zdrojů, C# graf 189 souborů / 1 545 metod / 15 947 hran,
build ~4 s. Ranking konstanty jsou zatím zonio ladění, ne race_game měření —
`evaluate_rag.py` je baseline pro jejich změnu.

Souvisí: [[obsidian-wiki-conventions]], [[external-tools-zonio]],
[[knowledge-layer-separate-from-zonio]].

## Graf závislostí (RG-121, 2026-11-02)

- Směr A rozbalí i `sources:` ve tvaru **adresáře** (`src/NightRacer.Streaming/`) na nejlépe odpovídající indexovaný soubor; dřív se hlásil jako „NOT INDEXED“, přestože soubory pod ním v indexu byly. Případy `graph-*` v `rag-evaluation.v1.json` používají `expectedNeighbourAny`.
- Díra v grafu je oblast kódu bez stránky: v What If ji hledá `brief-graph-check.py` (při psaní briefu). `audit-graph-areas.py` (audit) a `measure-ticket-coverage.py` (podíl cest ticketů s wiki stránkou + sousedem) existují jen v race_game, sem přeneseny nebyly. Před opravou 6 %, po 100 % (dotaz = cesta) / 94 % (dotaz = jen název souboru), viz outbox RG-121.

## Indexace a čerstvost code-graphu (WI-068, 2026-12-02)

- **Historický nález → oprava:** `research/claude/graphrag-research-20261201.md` §Shrnutí bod 3 (141 ze 157 Unity skriptů mimo index, `rust` a `.mjs` chyběly) je opraven tady ve WI-068 (review `agent_pool/shared/reviews/WI-068.md`); hrany mezi jazyky (Rust/Python/JS) dál chybí.
- `build-rag-index.js` indexuje `engine-unity/WhatIf/Assets/{Scripts,Editor}` (dřív chybná cesta `What If`), `rust/`, `research/`, `architecture/`, `decisions/`, `integration/` a `.mjs/.cjs`; `tools/knowledge/fixtures/` je ve SKIP indexu i code-graphu (fixtury nejsou korpus). Měřeno jednou: 5922 → 7334 chunků, build ~2,5 → ~2,9 s.
- `code-graph-cs.js` `isStale` pozná změněný i **nový** `.cs`; `loadFreshGraph()` zastaralý/chybějící graf přestaví (~0,9 s / 371 souborů) a při selhání vrátí starý s varováním. `rag-query.js` hlásí přestavbu na stderr. Test `test_rag_staleness.py` nad `tools/knowledge/fixtures/staleness/` (kořen přes `WHATIF_CODE_GRAPH_ROOT`).
- `evaluate_rag.py` umí `expectedCodeCard` (podřetězec symbolu Code graph karty); případy `wi068-code-card-*`.
- Pozor: hrany grafu jsou resolvované **jen podle jména** (`edge.to` = všechny symboly toho jména) — nástroj, který z nich odvozuje „volající“, musí víceznačné hrany odfiltrovat (review WI-069, Rework 1).
- Stránka Dílny je rozdělená: [[workshop]] (rozcestník) → [[workshop-client]], [[workshop-server]], [[workshop-site]], [[workshop-units]], [[workshop-zonio-lab]], [[workshop-qa-lab]].

## Účinné znění v úryvku (audit 2026-12-05)

- `build-rag-index.js`: YAML frontmatter `.md` je v textu chunku maskovaný (offsety a řádky sedí); aliasy a `sources` se do skóre prvního chunku dál započítají (`indexOnlyText`, neukládá se). Dřív první úryvek wiki stránky vracel jen seznam zdrojů a aliasů.
- Banner historie v prvních 6 řádcích (`> **Historie`, `> **Překonáno`, `> **Účinn…`, `> **Stav (doplněno`) označí ostatní chunky dokumentu `historical: true` a `statusNote` „Historický text; účinný stav: cesta:řádek — …“; `rag-query.js` ho vypíše jako `> ⚠ HISTORIE`.
- Směr A (stránka → `sources:`) rozdělí ID v dotazu (`písmena-číslice`), takže dotaz na ADR najde soubor toho ADR mezi zdroji stránky.
- `evaluate_rag.py`: `expectedGraphNeighbourAny` jen z `graphNeighbors` (hrana, ne přímý zásah), `expectedSnippetAny` / `forbiddenSnippetAny` v textu prvních `snippetTop` výsledků. Případy `mem20261203-*` a `mem20261205-*`.

## Impact vlastněných cest — push místo pull (WI-069, 2026-12-02)

- `brief-graph-check.py WI-0xx [--impact-only]` vypíše sekci **Impact**: C# volající mimo `### Exact write ownership` (`path:řádek`, ≤ 15 souborů), související `reviews/*.md` a otevřené položky `follow-ups.md`, které vlastněné cesty zmiňují. Výstup je deterministický (2 běhy bajtově shodné); limity 15 / 25 řádků / 2200 znaků jsou návrh, nezměřeno.
- `make-prompt.py start|rework` sekci vloží do startovacího promptu (nad limit jen odkaz na brief); ticket bez C# cest dostane větu, že graf pro jazyk neexistuje. Chybějící/zastaralý `latest-code-graph.json` → řádek **MISSING/STALE**, ne tiché prázdno.
- Filtr víceznačných hran (`find_cs_callers`): cíl **s namespace** se počítá jen když soubor volajícího na namespace odkazuje (`using`, `namespace`, kvalifikace); cíl **bez namespace** jen když je celé `edge.to` vlastněné a volající je ve stejném projektovém adresáři (první dva segmenty cesty). Ostatní jdou do souhrnného řádku „N souborů se shodou jména“. Důvod: graf nezná BCL, takže `Encoding.UTF8.GetString(...)` vypadal jako volání vlastněného `GetString` (review [[review-tools]] WI-069 Rework 1).
- Testy: `test_brief_graph_check.py` (8, fixtura `tools/knowledge/fixtures/impact/**` včetně `BclGetStringCaller.cs`), `test_make_prompt.py` (3). HTTP/WS, reflexe a Unity callbacky graf nevidí — prázdný výpis neznamená „nikdo to nevolá“.

## Holý název C# typu → definující soubor (WI-071, 2026-12-02)

- Dotaz o 1–2 slovech, z nichž jedno je (bez ohledu na velikost písmen) název `class/struct/interface/enum/record` v `latest-code-graph.json`, dá chunkům definujícího `.cs`, které se překrývají s řádky definice, bonus `SYMBOL_RANK_BONUS = 12` (`rag-query.js` `symbolDefinitionRanges`, ve výpisu `Matched: symbol:definition`). Metody a delší dotazy bonus nedostanou; hodnota 12 je návrh, nezměřeno mimo eval suite.
- Důvod: BM25 upřednostnil tasky/briefy, které jméno opakují (`ZonioControlClient` měl `.cs` mimo top 5). Ověřeno v review: `ZonioControlClient`, `WorkshopBootstrap`, `ConsoleView`, `AlignmentBuilder` → definující soubor #1. Případy `symbol-name-*`, test `test_rag_symbol_rank.py` (syntetický index přímo do `search()`).
- Stejný ticket přidal do `scripts/test.ps1` runner `zonio-preflight-selftest` ([[workshop-qa-lab]] preflight, WI-067; běží v `check.ps1`).

## Runtime graf scény (RG-125, 2026-11-03) — jen race_game

`runtime-graph.py` v What If není (ověřeno 2026-12-05); příkazy níže jsou historie race_game.

```powershell
python -X utf8 -I tools\knowledge\runtime-graph.py snapshot --report-dir <agent-port dir> --label <label>   # živý player přes `agent-port-runtime` (race_game)
python -X utf8 -I tools\knowledge\runtime-graph.py build --label <label>
node tools\knowledge\build-rag-index.js
```

- Snapshot `tree` běžícího playeru → **vzory** (sbalená jména sektorů/chunků) s komponentami. Typ je first-party C# (z C# grafu),
  Unity built-in (explicitní seznam `UNITY_BUILTIN`) nebo `unresolved` — žádný „ostatní“ koš; nový built-in se ukáže jako unresolved.
- Hrana **„kdo to postavil“** s polem `evidence`: `new-gameobject-literal` (silná), `name-literal` (u obecných jmen může minout),
  `parent-creator` (zděděná od rodiče, např. KN5 meshe z `Kn5Track.cs` — odvozená, **ne důkaz**).
- Index: jeden chunk na vzor, virtuální cesta `runtime:<label>:<vzor>`; `rag-query.js` k zásahu přidá builder `.cs` do Graph neighbors
  a stránku, která builder cituje v `sources:`. Snapshoty `artifacts/knowledge/runtime/` jsou git-ignored a **per worktree** (bez nich
  runtime lane mlčí, eval projde i tak).
- Snapshot vidí jen načtené sektory u spawnu. Viadukt nemá samostatné pilíře (jeden mesh `Viaduct` na sektor).
- Čísla: worldgen seed 1 tunel 574 uzlů / 21 vzorů, Gunsai 1570 / 36; build indexu 1,8 → 2,1 s se dvěma snapshoty.
- Otevřené: `evaluate_rag.py` nemá `requiresRuntime` (runtime případy jsou proto volné); `rag-query.js` bere jen 2 zdroje na stránku.
