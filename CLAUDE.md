# MTG Deck Intelligence Engine — CLAUDE.md

## Project Overview

A .NET 10 knowledge graph engine that aggregates Magic: The Gathering deck data from
multiple sources (EDHREC, EDHTop16, Spicerack, Scryfall, Moxfield), stores it as RDF
triples in a triplestore, and exposes a query API for deck recommendations, card
frequency analysis, budget filtering, and competitive performance insights.

**Core problem it solves:** EDHREC shows *popularity*, EDHTop16 shows *tournament
performance*. These are different signals. This engine fuses them into a single knowledge
graph so you can ask: "What are the most tournament-winning cards in Xyris decks that
cost under €5?" — a query no single source can answer alone.

**Primary use case:** Commander (EDH) format, initially scoped to the commander
Xyris, the Writhing Storm (Temur wheels/tokens archetype).

---

## Tech Stack

| Layer | Technology |
|---|---|
| Runtime | .NET 10 / ASP.NET Core 10 |
| RDF library | dotNetRDF 3.x (`dotnet add package dotNetRdf`) |
| SHACL validation | `dotnet add package dotNetRdf.Shacl` |
| Triplestore client | `dotnet add package dotNetRdf.Client` |
| Local triplestore | Apache Jena Fuseki (Docker) |
| Production triplestore | Amazon Neptune (AWS — RDF/SPARQL mode) |
| Background workers | `IHostedService` + `BackgroundService` |
| HTTP client | `HttpClient` with `IHttpClientFactory` |
| Serialisation | `System.Text.Json` |
| Tests | xUnit + Testcontainers (Fuseki container) |

### Why dotNetRDF
- THE canonical .NET RDF library, actively maintained (v3.4.1, Oct 2025)
- In-memory SPARQL engine (Leviathan) for unit tests without a running store
- `SparqlQueryClient` connects to any SPARQL 1.1 HTTP endpoint (Fuseki, Neptune)
- `ShaclProcessor` validates graphs against SHACL shapes before write

---

## Project Structure

```
MtgDeckEngine/
├── CLAUDE.md                          ← you are here
├── docker-compose.yml                 ← Fuseki + the API
├── docker/
│   └── fuseki/
│       └── config.ttl                 ← Fuseki dataset config
├── src/
│   ├── MtgDeckEngine.Api/             ← ASP.NET Core 8 Web API
│   │   ├── Program.cs
│   │   ├── Controllers/
│   │   │   ├── CommandersController.cs
│   │   │   └── CardsController.cs
│   │   └── appsettings.json
│   │
│   ├── MtgDeckEngine.Core/            ← Domain interfaces + models
│   │   ├── Interfaces/
│   │   │   ├── IIngestorService.cs
│   │   │   ├── IGraphRepository.cs
│   │   │   └── IDeckRecommendationService.cs
│   │   └── Models/
│   │       ├── CardDto.cs
│   │       ├── DeckDto.cs
│   │       └── TournamentEntryDto.cs
│   │
│   ├── MtgDeckEngine.Ontology/        ← RDF/OWL ontology + SHACL shapes
│   │   ├── mtg-ontology.ttl           ← OWL class definitions
│   │   ├── mtg-shapes.ttl             ← SHACL validation shapes
│   │   └── bootstrap/
│   │       └── seed-xyris.ttl         ← small seed dataset for dev/tests
│   │
│   ├── MtgDeckEngine.Ingestion/       ← ETL background workers
│   │   ├── Workers/
│   │   │   ├── ScryfallIngestorWorker.cs
│   │   │   ├── EdhrecIngestorWorker.cs
│   │   │   ├── EdhTop16IngestorWorker.cs
│   │   │   └── SpicerackIngestorWorker.cs
│   │   ├── Mappers/
│   │   │   ├── ScryfallToRdfMapper.cs
│   │   │   ├── EdhrecToRdfMapper.cs
│   │   │   └── TournamentToRdfMapper.cs
│   │   └── Http/
│   │       ├── ScryfallClient.cs
│   │       ├── EdhrecClient.cs
│   │       ├── EdhTop16Client.cs
│   │       └── SpicerackClient.cs
│   │
│   └── MtgDeckEngine.Graph/           ← dotNetRDF wrappers + SPARQL
│       ├── FusekiGraphRepository.cs
│       ├── InMemoryGraphRepository.cs ← for tests
│       ├── ShaclValidator.cs
│       └── Queries/
│           ├── CardFrequencyQuery.sparql
│           ├── BudgetFilterQuery.sparql
│           ├── TournamentWinnersQuery.sparql
│           └── SynergyQuery.sparql
│
└── tests/
    ├── MtgDeckEngine.UnitTests/
    └── MtgDeckEngine.IntegrationTests/
```

---

## Data Sources

### 1. Scryfall — Card Data (prices, oracle text, colours, legality)
- **Base URL:** `https://api.scryfall.com`
- **Auth:** None required. `User-Agent` **and** `Accept` headers are both
  mandatory — `HttpClient` sends no User-Agent by default, so set it explicitly
  on the named client registration.
- **Rate limit:** 500ms (2/sec) for `/cards/search` and `/cards/named`;
  100ms for all other methods.
- **Key endpoints:**
  ```
  GET /cards/named?exact=Xyris, the Writhing Storm
  GET /cards/search?q=commander%3AXYRIS&format=json
  GET /cards/search?q=is%3Agamechanger   ← WotC Game Changers list (53 cards)
  GET /bulk-data   ← index of bulk downloads (see below)
  ```
- **Bulk data format (changed):** the plain-JSON-array `download_uri` /
  `size` fields are **gone**. Entries now expose `jsonl_download_uri` and
  `compressed_size` — a **gzipped JSON Lines** file (~78 MB gz, ~624 MB
  decompressed for `default_cards`). `ScryfallBulkCache` decompresses on the
  way to disk and sniffs array-vs-JSONL when reading, so older caches still load.
- **Fields to extract:** `name`, `oracle_id`, `colors`, `color_identity`,
  `prices.eur`, `prices.usd`, `type_line`, `oracle_text`, `legalities.commander`,
  `game_changer` (bool — WotC's official Game Changer flag, per card)
- **Printing selection matters:** `default_cards` lists **every** printing.
  Many are unpriced (gold-bordered, memorabilia, digital) and a few carry bogus
  near-zero listings. `ScryfallBulkCache.PickPrinting` takes the cheapest
  *purchasable paper* printing above 5% of that card's median price. Getting
  this wrong makes expensive staples look free to the budget builder.
- **Notes:** Use the bulk data download for initial seed; use individual card
  lookups for incremental updates. Oracle ID is the stable card identifier across printings.

### 2. EDHREC — Popularity & Synergy Data
- **Base URL:** `https://json.edhrec.com`
- **Auth:** None required
- **Key endpoints:**
  ```
  GET /pages/commanders/xyris-the-writhing-storm.json
  GET /pages/commanders/{slug}.json    ← any commander slug
  ```
- **Slug format:** lowercase, spaces and commas replaced with hyphens
  e.g. "Atraxa, Praetors' Voice" → `atraxa-praetors-voice`
- **Fields to extract per card:** `name`, `inclusion` (%), `synergy` (score),
  `num_decks`, `potential_decks`, category (creature/removal/ramp/draw/wheel/land etc.)
- **Notes:** The response contains `cardlists` array — each entry is a category
  (e.g. "Ramp", "Card Draw") containing an array of card objects.

### 3. EDHTop16 — retired, not broken-and-ignored
- **Base URL:** `https://edhtop16.com/api/graphql`
- **Status:** **off by default** (`Ingestion:EnableEdhTop16 = false`).
  The production endpoint answers every plain-text query with *"Only persisted
  queries are allowed in production"*. Re-confirmed 2026-12-20.
- **Not worked around.** They disabled plain-text queries deliberately and
  publish no persisted-query hashes; /about advertises "a robust API" and points
  at their Discord for access. Harvesting the hashes out of their frontend would
  be circumventing an access control on someone else's service, so the source is
  retired instead.
- **What replaced it: nothing had to.** EDHTop16 is sponsored by TopDeck.gg,
  which this engine ingests directly — the same upstream one hop earlier.
  Measured in the graph: **56,182 tournament decks from `topdeck` against 125
  left over from `edhtop16`**, 99.8% to 0.2%.
- **The flag had been `true` for months while failing on every run**, with the
  error swallowed into a warning and `edhTop16Ingested: false` in a summary that
  otherwise read as success. A setting that is on and cannot work is worse than
  one that is off and says why — which is the actual fix here. The refusal is
  now its own type (`EdhTop16UnavailableException`), the message names the
  setting and the Discord route, and the orchestrator logs it at **Error**: a
  warning reads as "might work next time", and that is precisely how this went
  unnoticed.
- **The client is unchanged** and works the moment access exists.

### 4. Spicerack.gg — Tournament Decklists with Win/Loss Records
- **Base URL:** `https://api.spicerack.gg`
- **Auth:** API key required (free registration at spicerack.gg)
- **Key endpoint:**
  ```
  GET /api/export-decklists/?num_days=90&event_format=COMMANDER&decklist_as_text=true
  ```
- **Response fields per entry:** `TID`, `tournamentName`, `format`, `players`,
  `startDate`, `swissRounds`, `topCut`, and per-player: `name`, `decklist` (Moxfield URL),
  `winsSwiss`, `lossesSwiss`, `draws`, `winsBracket`, `lossesBracket`
- **Notes:** This is the primary source for win/loss ratios. `winsSwiss + winsBracket`
  gives total wins per player per tournament.

### 5. Moxfield — Community Decklists (Phase 2)
- **Base URL:** `https://api.moxfield.com`
- **Auth:** Custom User-Agent required — email support@moxfield.com
- **Key endpoint:** `GET /v2/decks/all/{deckId}` (public decks only)
- **Fields:** commander, mainboard cards, views, likes, last updated
- **Notes:** Do NOT scrape without the custom User-Agent. Add as Phase 2 after
  getting API access. In Phase 1, Spicerack decklists (linked to Moxfield) can
  be fetched individually once you have the User-Agent.

---

## RDF Ontology

### Prefixes

```turtle
@prefix mtg:  <http://example.org/mtg#> .
@prefix rdf:  <http://www.w3.org/1999/02/22-rdf-syntax-ns#> .
@prefix rdfs: <http://www.w3.org/2000/01/rdf-schema#> .
@prefix owl:  <http://www.w3.org/2002/07/owl#> .
@prefix xsd:  <http://www.w3.org/2001/XMLSchema#> .
@prefix sh:   <http://www.w3.org/ns/shacl#> .
```

### Classes (TBox — the ontology schema)

```turtle
mtg:Card           a owl:Class .    # Any MTG card (oracle identity)
mtg:Commander      a owl:Class ;    # Card that is a legal Commander
                   rdfs:subClassOf mtg:Card .
mtg:Deck           a owl:Class .    # 100-card Commander deck
mtg:Tournament     a owl:Class .    # A competitive event
mtg:TournamentEntry a owl:Class .   # One player's result in one tournament
mtg:Color          a owl:Class .    # W U B R G C
mtg:Category       a owl:Class .    # ramp, draw, removal, wheel, token, land…
```

### Key Properties

```turtle
# Card properties
mtg:hasName          a owl:DatatypeProperty ; rdfs:domain mtg:Card ; rdfs:range xsd:string .
mtg:hasOracleId      a owl:DatatypeProperty ; rdfs:domain mtg:Card ; rdfs:range xsd:string .
mtg:hasColor         a owl:ObjectProperty  ; rdfs:domain mtg:Card ; rdfs:range mtg:Color .
mtg:hasTypeLine      a owl:DatatypeProperty ; rdfs:domain mtg:Card ; rdfs:range xsd:string .
mtg:hasPriceEur      a owl:DatatypeProperty ; rdfs:domain mtg:Card ; rdfs:range xsd:decimal .
mtg:hasPriceUsd      a owl:DatatypeProperty ; rdfs:domain mtg:Card ; rdfs:range xsd:decimal .
mtg:inCategory       a owl:ObjectProperty  ; rdfs:domain mtg:Card ; rdfs:range mtg:Category .

# EDHREC-derived (per commander context — these are commander-scoped)
mtg:hasInclusionPct  a owl:DatatypeProperty ; rdfs:range xsd:decimal . # 0.0–100.0
mtg:hasSynergyScore  a owl:DatatypeProperty ; rdfs:range xsd:decimal . # can be negative
mtg:hasNumDecks      a owl:DatatypeProperty ; rdfs:range xsd:integer .

# Deck properties
mtg:containsCard     a owl:ObjectProperty  ; rdfs:domain mtg:Deck ; rdfs:range mtg:Card .
mtg:hasCommander     a owl:ObjectProperty  ; rdfs:domain mtg:Deck ; rdfs:range mtg:Commander .
mtg:hasSource        a owl:DatatypeProperty ; rdfs:domain mtg:Deck ; rdfs:range xsd:string .
mtg:hasTotalPriceEur a owl:DatatypeProperty ; rdfs:domain mtg:Deck ; rdfs:range xsd:decimal .

# Tournament
mtg:hasName          rdfs:domain mtg:Tournament .
mtg:hasDate          a owl:DatatypeProperty ; rdfs:domain mtg:Tournament ; rdfs:range xsd:date .
mtg:hasPlayerCount   a owl:DatatypeProperty ; rdfs:domain mtg:Tournament ; rdfs:range xsd:integer .
mtg:hasFormat        a owl:DatatypeProperty ; rdfs:domain mtg:Tournament ; rdfs:range xsd:string .

# TournamentEntry
mtg:inTournament     a owl:ObjectProperty  ; rdfs:domain mtg:TournamentEntry ; rdfs:range mtg:Tournament .
mtg:hasDeck          a owl:ObjectProperty  ; rdfs:domain mtg:TournamentEntry ; rdfs:range mtg:Deck .
mtg:hasPlacement     a owl:DatatypeProperty ; rdfs:domain mtg:TournamentEntry ; rdfs:range xsd:integer .
mtg:hasWinsSwiss     a owl:DatatypeProperty ; rdfs:domain mtg:TournamentEntry ; rdfs:range xsd:integer .
mtg:hasLossesSwiss   a owl:DatatypeProperty ; rdfs:domain mtg:TournamentEntry ; rdfs:range xsd:integer .
mtg:hasWinsBracket   a owl:DatatypeProperty ; rdfs:domain mtg:TournamentEntry ; rdfs:range xsd:integer .
```

### URI Strategy

Use stable, source-agnostic URIs:
```
Cards:       mtg:card/{oracle-id}          e.g. mtg:card/47a6234f-309f-...
Commanders:  mtg:commander/{slug}          e.g. mtg:commander/xyris-the-writhing-storm
Decks:       mtg:deck/{source}/{source-id} e.g. mtg:deck/spicerack/T-12345-p3
Tournaments: mtg:tournament/{source}/{id}  e.g. mtg:tournament/edhtop16/E-789
Colors:      mtg:color/W  mtg:color/U  mtg:color/B  mtg:color/R  mtg:color/G
Categories:  mtg:category/ramp  mtg:category/draw  mtg:category/removal ...
```

---

## SHACL Validation Shapes

```turtle
# File: src/MtgDeckEngine.Ontology/mtg-shapes.ttl

mtg:DeckShape a sh:NodeShape ;
  sh:targetClass mtg:Deck ;
  sh:property [
    sh:path mtg:hasCommander ;
    sh:minCount 1 ;
    sh:maxCount 1 ;
    sh:class mtg:Commander ;
    sh:message "A deck must have exactly one Commander."
  ] ;
  sh:property [
    sh:path mtg:containsCard ;
    sh:minCount 99 ;
    sh:maxCount 100 ;
    sh:message "A Commander deck must contain 99 or 100 cards."
  ] .

mtg:CardShape a sh:NodeShape ;
  sh:targetClass mtg:Card ;
  sh:property [
    sh:path mtg:hasOracleId ;
    sh:minCount 1 ;
    sh:datatype xsd:string ;
    sh:message "Card must have a Scryfall oracle ID."
  ] ;
  sh:property [
    sh:path mtg:hasName ;
    sh:minCount 1 ;
    sh:datatype xsd:string
  ] .

mtg:TournamentEntryShape a sh:NodeShape ;
  sh:targetClass mtg:TournamentEntry ;
  sh:property [ sh:path mtg:inTournament ; sh:minCount 1 ] ;
  sh:property [ sh:path mtg:hasDeck      ; sh:minCount 1 ] ;
  sh:property [ sh:path mtg:hasPlacement ; sh:minCount 1 ; sh:datatype xsd:integer ] .
```

---

## Key SPARQL Queries

### 1. Core Xyris Cards by Win Rate + Budget
```sparql
PREFIX mtg: <http://example.org/mtg#>

SELECT ?cardName ?placement ?inclusion ?priceEur WHERE {
  # Cards appearing in Xyris decks that reached Top 4
  ?entry mtg:hasCommander mtg:commander/xyris-the-writhing-storm ;
         mtg:hasPlacement  ?placement ;
         mtg:hasDeck       ?deck .
  FILTER(?placement <= 4)

  ?deck mtg:containsCard ?card .
  ?card mtg:hasName        ?cardName ;
        mtg:hasPriceEur    ?priceEur .

  OPTIONAL { ?card mtg:hasInclusionPct ?inclusion }

  FILTER(?priceEur < 5.0)
}
ORDER BY DESC(?placement) DESC(?inclusion)
```

### 2. Popularity vs Performance Gap (cards popular but never win)
```sparql
PREFIX mtg: <http://example.org/mtg#>

SELECT ?cardName ?inclusion (COUNT(?entry) AS ?topCutAppearances) WHERE {
  ?card mtg:hasName        ?cardName ;
        mtg:hasInclusionPct ?inclusion .
  FILTER(?inclusion > 40)

  OPTIONAL {
    ?entry mtg:hasPlacement ?p ; mtg:hasDeck ?deck .
    FILTER(?p <= 8)
    ?deck mtg:containsCard ?card .
  }
}
GROUP BY ?cardName ?inclusion
HAVING (COUNT(?entry) = 0)   # Popular but zero top-cut appearances
ORDER BY DESC(?inclusion)
```

### 3. Budget Deck Builder (closest to optimal within budget)
```sparql
PREFIX mtg: <http://example.org/mtg#>

SELECT ?deck ?totalPrice (COUNT(?card) AS ?cardCount) WHERE {
  ?deck mtg:hasCommander mtg:commander/xyris-the-writhing-storm ;
        mtg:hasTotalPriceEur ?totalPrice .
  FILTER(?totalPrice <= 100.0)    # €100 budget

  ?entry mtg:hasDeck ?deck ;
         mtg:hasPlacement ?p .
  FILTER(?p <= 16)               # must have top-cut

  ?deck mtg:containsCard ?card .
}
GROUP BY ?deck ?totalPrice
ORDER BY DESC(?p) ASC(?totalPrice)
LIMIT 5
```

### 4. Card Co-occurrence (synergy packages)
```sparql
PREFIX mtg: <http://example.org/mtg#>

SELECT ?nameA ?nameB (COUNT(?deck) AS ?coAppearances) WHERE {
  ?deck mtg:hasCommander mtg:commander/xyris-the-writhing-storm ;
        mtg:containsCard ?cardA ;
        mtg:containsCard ?cardB .
  ?cardA mtg:hasName ?nameA ; mtg:inCategory mtg:category/wheel .
  ?cardB mtg:hasName ?nameB ; mtg:inCategory mtg:category/wheel .
  FILTER(?cardA != ?cardB && STR(?nameA) < STR(?nameB))
}
GROUP BY ?nameA ?nameB
HAVING (COUNT(?deck) > 5)
ORDER BY DESC(?coAppearances)
```

### 5. Budget Swap Suggestions
```sparql
PREFIX mtg: <http://example.org/mtg#>

# "What can replace Wheel of Fortune (€40) under €5 with similar synergy?"
SELECT ?altName ?altPrice ?altInclusion WHERE {
  # Find the expensive card's category
  mtg:card/wheel-of-fortune mtg:inCategory ?cat .

  # Find alternatives in same category
  ?altCard mtg:inCategory       ?cat ;
           mtg:hasName          ?altName ;
           mtg:hasPriceEur      ?altPrice ;
           mtg:hasInclusionPct  ?altInclusion .

  FILTER(?altPrice < 5.0)
  FILTER(?altCard != mtg:card/wheel-of-fortune)
}
ORDER BY DESC(?altInclusion)
LIMIT 5
```

---

## API Endpoints to Build

```
GET  /api/commanders/{slug}/recommendations
     ?maxPriceEur=50&minInclusion=20&source=tournament|edhrec|all
     → Ranked card list for this commander within budget

GET  /api/commanders/{slug}/meta
     → Tournament win rates, top placements, meta share %

GET  /api/commanders/{slug}/cards/top
     ?category=wheel|ramp|draw|removal&limit=20
     → Top cards by category for this commander

GET  /api/commanders/{slug}/budget-builds
     ?maxTotalEur=100
     → Closest tournament-proven decklists within budget

GET  /api/cards/{oracleId}/swap-suggestions
     ?maxPriceEur=5
     → Budget alternatives in same category

GET  /api/commanders/{slug}/build-deck
     ?totalBudgetEur=150&maxBracket=3&maxCardPriceEur=20
     → Complete 99-card deck within budget, capped at the given Commander
       Bracket. Ranked by real tournament win rate (see below).

GET  /api/commanders/discover
     ?maxBracket=3&maxBudgetEur=200&minDeckCount=3
     → The inverse of the deck builder: which commanders suit this bracket and
       budget? Grouped by command zone (partner pairs count once), ranked by the
       Wilson lower bound of tournament win rate so thin samples sink.

GET    /api/decks                → saved decks, newest first (?commander=slug)
GET    /api/decks/{id}           → one saved deck with its full card list
GET    /api/decks/{id}/export    → text/plain "N Card Name" list (Moxfield/Archidekt)
DELETE /api/decks/{id}           → delete a saved deck
POST   /api/decks/build-and-save → build + persist in one call (what the UI uses)

GET  /api/commanders/{slug}/build-deck/export
     ?totalBudgetEur=120&maxBracket=3
     → Same build, returned as a pasteable decklist instead of JSON

POST /api/decks/verify-candidates
     { deckList, candidates[], commanderSlug? }
     → text/plain: a pasteable question about each candidate, with every
       card's oracle text inline. Calls no model.
POST /api/decks/verify-candidates/apply
     { deckList, candidates[], verdictsJson }
     → the answer, checked verdict by verdict against the real oracle text

POST /api/decks/primer/save
     { name, deckList, primer?, commanderSlug? }
     → Save a pasted list together with its primer; returns the deck id
GET  /api/decks/{id}/primer
     → The playable view of a saved deck. The phone's entry point:
       the UI deep-links as /?deck={id}

POST /api/decks/primer
     { deckList, primer?, commanderSlug? }
     → The navigable view of a deck: cards, combos from the written primer and
       from Commander Spellbook, and which cards belong to which

POST /api/decks/upgrade
     { deckList, commanderSlug?, maxCardPriceEur?, maxBracket?,
       onlySuggestPrintedAfter?, suggestionsPerCut? }
     → Audit an existing list and propose replacements: what is banned, what is
       over the price cap, and ranked candidates for each slot
POST /api/decks/upgrade/export
     → The same plan as a pasteable decklist with every top pick taken

GET  /api/ingest/trigger
     → Manually trigger ingestion cycle (dev only)

GET  /health      → ASP.NET Core health check endpoint
```

---

## ETL Worker Pattern

Each ingestor implements the same interface:

```csharp
// src/MtgDeckEngine.Core/Interfaces/IIngestorService.cs
public interface IIngestorService
{
    string SourceName { get; }
    Task IngestAsync(CancellationToken ct);
}
```

Each worker:
1. Fetches JSON from the source API
2. Maps to intermediate DTOs
3. Builds RDF triples using dotNetRDF `IGraph`
4. Runs SHACL validation (`ShaclProcessor.Validate(graph, shapesGraph)`)
5. Writes validated triples to Fuseki via `SparqlUpdateClient`

Rate limiting: use `Polly` with exponential backoff + jitter for all HTTP clients.
Retry policy: 3 retries, 429 → respect `Retry-After` header.

### dotNetRDF snippet — building triples

```csharp
var g = new Graph();
g.NamespaceMap.AddNamespace("mtg", new Uri("http://example.org/mtg#"));

var card = g.CreateUriNode(new Uri($"http://example.org/mtg#card/{oracleId}"));
var hasName = g.CreateUriNode("mtg:hasName");
var rdfType  = g.CreateUriNode(RdfSpecsHelper.RdfType);
var cardClass = g.CreateUriNode("mtg:Card");

g.Assert(card, rdfType,  cardClass);
g.Assert(card, hasName,  g.CreateLiteralNode(name));
g.Assert(card, g.CreateUriNode("mtg:hasPriceEur"),
               g.CreateLiteralNode(price.ToString(), new Uri(XmlSpecsHelper.XmlSchemaDataTypeDecimal)));
```

### Seeing the SPARQL a request actually runs

The deck queries are generated from request parameters, so the files in
`queries/` are examples, not the real thing. Add `explain=true` to any of
`/recommendations`, `/build-deck`, `/meta` or `/discover` and you get the exact
query for those parameters as `text/plain`, with the rationale as SPARQL
comments so the output is runnable as-is:

```bash
bin/explain '/api/commanders/xyris-the-writhing-storm/build-deck?totalBudgetEur=120&maxBracket=3'
bin/explain '/api/commanders/discover?maxBracket=3&maxBudgetEur=200' --run
bin/explain '/api/commanders/xyris-the-writhing-storm/meta' --save out/
```

Two things the SPARQL will not show you, because they do not happen in the
graph: **ranking and packing are C#**, over the rows the query returns (Wilson
lower bound for commanders, the shrunk win-rate blend for cards, the greedy
budget knapsack), and the **Commander Bracket comes from Commander Spellbook
over HTTP**. Re-running the query and sorting by `winRate` will not reproduce
the API's ordering.

### Improving a list you already play is a different problem

Everything else in this engine is `commander slug → 99 cards`. `POST
/api/decks/upgrade` is the other direction: a list goes in, a diff comes out.
A list that exists carries constraints a fresh build does not — its archetype
is already chosen, the pilot already owns the cards, and the useful output is
what to change, not a deck.

**Card facts come from the Scryfall bulk cache, not the triplestore.** The
graph indexes only cards that appeared in some ingested deck — about 13,000 of
Scryfall's 39,000 — so a pasted list routinely contains cards it has never
seen (4 of 100 on the first list tried), and a candidate pool drawn from it
silently excludes everything nobody has played yet. The graph is the right home
for the *signal*; it is not a card index.

**Candidates are ranked against the card leaving the slot, not in the
abstract**, and deliberately not by popularity. A commander with both a casual
and a competitive shell has an EDHREC profile describing the casual one — for
Omarthis, a +1/+1-counters deck of Steel Overseer and Urza lands, nothing like
the cEDH artifact list. Ranking replacements for a competitive deck by
inclusion rate recommends the other deck. `UpgradeScorer` keys on function
overlap, role, net mana output and curve distance, which are properties of the
card itself.

**Mana output is net of the activation cost.** Cascading Cataracts reads "{5},
{T}: Add five mana in any combination of colors" and nets nothing; reading the
output side alone ranked it the single best replacement for Mishra's Workshop
in the game, because five is bigger than three.

**Scryfall legality does not filter out non-cards.** Sticker sheets,
attractions, art series and Un-set products come back `commander: legal`, and
the Unfinity sticker "Happy Dead Squirrel" was ranked the best replacement for
a Mox on exactly that basis. `ScryfallCard.IsPlayableCard` screens on set type
and layout.

Two limits worth knowing, both found on the first real list:

- **The scorer has no notion of what a specific deck doubles or restricts.** An
  Omarthis list running Forsaken Monument ("whenever you tap a permanent for
  {C}, add an additional {C}") wants cards producing true `{C}` and not cards
  producing "one mana of any color" — the generic scorer cannot see that, and
  neither can it see that Chrome Mox produces nothing at all in a deck with no
  coloured cards to imprint.
- **"For each" is invisible to the regex.** Cloudpost's "{T}: Add {C} for each
  Locus on the battlefield" is read as 1.

So the ranking is a shortlist to judge, not an answer to paste.

### Combos are in the graph now, including the ones you almost have

`CommanderIngestor` calls Commander Spellbook's `find-my-combos` with the
commander's EDHREC card pool and writes the result into the commander's context
graph as `mtg:Combo` nodes — `usesCard` / `usesCardNamed`, `produces` a
`mtg:ComboFeature`, `hasMissingCardCount`, `missingCardNamed`.

Until now Spellbook's answer was consumed once to grade a bracket and thrown
away, so "which cards in this pool combo with each other" was a question the
graph could not answer at all — in a project about a combo deck. A combo is a
relationship between cards, which is the shape RDF exists for.

**The `almostIncluded` half is the valuable one.** `estimate-bracket` reports
only what a list already assembles; `find-my-combos` also reports what it is
missing cards for, and `missingCardNamed` turns "what single card unlocks the
most lines" into a GROUP BY. For Omarthis's pool that is 25 assembled combos
against 112 one card away.

Two things to keep straight:

- **Combos are commander-scoped, never global.** Which combos are reachable
  depends on the pool they were found in. Asserting them in the default graph
  would claim a card pair combos in every deck that happens to run both.
- **The ingested pool is EDHREC's, not your deck's.** For a commander with both
  a casual and a competitive shell, the graph's answer describes the popular
  build — it will report cards "missing" that a competitive list already runs.
  A deck-level answer needs `find-my-combos` called with that deck's cards.

`missingCardNamed` is stored rather than derived. Inferring which piece is
absent from the count alone means re-deriving the pool at query time, and the
graph does not hold the pool.

### Judgement is asked as a checkable question, not outsourced

The engine surfaces candidates well and judges them badly — on one real list it
offered a EUR 0.02 Divination for a EUR 4,311 Timetwister, and a colourless deck
was told to add Mox Amber, which produces nothing there. Those are not ranking
bugs; they need someone to read the card and the deck together.

`POST /api/decks/verify-candidates` poses that reading as a question whose
answer is verifiable: for each candidate it asks whether the card produces mana
**in this deck**, the earliest turn the deck could deploy it, which existing
role it merely duplicates, and which enablers the deck lacks — the four
questions behind the four errors above. Every card's oracle text is inline,
because the check is that the answer quotes from it and a quote can only be
verified against text both sides saw.

**No model is called.** The engine's job is to pose a verifiable question and
verify the answer; who answers — a browser tab, an API, a person — is
transport. Keeping it out means the pair costs nothing to run, and swapping in
an API later changes neither the schema nor the check.

**`evidenceFromOracleText` is what makes the rest usable.** A verdict must quote
the card's own text verbatim; `VerdictValidator` normalises typography, then
discards any verdict whose quote does not appear. Tested against the exact
failure it exists for: a claim that Mox Amber taps for "one mana of any color" —
plausible, well-formed, and absent from the card.

Three limits, all reported rather than hidden: a quote proves the evidence is
real, **not** that the conclusion drawn from it is right; verdicts about cards
nobody asked about come back in `NotAsked`; candidates the answer skipped come
back in `Unanswered`. Unparseable JSON yields zero verdicts, not an exception —
"nothing could be read" is a result the caller needs to see.

### The review feeds back into the ranking

`POST /api/decks/upgrade` takes `verdictsJson`. Without it the pilot reads the
shortlist and the review side by side and reconciles them by hand, which is the
step that made the verification feel like paperwork rather than a gate.

**Every verdict is re-checked here**, against the real oracle text, even when it
already passed `/verify-candidates/apply`. An evidence check that can be skipped
by posting to a different route is not a check. `DiscardedVerdicts` reports the
ones that failed, each with what was wrong — the most useful line in the
response, because it is a confident claim that rested on text the card does not
contain.

**Rejection and doubt cross slots; confirmation does not.** This asymmetry is
the ordering rule, and the first live run is what established it. A verdict
answers "does this card work in *this deck*", which for the negative directions
holds whichever cut the card was offered for — Fungal Reaches needs turns of
storage counters regardless. The positive direction does not: a `keep` says the
card is sound, not that it beats every other candidate for every slot. Promoting
on it put Breeding Pool (G/U) at the top of the Taiga (R/G) shortlist and Time
Reversal — not a land — above every land, because both had been confirmed for a
different slot.

So `reject` removes, `unsure` demotes, and `keep` only annotates. Demotion
cannot move a card into a slot the scorer never ranked it for; promotion can.

**A rejection is reported, never silent.** `RejectedOnReview` carries the card
and the quote that removed it. A shortlist that quietly shrinks between runs is
worse than one that never filtered. The review also runs **before** truncation
to `suggestionsPerCut`, so a rejected card cannot consume a slot and leave three
suggestions; when it empties a shortlist entirely, a note says which cuts have
no replacement and that the export is short by that many cards.

**The export must pick distinct cards.** The shortlists overlap by design —
they are ranked against the card leaving each slot out of one shared pool — so
taking `In[0]` from every swap put Konstrari Annex in twice, once for Gaea's
Cradle and once for Taiga, and Commander allows one of any nonbasic card. The
exported list was not a legal deck. `SwapSelection.PickDistinct` gives each slot
the best card nothing else has taken, in the order the swaps arrive, which is
most-expensive-cut first; a slot left with nothing yields no card rather than a
duplicate, and the list comes back short.

`VerdictJson.Parse` is shared by both entry points. It reads the first JSON
value with `Utf8JsonReader` rather than `JsonDocument.Parse`, which rejects
trailing content — a reply ending in a sentence after the array, the commonest
shape a chat reply has, was being read as unparseable and discarding every
verdict in it.

### Frontend tests, and the bug the refactor hid

Karma was configured with not one `.spec.ts`. There are now **48**, and writing
them was only possible because of the split above: the five extracted pieces
have declared inputs and outputs, where a 584-line component with nine
responsibilities had nothing to hold onto.

`bin/test` runs them (`npm --prefix frontend test`), setting `CHROME_BIN` since
Karma needs a browser to launch; a missing `node_modules` skips rather than
fails, because that is a missing dependency and not a failing test.

**The first run found a bug the refactor had introduced and the browser check
had missed.** Pulling the Discover results out nested the empty-state hint
*inside* the `*ngIf="picks().length"` wrapper, where it can never render — in
the original it was a sibling. The manual pass through the UI did not catch it
because it only exercised the case with results. Two assertions did: the hint
shows once a search finishes empty, and stays quiet while one is running.

Two things worth knowing about verifying this one:

- **The dev server served a stale bundle** through three rounds of checking. The
  host element gave it away — one `ng-reflect-ng-if` binding where the fixed
  template has two. Restarting `ng serve` is what reconciled the browser with
  the test, and the test was right the whole time.
- **A backtick inside an HTML comment terminates a `template:` literal.** The
  comment explaining the sibling/child fix broke the build until the backticks
  came out.

**One test crosses the language boundary, and only one needs to.**
`BracketLabelsMatchFrontendTests` reads `picker-options.ts` as text and compares
its bracket names to `BracketRules.Label`. A frontend test cannot catch that
drift — it would restate its own constant — and this is the exact bug the
refactor surfaced. Verified by renaming "Clash" back to "Upgraded" in the
TypeScript: the C# test fails and names the assertion.

What the rest cover: the decklist export (counts, sorting, the blank line before
the commander, blank names skipped), the preset filters against what each label
promises, the meta strip's source badge in all three states, the options grid's
grouping and `pick`, and the discover rows' confidence floor beside the raw rate.

### The Angular shell, split by what is presentation

`app.component.ts` was 584 lines and `app.component.html` 528 — both over rule
01's ceiling, and the frontend has **no tests at all** (Karma is configured and
there is not one `.spec.ts`), so the only safety net was the compiler and the
browser.

Now 490 and 374, via five extractions chosen by what is *presentation* rather
than by size:

| File | Lines | What it is |
|---|---:|---|
| `components/meta-strip.component.ts` | 100 | both tournament strips — read one object, render numbers |
| `components/deck-options.component.ts` | 103 | the bracket x strategy grid, owning its own grouping |
| `components/discover-results.component.ts` | 68 | the commander rows, reporting which was chosen |
| `presets.ts` | 81 | the preset queries, as factories over a runner |
| `decklist.ts` + `picker-options.ts` | 83 | pure text building and the fixed option lists |

**Caveats travel with the thing they qualify.** The note about `Score` comparing
strategies within a bracket but not across it moved into the grid component, and
the source badge explaining aggregate-versus-derived numbers into the meta
strip. Both are the kind of sentence that gets dropped when the markup moves
without it, and both change how the numbers should be read.

**One extraction was wrong and got reverted.** Collapsing the Discover feature
into a single component looked right from the `.ts` — the filters, the request
and the results are one feature — but the filters live in the sidebar and the
results in the main pane, so one component would have moved the results into the
sidebar. Only the results came out; the filters and state stayed in the shell.
A seam in the code is not automatically a seam in the layout.

**It also surfaced a drift.** The bracket picker still offered "Core",
"Upgraded", "Optimized" and "cEDH" while `BracketRules.Labels` had been renamed
to Battlecruiser, Clash, High-Power and Unlimited by the 14 Dec 2026 revision —
the dropdown and the API response disagreed about the same number. Corrected in
`picker-options.ts`, which names that array as the authority.

**Verified in the browser, because nothing else could.** Build deck (99 cards,
EUR 99.82, Bracket 2 Battlecruiser), the decklist panel (100 lines, sorted, the
blank line before the commander intact — the load-bearing detail in
`buildDecklistText`), Compare options (four strategies, 40 thumbnails, clicking
one loads its 99 cards), Discover (30 rows, and choosing one switches mode and
slug). Production bundle 304 kB.

### DeckRecommendationService, split seven ways

It was 1,173 lines — more than double rule 01's ceiling, and the file where
`build-deck` lives. It is now seven files, none over 350:

| Lines | File | Dependencies |
|---:|---|---|
| 231 | `DeckRecommendationService.cs` | recommendations, commander meta, explain |
| 336 | `DeckRecommendationService.Building.cs` | the build orchestration |
| 184 | `DeckRecommendationQueries.cs` | **none** — SPARQL text and row readers |
| 191 | `DeckScoring.cs` | **none** — win-rate blend, theme bonus, slot shift |
| 171 | `DeckPacking.cs` | **none** — quotas, refill, upgrade pass |
| 91 | `BasicLandSource.cs` | the repository |
| 89 | `BracketCapEnforcer.cs` | the bracket service |

**The split followed dependencies, not line counts.** Three of the five
extracted files touch neither the repository nor the bracket service — they were
string building and arithmetic over a pool already fetched, which is why they
came out as `internal static` classes with no constructor. The other two each
had exactly one reason to exist: `BasicLandSource` is the only part of deck
building with its own query (five fixed card names that may not have been
ingested), and `BracketCapEnforcer` the only part of the build loop that calls
Commander Spellbook — and every piece of builder state it needed was already a
parameter, so extracting it changed no signature.

**The static classes are consumed with `using static`,** so not one call site
changed. That is what made a 1,173-line move reviewable: the diff is almost
entirely lines leaving one file and arriving in another.

**The last 567 lines are one type across two files, not two types.**
`IDeckRecommendationService` declares both halves, and the building half reuses
the querying half's pool fetch and derived strategy. A separate class would have
needed three delegates passed into it to say the same thing — more indirection
for the same behaviour. A partial split is honest about that: it buys
reviewability, not decomposition.

**Verified by output, not only by tests.** 546 tests pass, but a refactor of
this size needs more than that, so the same request was run before and after:
Xyris at EUR 300, `maxBracket=3`, `themes=wheel` returns 99 cards, EUR 299.74,
Bracket 2, theme 30 of 32, and the same ten wheels. Identical.

### Controller tests go through the pipe, and found a 406

The nine controllers had no tests. They are thin — validate, delegate — so the
part worth testing is not their bodies but everything around them: that a URL
routes, that a query string binds to the parameter it claims to, that a bad
request comes back 400 rather than 500, that an export is `text/plain`, and that
an enum serialises by name. None of that is reachable from a unit test holding a
controller instance, because none of it is in the controller. Rule 04's "test
the rule and the transition, not the plumbing", read from the other side: a
controller *is* plumbing, so the only honest test of one goes through the pipe.

`ApiFactory` boots the real app in-process (`WebApplicationFactory<Program>`,
which `Program.cs` already supported) in about 300 ms, with three
substitutions: the graph goes in-memory, `IBracketService` becomes the offline
`LocalBracketService`, and every `IHostedService` is removed so a test run does
not begin by downloading Scryfall.

**The first run found a real defect.** Two endpoints carried
`[Produces("text/plain")]` and returned `BadRequest(new { error = … })`. The
attribute constrains content negotiation, which then refuses the JSON object —
so a caller sending an empty `deckList` got **406 Not Acceptable with no body**
instead of 400 saying what was wrong. The guard ran, produced the right result,
and the framework discarded it. `CommandersController` was unaffected because
its messages are plain strings, which `StringOutputFormatter` can write as
text/plain — the same bug hid behind that difference. Fixed by dropping the
negotiation constraint and keeping the documentation as
`[ProducesResponseType]`; the success path sets its own content type on the
`ContentResult`, so the attribute bought nothing but the bug. Verified by
putting it back: two tests fail, both naming the endpoint.

**Two guards are unreachable over HTTP, and are named rather than covered.**
`IngestController` rejects a slug containing `/` or an empty slug — but a
literal slash changes the route, an encoded one arrives still encoded, and an
empty segment does not match `{slug}` at all. A space, by contrast, arrives
decoded, which is why that half of the same guard does fire. The branches stay
as defence for non-HTTP callers.

**The ingest endpoint is tested only on its refusals.** Past the guard it calls
EDHREC and Scryfall for real, and `IngestionOrchestrator` is a concrete class
with no interface to substitute, so asserting the accepted side would be
intermittence contracted. Testing the guard is the controller's part anyway.

### Integration tests: a real Fuseki, in a container

`tests/MtgDeckEngine.IntegrationTests` runs against Jena in Docker via
Testcontainers, building the image from the repository's own `docker/fuseki`.
Testing against a published image would test a different store than production
runs, and every bug in here is a Jena behaviour rather than a SPARQL one.

It exists because the unit suite **cannot fail for these reasons**. dotNetRDF's
in-memory engine stores the lexical form it was handed and matches it, so the
decimal bug passes there whichever way the code is written; and
`SavedDeckServiceTests` says so in its own comment — its cross-multiplication
regression "passed against the broken form too, so catching it needs a
Fuseki-backed integration test".

Three things it covers, each a bug that actually happened:

- **`xsd:decimal` canonicalisation** — see the section above, whose description
  these tests corrected.
- **The 20 MB form limit** — one test writes a graph measured to exceed it and
  asserts every triple lands; a second asserts the *same payload as one request*
  is refused. Without the pair, the first would keep passing if the chunk size
  were raised past the limit, and it would be asserting that writing works
  rather than that splitting is what makes it work.
- **Deleting a 99-card saved deck** leaves nothing behind, including its
  verdicts, which point at the deck rather than hanging off it.

**Tests isolate by unique subject URI, not by clearing the store.** Twelve
`DROP ALL`s against one TDB2 dataset produced failures that did not reproduce
when the same test ran alone, and chasing that is not what these tests are for.
`FusekiFixture.NewSubject()` cannot be interfered with and lets the suite run in
any order.

**A fixture that cannot start reports `BLOCKED`, not `PASS`.** It records why
and every test calls `Skip.If`, so the run comes back skipped rather than green —
a vacuous pass is exactly the failure rule 03 exists to prevent. Verified by
forcing the fixture to fail (33 skipped, 0 passed); a machine with no Docker at
all was not reproducible here, since Testcontainers resolves through the Docker
context and falls back to the default socket, so `DOCKER_HOST` and
`DOCKER_CONTEXT` overrides both still found it.

### Mutation testing, and the two bugs it found

Rule 02 wants mutation measured **with** the tests rather than in a separate
ritual, so the gate is part of the suite:

```bash
bin/test                 # tests + mutation gate, with a PASS/FAIL/BLOCKED verdict
bin/test --fast          # tests only, for the inner loop (~4s against ~2min)
bin/test --mutation-only
bin/test --coverage      # the other axis of rule 02
```

**`bin/test` rather than a target on `dotnet test`, and that is a measured
decision, not a preference.** An `AfterTargets="VSTest"` hook in
`MtgDeckEngine.UnitTests.csproj` was the first attempt and it **deadlocks**:
Stryker builds and runs the very test project it is measuring, so firing it from
inside that project's own test run goes nowhere. The nested run produced no
output at all and sat for eleven minutes against the 1m13s the same gate takes
standalone.

A missing tool prints `VERDICT: BLOCKED` with the install command and exits
non-zero — never a silent `PASS` (rule 03). Note `bin/` had to be un-ignored:
the repo's first `.gitignore` line was the stock `bin/`, which had been quietly
keeping `bin/explain` and `bin/sparql` out of the repository while this file
documented them.

It runs from `src/MtgDeckEngine.Core/` against the committed
`stryker-config.json`, which breaks below 80%. Reports land in `StrykerOutput/`
and are gitignored — the config is the reproducible part, the report is a
measurement.

The config's `mutate` list is a **ratchet, not the module**: rule 02 gates the
module a change touched and books untouched area as debt, so a file joins the
list once it clears the bar and never leaves. Ten files are on it, at **86.64%**
(470 mutants, exit 0). The whole module is **61.30%** — that gap is the debt,
and it is specific:

| Score | File | Note |
|---:|---|---|
| 24.6% | `Brackets/GameChangers.cs` | 52 survivors; mostly the category table |
| 30.4% | `Brackets/BracketEvaluator.cs` | |
| 47.1% | `Models/DeckBuildQuotas.cs` | |
| 48.1% | `Brackets/DeckTheme.cs` | |
| 0% | `Models/PrimerDocument.cs` | 31 mutants, no coverage at all |

**`UpgradeScorer` was the sharpest item and is now 98.57%**, up from 12.7%. What
was wrong with its tests is worth keeping, because the shape recurs: every case
compared two *different* cards, and a comparison between two cards cannot pin a
term, because flipping any `score +=` to `score -=` moves both sides and the
inequality survives. `UpgradeScorerTermTests` holds everything constant and
varies one input, asserting the direction each term is documented to push.

**`CardFunction` went 54.3% to 82.7%** by the same move in a different shape:
the label test used `HasFlag`, which stays true when a mutant *adds* a label. A
regex reduced to the empty string matches everything, so the highest-yield case
in the file is a card with no text at all asserting the exact set is `None` —
one assertion over about thirty mutants. Beyond that, each label is an
alternation (Stax has seven branches) and a wording per branch is what makes
deleting a branch observable; `CardFunctionWordingTests` is that list, and
doubles as the record of which wordings the classifier recognises.

Three things it taught about the classifier itself:

- `RegexOptions.Singleline` on the wheel and recursion patterns buys nothing on
  any card in the index. It is asserted with a synthetic multi-line clause,
  because otherwise the option is invisible and removing it breaks nothing.
- The cost-reduction and wheel patterns each have a branch reachable only by a
  wording that *omits* a word the other branch needs — "Artifacts you cast cost
  {1} less" never says "spell", Windfall never says "each player … draws".
- Three branches of `ConditionalTapPattern` are genuinely unreachable, because
  the check reads only the sentence holding "enters tapped" and no printed card
  puts those phrases there. Named as an exemption rather than reached by an
  invented card, which would have asserted against the sentence rule.

**About 14 survivors per classifier are structurally unkillable**: `f |= Label`
mutated to `f ^= Label` is identical when each flag is set at most once, which
is exactly how `Classify` is written. The achievable ceiling there is ~94%, not
100%.

Two details from doing it:

- **Magnitudes are asserted as orderings, never as numbers.** `OutputWeight *
  ratio` mutated to `OutputWeight / ratio` is caught by "a full output match
  beats a partial one", and `Math.Min(gap / 6, 1)` mutated to `Math.Max` by "a
  gap of 2 is penalised less than a gap of 6, and 6 the same as 12". A test
  repeating the weight would only check that two copies of a constant agree.
- **`EntersTapped` is itself a function label**, so the obvious test for the
  tapped penalty was confounded: adding the flag drops function similarity from
  1.0 to 0.5, which costs more than the 1.0 penalty, so the penalty could be
  *added* instead of subtracted and "untapped beats tapped" still held. The
  working test gives both candidates one extra label and varies only which.

Reproduce the whole-module number with:

```bash
cd src/MtgDeckEngine.Core && dotnet-stryker \
  --mutate 'Models/**/*.cs' --mutate 'Brackets/**/*.cs' --mutate 'MtgVocab.cs' --break-at 0
```

The first run over this session's four files scored **70.95%**, which is a
`FAIL`, not a `BLOCKED`: the tool existed, it ran, and the number was under the
bar. Chasing the survivors found two real defects that 381 passing tests did
not, and took those files to 91.24%.

**An inert setting.** `VerdictJson` set `AllowTrailingCommas` and
`CommentHandling.Skip` on `JsonReaderOptions`, and flipping either to its
default changed no behaviour — the signature of a setting that does nothing.
`JsonDocument.TryParseValue` honoured them and accepted the payload, then
`JsonElement.Deserialize` **re-read the element under the serializer's own
options** and threw on the same trailing comma. Two option sets run in sequence
and the stricter one decides; they now derive from each other so they cannot
drift.

**Unobservable code.** Every mutant inside the code-fence strip survived.
Removing the function entirely broke no test, because the scan for the first
`[` or `{` plus trailing-content tolerance already handled the inputs it was
written for. It was not dead, though — it mattered for exactly one case, prose
containing a bracket *before* a fenced block. Replacing it with a bounded
multi-start scan (`MaxStarts`) covers that case with or without a fence, is
observable at every branch, and is shorter.

Two things worth knowing about reading a survivor list:

- **A survivor is not always a gap.** `Normalize` collapses whitespace for
  comparison, and both the quote and the oracle text go through it — so a
  consistently wrong transformation still matches itself, and most mutants there
  are *equivalent* rather than uncaught. What killed them was a case where the
  transformation must **not** be destructive: a quote missing a space the card
  has ("Addone mana") is a paraphrase, and stripping whitespace would launder it
  into a citation.
- **Exempt, and name it.** The ~6 remaining survivors mutate human-readable
  message text to `""`. Pinning exact wording makes the suite brittle against
  rewording that changes nothing; the tests assert on substrings where the
  wording carries meaning (each standing's lead, "needs X", "produces no usable
  mana in this deck"). Rule 02: an exemption counts only when it is named.

### A review sticks to the deck

A verdict used to live exactly as long as one HTTP call. Answering twelve
questions about a list and then asking for a fresh plan reinstated every card
the review had removed, because the second request carried no verdicts — which
is how a gate becomes a chore, and a chore gets skipped.

`POST /api/decks/verify-candidates/apply` takes `savedDeckId` and stores the
**accepted** verdicts on that deck; `POST /api/decks/upgrade` takes the same id
and loads them. Only accepted ones are written: persisting a verdict that failed
the evidence check would launder it, since the next load carries no record that
its quote was never in the card. Stored verdicts are **re-checked on every
load** rather than trusted from when they were written — an errata can
invalidate a quote that was accurate at the time. A verdict sent inline beats a
stored one about the same card, being the newer reading.

**Verdicts are deck-scoped, never global** — the same rule as combos, for the
same reason. Mox Amber taps for mana among legendary creatures you control: dead
in the colourless Omarthis list, live in Xyris with six legendary creatures. The
same card, the same quote, opposite answers. A verdict asserted about the card
itself would claim one of them everywhere.

**Triples, not a JSON blob on the deck.** A blob round-trips fine and answers
nothing. "Which cards has any of my decks rejected, and for what" is a GROUP BY
over `mtg:CardVerdict` nodes — and the first thing one real run raised was *why*
six separate candidate lands all turned out to enter tapped. That is a query.

**The review and the list have different lifetimes**, which is why a verdict
node points *at* its deck (`mtg:inDeck`) instead of hanging off it. The deck's
overwrite path deletes everything reachable from the deck node, and
`build-and-save` rewrites the same id on every build — so a cascade there would
wipe the review on the next build. `DeleteAsync` cascades explicitly, because a
verdict naming a deck that no longer exists is unreachable.

One verdict per deck per card: a second reading of the same card replaces the
first. Twenty verdicts about nineteen cards store nineteen nodes.

### The primer is data, not decoration

`POST /api/decks/primer` turns a decklist plus a written primer into something
navigable: the card list, the combos, and the plan, cross-linked. The frontend's
**Primer** tab renders it — clicking a card dims every combo and every primer
line that does not use it, and clicking a combo does the same to the cards. The
card-to-combo edges are resolved server side so the client never redoes the name
matching.

Generic by construction: a deck with no primer still gets its cards and every
combo Commander Spellbook finds. Nothing in the pipeline knows about any
particular deck.

**Exact name matching does not survive a real primer.** The one this was built
against writes `Grimm Monolith`, `Ashnod's Alter`, `Alter of Dimentia` and
`Staff of Completion` for four cards the deck plays, names a card by a fragment
(`Wurmcoil`), names two with a slash (`Manifold/Voltaic Key`), and refers to a
pair by what they share (`Any Karn`). `PrimerCardLinker` scans token n-grams
longest-first with a bounded edit distance and token-prefix hits; all four
typos, the fragment, the slash pair and the shared name are covered by tests.

**Two sources of combo, both kept.** Spellbook knows pairs that go infinite and
finds ones the author never noticed; the author knows lines that need judgement
to state — "Metalworker producing at least 3 + Voltaic Construct" is a plan, not
a card pair. A Spellbook pair a primer line already covers is dropped, compared
on the piece set so order does not matter.

**A primer goes stale silently, so the view says so.** When the list loses a
card the primer still names, the combo line reads exactly as it always did —
`Grimm Monolith + Forsaken Monument + Rings of Brighthearth` renders as a
two-card combo and looks like it works. `MissingPieces` marks the line and
`PrimerOrphans` marks the deck.

**The orphan scan needs a tight scope or it is noise.** Scanning all prose
against the whole 39k-card index reported 120 orphans including `Library`,
`Copy`, `Sacrifice`, `Manifest`, `X` and `Artifacts` — ordinary English words
that are also card names. Narrowed to phrases of two or more capitalised tokens,
matched against cards inside the commander's colour identity, it reports exactly
the two real ones. The identity filter is what drops the primer's own list of
threats to fear (Cyclonic Rift, Blood Moon, Dockside Extortionist), which were
never meant to be in the deck.

**The primer doubles as a protection list** for `POST /api/decks/upgrade` with
`generalUpgrades`: a card the primer names is doing a job its author chose it
for, and no general upgrade will touch it.

### The Primer tab is the phone view

The **Primer** tab is built for a phone at a table, and two things follow from
that. Cards / Combos / Plan are **tabs, not panels**: a hundred-card list and a
combo list in one scroll means reaching the combos costs a hundred rows of
thumb. And the deck arrives **by id in the URL** (`/?deck={id}`) — a phone is
for reading a deck saved at a desk, not for pasting a decklist with a thumb.

Selection is one signal shared across the panes, so tapping a card in Cards and
switching to Combos shows that card's combos lit. A banner names what is
filtered and clears it.

`POST /api/decks/primer/save` stores the list with its primer on the saved deck
(`mtg:hasPrimer`). The primer lives **with** the deck deliberately: it describes
that list and goes stale the moment the list changes, so storing it anywhere
else guarantees the two drift apart unnoticed.

**Moxfield has no write API** — no portal, no documented endpoints, and the
undocumented `api2.moxfield.com` needs the user's own session and breaks without
notice (reading one public deck already returns a Cloudflare 403 from a script).
So the integration is a clipboard: the Cards pane copies the list in the plain
"N Card Name" form its paste-import expects.

### General upgrades are tournament frequency, not a fit score

The first attempt ranked the deck's own cards by how much their function labels
overlapped the union of every label in the deck, and offered the worst for
replacement. That is unsound rather than mistuned — similarity to a union
punishes specialisation, so the deck's sweeper and its one big threat scored
zero and were offered first. It recommended cutting `Sol Ring`.

It now ranks cards the deck does **not** run by how many ingested tournament
decks play them, which is a real signal the graph already holds. State its
limits with it: it is popularity across the whole format, so it favours
generically strong cards over archetype fit, and it says nothing about what the
card would replace. For a colourless deck it offers fetchlands, which need basic
lands the deck does not play. It is a shortlist to judge, never a swap.

### Commander slugs must match EDHREC exactly

`MtgVocab.Slugify` keys three separate things: EDHREC's page URL, the Scryfall
bulk cache's slug index, and every `mtg:commander/{slug}` URI in the graph. If
it disagrees with EDHREC by one character, the commander's data lands under one
slug and its identity node under another, and they never join.

The rules that a naive character map gets wrong: double-faced cards slug on the
**front face only** (`Kefka, Court Mage // Kefka, Ruler of Ruin` →
`kefka-court-mage`), apostrophes are **dropped** rather than turned into
separators (`Clachan's Heart` → `clachans-heart`), and diacritics are folded.
The original version passed unknown characters straight through, which put
`//`, `&` and `û` into 47 commander URIs.

**The EDHREC ingestion path must assert `mtg:commander/{slug}` itself.**
`ScryfallToRdfMapper.AssertCard` types the *card* node as a Commander, which is
a different subject. Every commander-facing query keys on the slug node, so a
commander ingested by name was invisible in the commander list until that node
existed.

### Themes, and why there are no archetypes

Clustering a commander's tournament decks does **not** produce clean
archetypes. For Kefka (241 decks) the within-cluster Jaccard similarity is
0.52–0.59 against 0.58 between any two of its decks — the clusters are no
tighter than the population. Its decks are a spectrum, not three families, and
naming groups off that would invent sharpness the data lacks. One grouping did
read as something (Rain of Filth / Ad Nauseam / Culling the Weak, a fast-mana
shell) but the others did not.

So instead of inferring archetypes, you name one: `?themes=wheel,lifedrain`
favours cards whose oracle text matches. Nine themes — wheel, lifedrain,
tokens, storm, stax, blink, sacrifice, counters, graveyard.

It is a **preference on ranking, not a filter**. A theme the pool cannot serve
yields a normal deck rather than a broken one.

A theme has to move quota slots, not just reorder cards. The upgrade pass only
swaps a card for another **in the same role**, and the quotas fix how many slots
each role gets — so a scoring bonus alone decides which card fills a draw slot
but never creates another one. Asking for wheels against a 10-draw profile got
exactly ten wheels whether you asked or not. `ApplyThemeToQuotas` therefore
shifts up to 14 slots toward the roles the theme's cards occupy, paid for by
roles it does not touch, never by lands.

The response reports `themeMatchCount` **and** `themeCandidateCount`, because
the first is meaningless alone. Kefka at EUR 600 gets 7 of 10 available on-theme
cards — the theme working against a pool with almost no wheels. Xyris, an actual
wheel commander, gets 24 of 28. Same feature, and only the pair of numbers tells
you which situation you are in.

### EDHREC categories are card types, not roles

EDHREC's commander page sections are `Instants`, `Sorceries`, `Creatures`,
`Mana Artifacts`, `Utility Lands`, `Top Cards`, `High Synergy Cards` — there is
**no** `Ramp`, `Card Draw` or `Removal`. Any code matching those words against
`inCategory` matches nothing.

That is exactly what the quota buckets did, so the ramp, draw and removal
targets in every strategy profile were dead: each nonland non-creature fell
into `Other`, and the profiles differed only in lands and creatures.

Roles now come from `CardRoleClassifier`, over the type line and oracle text
(present for ~91% of cards). Keyword regexes, not a rules engine — good enough
to make quotas bind and to describe a deck's shape, not something to quote as
fact about one card.

Two wordings worth knowing, both found by checking real decks against it:

- **Wheels are draw.** `Wheel of Fortune`, `Windfall` and `Echo of Eons` never
  say "draw a card"; they say "each player discards their hand, then draws
  seven". For an archetype built on them — Xyris — calling them `Other`
  misdescribes the entire deck.
- **Ramp is not always a tap ability.** `Phyrexian Altar` sacrifices a creature
  for mana, so the pattern matches `": add"` rather than `"{t}: add"`.

### Deck options are a bracket x strategy grid

`GET /api/commanders/{slug}/build-deck/options?totalBudgetEur=600` returns one
deck per bracket (2, 3, 4) per strategy (balanced, interactive, creatures,
ramp) — twelve builds — so the trade-offs sit side by side rather than
collapsed into a single answer.

Two things make it affordable: the **card pool is fetched once** and shared by
every build (the query is identical across the grid, and re-running it a dozen
times would dominate the cost), and the builds run **concurrently**, since each
needs at least one Commander Spellbook call. A full grid lands in ~7s.

Options that produce the *same* list are collapsed to the lowest bracket that
yields it — a cap that never binds is not a distinct option, and the lower
bracket is its honest label.

`Score` is the mean card score over **nonland** cards. The manabase is ~37 of
the 99 and scores near zero for every strategy, so including it pulls all the
options toward the same number and hides what the grid exists to show. Scores
are comparable *within* a bracket; across brackets they are not, since a higher
bracket may use cards a lower one is forbidden.

Strategies come in two kinds. The four generic profiles (balanced, interactive,
creatures, ramp) are heuristics. `Tournament winners` is derived per commander:
the average role mix of the decks that made their event's top cut. It only
appears when at least `MinWinningDecks` such decks exist — averaging two of them
describes those two decks, not the archetype.

The derived profile is often nothing like the heuristics. For Xyris it is 27
lands, 20 ramp, 12 creatures against the balanced 37 / 10 / 20 — a low-land,
fast-mana shape no generic template would suggest.

Note that it usually scores *lowest* in the grid, which is a limitation of the
score rather than of the profile: `Score` is the mean per-card score, and a
build reserving 20 slots for cheap mana rocks fills them with individually
low-scoring cards. It measures card strength, not deck coherence.

### The bracket is derived here, not taken from Spellbook

Commander Spellbook returns a `bracketTag` on its own severity ladder —
`Ruthless`, `Spicy`, `Powerful`… — which is **not** WotC's bracket scale.
`Ruthless` fires on more than 3 Game Changers OR mass land denial OR a fast
combo, and WotC puts all three at Bracket 4. Passing their tag through reported
a 4-Game-Changer Xyris deck with no combos at all as cEDH.

So Spellbook is used for what it uniquely knows — which cards are Game
Changers, which pairs combo and how fast, what is banned — and `BracketRules`
applies WotC's published rules to those signals.

**A decklist establishes brackets 2 to 5** — rules as revised 14 Dec 2026.

- **5 became derivable.** It used not to be: brackets 4 and 5 had *identical*
  card-list rules, so nothing in a list could tell them apart. Bracket 4 now
  has limits of its own — at most 6 Game Changers, at most 3 of them Permanent
  Fast Mana, and **no mass land denial** — and the only thing above Bracket 4
  is 5. Mass land denial therefore forces 5, where it used to force 4.
- **1 is still not derivable.** Exhibition and Battlecruiser forbid the same
  cards and differ by theme, so 2 is the floor.
- **0 means illegal**, not a bracket — the list contains banned cards.
- The derived level is a **floor, not a ceiling**: several rules are written as
  intent ("no intent to take multiple extra turns"), and each bracket carries an
  expectation of game length that no list can show. `BracketRules.FloorNote`
  says so on every verdict.

**The brackets were renamed.** 2 Core → **Battlecruiser**, 3 Upgraded →
**Clash**, 4 Optimized → **High-Power**, 5 cEDH → **Unlimited**. 1 is still
Exhibition.

**Combo speed no longer grades anything.** Bracket 3 used to permit combos that
only assembled late, so `speed >= 4` forced 4. The revision removed the "before
turn six" wording: Bracket 3 permits **no two-card combo at any speed**, so any
such combo forces 4. Speed is still reported, because it is what the pilot needs
to know; it just no longer moves a number.

**Game Changers now carry a category**, and one of the five is load-bearing.
Bracket 3 allows three Game Changers but **no Permanent Fast Mana one**, and
Bracket 4 allows three of its six — so counting Game Changers without knowing
which are fast mana cannot evaluate either rule. Membership still comes from
Scryfall's `game_changer` flag, which tracks WotC's revisions on its own
(verified 2026-12-19: `is:gamechanger` returns exactly the 59 names the
announcement lists). Only the category is mirrored locally, in
`Core/Brackets/GameChangers.cs` — the predecessor of that file mirrored the
*whole* list and had silently drifted by ten additions and four removals,
including Mox Opal and Mana Drain.

### Building *towards* a bracket, not merely under it

`maxBracket` was a ceiling and nothing more, so a build never climbed to meet
it. Measured across four commanders from EUR 300 to EUR 2000:

| | EUR 300 | EUR 500 | EUR 800 | EUR 2000 |
|---|---|---|---|---|
| Teval | B3, 2 gc | B3, 3 gc | B3, 3 gc | B3, 3 gc |
| Neriv | B2, 0 gc | B2, 0 gc | B2, 0 gc | B2, 0 gc |
| The Ur-Sphinx | B3, 0 gc | B3, 1 gc | B3, 1 gc | B3, 1 gc |
| Helga | B3, 2 gc | B3, 2 gc | B4, 6 gc | B4, 6 gc |

Three of four never moved. **Budget was never the binding constraint** — the
Ur-Sphinx had eleven Game Changers in its pool, Smothering Tithe at 29.9%
inclusion among them, and took one at every budget. The scorer was: it ranks on
function overlap, mana output and curve distance, so Rhystic Study competes as
generic draw against five EUR 1 cantrips that look equivalent by everything it
measures.

`BracketTargeting` applies the bracket signal directly instead of folding it
into the score, where it would distort every other build. It fills Game Changers
to the constraint's own maximum — three for Bracket 3, six for Bracket 4 with at
most three Permanent Fast Mana — swapping out the lowest-scoring card **in the
same role**, so the quotas still describe the deck. Ordered by inclusion, which
is the only signal saying a Game Changer is wanted in *this* commander's decks.

It runs **only when `maxBracket` is given**: passing a bracket is the statement
of intent, and a caller that passes none gets exactly what it got before
(verified — Xyris at EUR 300 with `themes=wheel` still returns 99 cards,
Bracket 2, theme 30 of 32).

Two things about the order, both found by measuring rather than reasoning:

- **It must run before the upgrade pass, not after.** After it there is nothing
  left to spend: a Neriv build closes at EUR 298.10 of 300, so even a EUR 3.79
  Game Changer is refused.
- **Its picks must be protected from that pass.** The first working version
  added ten and the deck came back with none — `UpgradeWithinBudget` ranks by
  score, cannot see what a Game Changer is, and traded every one away.
  `protectedOracleIds` is why that no longer happens, and a test pair asserts
  both halves so the guard cannot be mistaken for defensive.

Result at the same EUR 300 the table above used: all four reach Bracket 4, with
6, 6, 6 and 5 Game Changers.

### `maxBracket` is enforced in two passes

Card-level triggers — Game Changers, mass land denial, extra turns — are
readable from card flags, so the builder constrains those while building.

**Two-card infinite combos are not.** They are a property of card *pairs*, only
Commander Spellbook knows them, and they are a hard Bracket-4/5 trigger. A build
could therefore honour the Game Changer cap perfectly and still come back cEDH,
which is exactly what happened to Kefka (whose commander combos with Psychosis
Crawler).

So the cap is enforced afterwards instead: evaluate, and if the bracket
overshoots, cut cards until every reported combo is broken, refill to 99 and
re-evaluate. Up to 3 rounds, converging in 1 in practice.

Which cards to cut is a **minimum hitting set** over the combos
(`ComboBreaker`), not one cut per combo. Combos share pieces — Kefka's three
run `Dualcaster Mage + Blur` and `Dualcaster Mage + Ghostly Flicker`, so one
cut covers both. Cutting per combo removes 3 cards there; the minimum cover
removes 2. Every avoided cut is a card the budget paid for and the scorer
wanted. Ties between equally small covers go to the one losing least score.

The search is exhaustive by size, which is exact and trivially fast at this
scale (a handful of participants). Past 22 distinct participants it falls back
to greedy set cover so a pathological list cannot hang a request.

Two details that make it terminate:
- Cut cards go on a ban list. Without it the upgrade pass immediately re-picks
  the combo piece, since that is the card it rates highest.
- A combo running through the commander cannot be broken — the commander is not
  one of the 99. The loop detects that it removed nothing and reports the real
  bracket rather than spinning.

Caps of 4 and 5 permit combos, so no repair runs and no extra call is made.

### Tournament decks carry their commander (and their rollups)

TopDeck.gg wraps EDH lists in `~~Commanders~~` / `~~Mainboard~~` sections. The
parser used to skip the header and treat the commander as an ordinary card, so
27k tournament decks had no `mtg:hasCommander` — only the single EDHREC-ingested
commander did. Fixing that took the graph from 1 commander with tournament decks
to **733**, which is also what makes the budget builder usable beyond Xyris.

Partner and background pairs put two cards in the command zone, so `hasCommander`
is asserted per card and consumers must group by the *pair*, not the card — a
third of EDH decks are pairs, and crediting the pair's record to each half
separately ranks partner halves above real single commanders.

Ingestion also precomputes `hasTotalPriceEur`, `hasGameChangerCount` and
`hasPricedCardCount` per deck. Deriving those at query time would mean summing
~100 card prices per deck across tens of thousands of decks on every request.

### Canonical xsd:decimal is mandatory (cost us a silent data-corruption bug)

Always build decimal literals with `RdfLiterals.Decimal(value)`, never
`value.ToString()`.

Jena **canonicalises the stored value**: insert `"60"` and `SELECT` hands back
`"60.0"`. Once it has done that, a delete whose object is a **variable** no
longer matches the triple — which is the form delete-before-insert uses
(`MutableProperties` emits `DELETE { ?s ?p ?o }`). The delete reports success,
removes nothing, and the next `INSERT` adds a second price instead of replacing
the first.

Measured against Jena 5.1.0 by `DecimalLiteralTests`:

| inserted | stored | `DELETE DATA` | `DELETE WHERE {s p "lit"}` | `DELETE WHERE {s p ?x}` |
|---|---|---|---|---|
| `"60"` | `60.0` | removes | removes | **leaves it** |
| `"1.50"` | `1.5` | removes | removes | **leaves it** |
| `"0"` | `0.0` | removes | removes | **leaves it** |
| `"0.45"` | `0.45` | removes | removes | removes |
| `"60.0"` | `60.0` | removes | removes | removes |

**An earlier version of this section was wrong** and the integration tests are
what corrected it. It said every delete form failed, "`DELETE ... WHERE`,
`DELETE WHERE`, and even `DELETE DATA`". Only the variable-object form does, and
only when the input was not already canonical. The conclusion survives — the
helper is mandatory — but the reason is narrower, and a wrong reason sends the
next person looking in the wrong place.

Canonical form needs a decimal point with at least one digit after it and no
trailing zeros beyond that. C# produces non-canonical output routinely:

| C# value | `ToString()` | Canonical | Deletable by pattern |
|---|---|---|---|
| `60m` (JSON round-trip) | `"60"` | `"60.0"` | no |
| `1.50m` (price feed) | `"1.50"` | `"1.5"` | no |
| `0m` | `"0"` | `"0.0"` | no |
| `0.45m` | `"0.45"` | `"0.45"` | yes |

Because delete-before-insert silently no-ops on these, every re-ingest added a
second price triple: 8,601 of 15,561 priced cards had accumulated duplicates,
and `MIN(?price)` was quoting whichever was lowest. There is no repair query —
affected data has to be dropped and re-ingested.

### Fuseki request-size limit (bit us once)

Fuseki posts SPARQL Update as an HTTP form, and Jetty rejects bodies over
**20 MB** with `form too large` — which reaches the client as a bare HTTP 500
with no hint of the cause. `FusekiGraphRepository.WriteAsync` therefore splits
every write into ≤8 MB requests by serialised size. Callers must not try to
batch around this themselves: `TopDeckIngestor` used to flush every 25
tournaments, but a single large EDH event is tens of thousands of triples, so
the batch was measured in the wrong unit and silently failed the entire
TopDeck ingest.

### dotNetRDF snippet — querying via SparqlQueryClient

```csharp
var client = new SparqlQueryClient(
    new HttpClient(),
    new Uri("http://localhost:3030/mtg/sparql"));

var results = await client.QueryWithResultSetAsync(sparqlQuery, ct);
foreach (SparqlResult row in results)
{
    var cardName = (row["cardName"] as ILiteralNode)?.Value;
    var price    = decimal.Parse((row["priceEur"] as ILiteralNode)?.Value ?? "0");
}
```

### CDC Alternative — Outbox + Debezium (Phase 2+)

The polling `BackgroundService` relay is fine for MVP. When volume grows or event
replay is needed, replace it with CDC (Change Data Capture) via Debezium:

**How it works:** Debezium reads PostgreSQL's WAL (Write-Ahead Log) — every INSERT
into `outbox_messages` becomes a Kafka event within ~100ms. No polling, no
`Published` column, and Kafka retains the log for replay.

**PostgreSQL WAL setup:**
```sql
ALTER SYSTEM SET wal_level = 'logical';  -- requires restart
-- Outbox table — no Published column needed
CREATE TABLE outbox_messages (
    id           UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    event_type   TEXT NOT NULL,   -- used for Kafka topic routing
    aggregate_id TEXT NOT NULL,
    payload      JSONB NOT NULL,
    created_at   TIMESTAMPTZ DEFAULT NOW()
);
```

**Debezium connector config** (POST to `http://localhost:8083/connectors`):
```json
{
  "name": "mtg-outbox-connector",
  "config": {
    "connector.class": "io.debezium.connector.postgresql.PostgresConnector",
    "database.hostname": "postgres",
    "database.port": "5432",
    "database.user": "mtguser",
    "database.password": "secret",
    "database.dbname": "mtgengine",
    "plugin.name": "pgoutput",
    "table.include.list": "public.outbox_messages",
    "transforms": "outbox",
    "transforms.outbox.type": "io.debezium.transforms.outbox.EventRouter",
    "transforms.outbox.table.field.event.id":      "id",
    "transforms.outbox.table.field.event.type":    "event_type",
    "transforms.outbox.table.field.event.payload": "payload",
    "transforms.outbox.route.by.field":            "event_type",
    "transforms.outbox.route.topic.replacement":   "mtg.${routedByValue}"
  }
}
```

The `EventRouter` SMT routes each outbox row to a Kafka topic named after
`event_type` — a `CardIngested` row goes to `mtg.CardIngested` automatically.

**C# Kafka consumer** (`dotnet add package Confluent.Kafka`):
```csharp
public class CardIngestedConsumer : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var config = new ConsumerConfig
        {
            BootstrapServers = "localhost:9092",
            GroupId          = "mtg-graph-writer",
            AutoOffsetReset  = AutoOffsetReset.Earliest,
            EnableAutoCommit = false  // manual commit for idempotency control
        };
        using var consumer = new ConsumerBuilder<string, string>(config).Build();
        consumer.Subscribe("mtg.CardIngested");
        while (!ct.IsCancellationRequested)
        {
            var result  = consumer.Consume(ct);
            var eventId = result.Message.Key; // Debezium uses outbox.id as Kafka key
            // Idempotency: Redis SET NX (set-if-not-exists), TTL 24h
            var isNew = await _redis.StringSetAsync(
                $"processed:{eventId}", "1",
                TimeSpan.FromHours(24), When.NotExists);
            if (isNew)
            {
                var evt = JsonSerializer.Deserialize<CardIngestedEvent>(result.Message.Value);
                await _graph.UpsertCardTriplesAsync(evt!, ct);
            }
            consumer.Commit(result); // manual commit after processing
        }
    }
}
```

**Polling relay vs CDC comparison:**

| | Polling relay (Phase 1) | CDC / Debezium (Phase 2+) |
|---|---|---|
| Latency | 1–10s | <100ms |
| DB load | periodic SELECT | WAL read (zero queries) |
| `Published` column | required | not needed |
| Event replay | no | yes (Kafka log retention) |
| Complexity | low | medium (needs Kafka) |

---

## Docker Setup

```yaml
# docker-compose.yml
services:
  fuseki:
    image: stain/jena-fuseki:latest
    ports:
      - "3030:3030"
    environment:
      - ADMIN_PASSWORD=admin
      - FUSEKI_DATASET_1=mtg
    volumes:
      - fuseki-data:/fuseki
      - ./docker/fuseki/config.ttl:/fuseki/configuration/mtg.ttl

  api:
    build: ./src/MtgDeckEngine.Api
    ports:
      - "5000:8080"
    environment:
      - Fuseki__Endpoint=http://fuseki:3030/mtg
      - Fuseki__UpdateEndpoint=http://fuseki:3030/mtg/update
    depends_on:
      - fuseki

volumes:
  fuseki-data:
```

**Optional: CDC stack (Phase 2+)** — add to docker-compose.yml when ready for Debezium:
```yaml
  postgres:
    image: postgres:16
    environment:
      POSTGRES_DB: mtgengine
      POSTGRES_USER: mtguser
      POSTGRES_PASSWORD: secret
    command: ["postgres", "-c", "wal_level=logical"]
    volumes: [postgres-data:/var/lib/postgresql/data]

  zookeeper:
    image: confluentinc/cp-zookeeper:7.5.0
    environment: { ZOOKEEPER_CLIENT_PORT: 2181 }

  kafka:
    image: confluentinc/cp-kafka:7.5.0
    ports: ["9092:9092"]
    environment:
      KAFKA_BROKER_ID: 1
      KAFKA_ZOOKEEPER_CONNECT: zookeeper:2181
      KAFKA_ADVERTISED_LISTENERS: PLAINTEXT://kafka:9092
      KAFKA_OFFSETS_TOPIC_REPLICATION_FACTOR: 1
    depends_on: [zookeeper]

  debezium:
    image: debezium/connect:2.7
    ports: ["8083:8083"]
    environment:
      BOOTSTRAP_SERVERS: kafka:9092
      GROUP_ID: mtg-cdc
      CONFIG_STORAGE_TOPIC: debezium_config
      OFFSET_STORAGE_TOPIC: debezium_offsets
      STATUS_STORAGE_TOPIC: debezium_status
    depends_on: [kafka, postgres]

  redis:
    image: redis:7-alpine
    ports: ["6379:6379"]  # for recommendation cache + idempotency keys

# add to volumes section:
# postgres-data:
```

**Useful commands:**
```bash
# Start Fuseki locally
docker compose up fuseki

# Fuseki admin UI
open http://localhost:3030

# Run API
cd src/MtgDeckEngine.Api && dotnet run

# Run tests
dotnet test

# Query Fuseki directly (curl)
curl -X POST http://localhost:3030/mtg/sparql \
  -H "Content-Type: application/sparql-query" \
  -H "Accept: application/sparql-results+json" \
  --data "SELECT * WHERE { ?s ?p ?o } LIMIT 10"

# Load a .ttl file into Fuseki
curl -X POST http://localhost:3030/mtg/data \
  -H "Content-Type: text/turtle" \
  --data-binary @src/MtgDeckEngine.Ontology/mtg-ontology.ttl
```

---

## Implementation Phases

### Phase 1 — MVP (target: working Xyris recommendations)
1. Scaffold solution structure (`dotnet new sln`, add projects)
2. `docker-compose.yml` + Fuseki running locally
3. `mtg-ontology.ttl` — define all classes and properties
4. `mtg-shapes.ttl` — SHACL shapes for Deck, Card, TournamentEntry
5. `ScryfallClient` + `ScryfallToRdfMapper` — ingest card data
6. `EdhrecClient` + `EdhrecToRdfMapper` — ingest Xyris inclusion/synergy
7. `FusekiGraphRepository` — write/query via dotNetRDF
8. `GET /api/commanders/xyris-the-writhing-storm/recommendations?maxPriceEur=10`

**Definition of done:** Can query Xyris cards by budget, ranked by EDHREC inclusion %.

### Phase 2 — Tournament Signals
1. `EdhTop16Client` + mapper — tournament data, placements
2. `SpicerackClient` + `TournamentToRdfMapper` — wins/losses per entry
3. Tournament-aware SPARQL queries (popularity vs performance gap)
4. `GET /api/commanders/{slug}/meta` endpoint
5. Extend recommendations to weight tournament appearances

**Definition of done:** Can answer "cards in Top 4 Xyris decks under €5".

### Phase 3 — Multi-commander + Moxfield + AI Layer
1. Generalise ingestors to any commander slug (not just Xyris)
2. Moxfield integration (after requesting User-Agent)
3. Budget swap engine (`/api/cards/{id}/swap-suggestions`)
4. Budget deck builder (`/api/commanders/{slug}/budget-builds`)
5. AI layer: LLM endpoint that receives current deck list, queries the graph
   via `IGraphRepository`, and generates natural language recommendations
   → ties directly to the "leveraging AI capabilities" requirement

### Phase 4 — AWS / Production Path (LEGO portfolio alignment)
1. Replace Fuseki with **Amazon Neptune** (RDF/SPARQL mode)
   - Neptune speaks the same SPARQL 1.1 protocol — swap only the endpoint URL
   - Use IRSA for the API pod to access Neptune (no hardcoded AWS credentials)
2. Deploy API to **EKS** with Deployment + Service + Ingress (ALB)
3. Background workers as **Kubernetes CronJobs** (nightly ingestion)
4. Observability: CloudWatch + X-Ray traces on HTTP calls and SPARQL queries
5. CI/CD: GitHub Actions → ECR → EKS (GitOps with Argo CD optional)

---

## Architectural Patterns

### Polyglot Persistence Strategy

This project intentionally uses multiple persistence technologies, each for what
it does best:

| Store | Technology | Purpose |
|---|---|---|
| Knowledge graph | Neptune / Fuseki | RDF triples, SPARQL traversals, card/deck relationships |
| Recommendation cache | Redis / ElastiCache | <10ms response for repeated queries; TTL-based invalidation |
| Tournament data | PostgreSQL | ACID writes, relational FK constraints (entry → deck → tournament) |
| Full-text card search | OpenSearch (Phase 3) | Oracle text search, faceted filtering by color/type |

**Decision framework (interview answer):**
Start with: "Need ACID + joins?" → SQL. "Highly connected traversals?" → Graph.
"Full-text?" → Search. "High write/time-series?" → Column. "O(1) cache?" → KV.
"Default?" → Document. The key principle: **no single database is best for every
access pattern** — polyglot persistence assigns each responsibility to the right tool.

**CQRS connection:** Write commands go to the triplestore (the source of truth);
read models are projected from graph events into Redis (hot recommendations) and
PostgreSQL (structured reporting). Same data, different shapes for different
access patterns.

**CAP Theorem awareness:** Neptune/Fuseki are CP (consistency + partition tolerance).
Redis is AP (availability + eventual consistency for cache). PostgreSQL is CP.
When Neptune is unavailable, serve stale recommendations from Redis rather than
failing — cache as availability layer.

---

### Outbox Pattern

**Problem:** Writing to the triplestore AND publishing a "CardIngested" event to
EventBridge are two separate systems. If the event publish fails after the graph
write, the downstream consumers are never notified.

**Solution:** Write both the business data AND the outbox row in the **same DB
transaction**. A relay (polling or CDC) publishes the outbox rows asynchronously.

```
Application → BEGIN TX
               INSERT INTO cards (...)          -- business data
               INSERT INTO outbox_messages (...) -- event record
              COMMIT TX
Relay/CDC   → reads outbox → publishes to Kafka/EventBridge → marks published
```

**Why not 2PC (Two-Phase Commit)?**
SQS, Kafka, SNS, and EventBridge do not implement the XA protocol. They cannot
be enlisted in a `TransactionScope`. Even if you wrap both calls in a
`TransactionScope`, the broker call fires immediately and cannot be rolled back.
The Outbox avoids cross-system coordination by using a single DB transaction —
the only reliable atomic primitive available.

**Phase 1:** Polling `BackgroundService` relay (simple, no extra infra).
**Phase 2+:** Debezium CDC reads PostgreSQL WAL — lower latency, no polling,
Kafka log retention enables event replay. See CDC section above.

---

### Idempotency in Consumers

SQS and Kafka both guarantee **at-least-once delivery** — the same event can
arrive twice (retry after timeout, rebalance, etc.). Consumers MUST be idempotent.

**Strategy for this project:**
1. RDF `INSERT DATA` is naturally idempotent — inserting the same triple twice
   is a no-op in any triplestore. Graph writes are safe by default.
2. For side effects (calling external APIs, sending notifications): use
   Redis `SET NX` with TTL as a deduplication store, keyed on the event's ID.
3. SQS FIFO queues: use `MessageDeduplicationId` for built-in 5-minute dedup.

```csharp
// Pattern: Redis SET NX (set-if-not-exists)
var isNew = await _redis.StringSetAsync(
    key:    $"processed:{eventId}",
    value:  "1",
    expiry: TimeSpan.FromHours(24),
    when:   When.NotExists);
if (!isNew) return; // already processed — discard
```

---

### Event-Driven Patterns (Three Types)

**Event Notification** — minimal payload, just announces something happened.
Consumer must call back to get state. Low coupling but extra round-trip.
```json
{ "type": "CardIngested", "cardId": "abc-123" }
```

**Event-Carried State Transfer** — full state in payload. Consumer has everything
it needs without a callback. Higher payload size but zero extra calls. Preferred
for this project — graph writes need the full card data.
```json
{ "type": "CardIngested", "cardId": "abc-123", "name": "Xyris", "priceEur": 3.50 }
```

**Event Sourcing** — events ARE the source of truth; current state is rebuilt by
replaying the event log. Not used here — adds complexity only justified when
audit history or time-travel queries are core business requirements.

---

### AWS Event Services (Phase 4)

| Service | Pattern | Use case in this project |
|---|---|---|
| SQS | Point-to-point queue, at-least-once | Worker queues for ingestors (Scryfall, EDHREC) |
| SNS + SQS | Fan-out (1 event → N queues) | "CardPriceUpdated" → graph writer + cache invalidator |
| EventBridge | Content-based routing by payload | Route events by `source` field (scryfall vs edhrec vs spicerack) |
| Kinesis | High-throughput streaming, replay | Not needed at this scale; applicable if ingesting full Scryfall bulk updates in real time |

**Idiomatic AWS fan-out:** SNS topic → multiple SQS queues (one per consumer),
each SQS queue with its own DLQ. This gives each consumer independent retry
behaviour, dead-letter inspection, and processing speed.

---

### Schema Evolution

As the ontology evolves, existing triples in the graph must remain valid. Rules:
- **Additive changes only:** adding new optional properties is safe.
- **Never rename URIs** — existing triples reference the old URI. Use `owl:deprecated`
  to mark old properties and add `owl:equivalentProperty` to the new one.
- **SHACL shapes are versioned** — keep old shapes active during migration windows.
- For Kafka events: use Avro + AWS Glue Schema Registry in Phase 4 to enforce
  backward/forward compatibility on event contracts.

---

## Coding Conventions

- Use `IGraphRepository` abstraction everywhere — `FusekiGraphRepository` for
  prod, `InMemoryGraphRepository` (dotNetRDF in-memory graph) for unit tests.
- Store `.sparql` files as embedded resources in `MtgDeckEngine.Graph/Queries/`.
  Load at startup with `Assembly.GetManifestResourceStream`.
- All HTTP clients registered via `IHttpClientFactory` in DI.
- Polly retry + circuit breaker on all external HTTP calls.
- Ingestors are idempotent: upserting a triple that already exists is a no-op
  in Fuseki (use SPARQL UPDATE with `INSERT DATA` inside `IF NOT EXISTS` or
  delete-before-insert for mutable properties like price).
- SHACL validation runs before every `IGraphRepository.WriteAsync` call.
  Invalid graphs throw `ShaclValidationException` with the violation report.
- Keep EDHREC inclusion % and synergy scores in commander-scoped named graphs:
  `GRAPH <http://example.org/mtg/context/xyris>` so they don't pollute global
  card data (a card can have different synergy with different commanders).

---

## Key Decisions & Rationale

| Decision | Rationale |
|---|---|
| RDF over LPG (e.g. Neo4j) | LEGO's stack uses RDF/OWL/SHACL/SPARQL; this project directly demonstrates those skills |
| dotNetRDF over raw HTTP | Native .NET, SHACL built-in, Leviathan for in-memory tests, same SPARQL API for local Fuseki and Neptune |
| Fuseki locally, Neptune in prod | Zero-cost local dev; Neptune is AWS-managed and aligns with LEGO's AWS-first infrastructure |
| Named graphs per source | EDHREC inclusion % for Xyris ≠ global card property; named graphs scope the signal correctly |
| Spicerack over scraping EDHTop16 | Spicerack has a documented public API with win/loss data; less maintenance risk |

---

## Context: Why This Project Matters

This project was designed as a portfolio piece aligned with a Senior Software Engineer
role at **The LEGO Group** (Digital Technology / Product Delivery). The job requires:

- C#/.NET with strong architecture ✓
- Cloud-native AWS ✓ (Phase 4)
- Ontology engineering, semantic modeling, knowledge graphs ✓ (core of the project)
- Data integration patterns ✓ (multi-source ETL)
- Event-driven / distributed systems ✓ (background workers)
- CI/CD and DevOps ✓ (Phase 4)
- Kubernetes ✓ (Phase 4)
- AI capabilities integration ✓ (Phase 3)

The MTG domain is personal (Commander player) and makes the project genuine, not just
a contrived exercise. Use it as a talking point: "I built a knowledge graph engine
for my Commander hobby that uses the same RDF/OWL/SHACL/SPARQL stack that LEGO
uses in their Product Delivery organisation."

---

## Interview Quick Reference

Concepts studied and practised for the LEGO Senior Software Engineer role.

### Knowledge Graphs & Ontology Engineering

| Concept | One-liner |
|---|---|
| Triple | subject → predicate → object; the atomic unit of RDF |
| TBox | Terminology Box — ontology schema: classes, properties, rules (OWL) |
| ABox | Assertion Box — instances: the actual data (the knowledge graph) |
| OWL | Defines classes + inference; open-world (absence ≠ false) |
| SHACL | Validates shapes against a contract; closed-world (absence = violation) |
| SPARQL | SQL for RDF graphs; pattern-matches triples with variables |
| RDF vs LPG | RDF = W3C standard, triples, SPARQL, semantic inference; LPG = Neo4j, Cypher, properties on edges |
| Named graphs | Scope triples to a context (e.g. EDHREC inclusion % per commander, not global) |
| Competency questions | "What must the ontology answer?" — written before modeling, used as acceptance criteria |

**OWL vs SHACL in one sentence:** OWL infers new facts from what's declared;
SHACL rejects data that violates the declared contract.

---

### Kubernetes & CI/CD

| Concept | One-liner |
|---|---|
| Deployment | Manages ReplicaSets; rolling updates, rollback, stateless apps |
| StatefulSet | Pods with stable identity + persistent storage; databases, brokers |
| Service | Stable IP/DNS in front of ephemeral Pods; ClusterIP/NodePort/LoadBalancer |
| Ingress | L7 HTTP routing; on AWS uses ALB via Load Balancer Controller |
| HPA | Scales replicas by CPU/memory or custom metrics |
| Liveness probe | "Is the process alive?" — failure triggers container restart |
| Readiness probe | "Ready for traffic?" — failure removes from load balancer, does NOT restart |
| Startup probe | "Still booting?" — holds liveness checks during slow startup |
| IRSA | IAM Roles for Service Accounts — correct way to give AWS permissions to a Pod (no hardcoded keys) |
| GitOps | Desired state in Git; Argo CD/Flux pulls and reconciles — rollback = git revert |

**Probe rule:** external dependencies (DB, external API) go in **readiness**, never
in **liveness**. Putting a DB check in liveness causes cascade restarts when DB
oscillates.

**CI/CD pipeline:** `git push` → build + test → image scan → push to ECR (tag = SHA)
→ Argo CD detects new tag → applies to EKS → rolling update.

---

### Data Integration · Persistence · Event-Driven

| Concept | One-liner |
|---|---|
| ETL | Transform before load; shape data to destination schema |
| ELT | Load raw first, transform in destination (data warehouse pattern) |
| CDC | Read DB transaction log (WAL); every change becomes an event; Debezium is the connector |
| Outbox Pattern | Write business data + outbox row in same TX; relay publishes async — no 2PC needed |
| 2PC not viable | SQS/Kafka/SNS don't implement XA; TransactionScope can't enlist them |
| CQRS | Separate write model (source of truth) from read models (projections for fast queries) |
| Polyglot persistence | Different DB types for different access patterns; Neptune + Redis + PostgreSQL + OpenSearch |
| CAP Theorem | Can only guarantee 2 of 3: Consistency, Availability, Partition tolerance |
| Eventual consistency | AP systems (DynamoDB, Redis) converge; design for it with idempotency + conflict resolution |
| Idempotency | Redis SET NX with TTL; or SQS FIFO MessageDeduplicationId; RDF INSERT is naturally idempotent |
| Event notification | Minimal payload — consumer calls back for state |
| Event-carried state | Full state in payload — no callback needed; preferred for this project |
| Event sourcing | Events ARE the source of truth; replay to rebuild state; justified only when audit history is core business need |
| SNS fan-out | 1 publish → N SQS queues (one per consumer) + DLQ per queue |
| EventBridge | Content-based routing by JSON payload pattern; better than SNS when routing logic is needed |
| Schema evolution | Additive changes only; Avro + Schema Registry for Kafka contracts |

**Outbox in one sentence:** Both writes go to the same database in the same
transaction — no cross-system coordination, no 2PC, no lost events.

**Persistence decision shortcut:**
ACID + joins → SQL · Connected traversals → Graph · Full-text → Search ·
Write-heavy/IoT → Column · O(1) cache → Key-Value · Default → Document.
