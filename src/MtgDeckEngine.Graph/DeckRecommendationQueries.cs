using System.Globalization;
using System.Text;
using MtgDeckEngine.Core;
using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Core.Models;
using VDS.RDF;

namespace MtgDeckEngine.Graph;

/// <summary>
/// The SPARQL <see cref="DeckRecommendationService"/> issues, and the readers
/// that turn result rows back into values.
///
/// Split out because none of it touches the repository or the bracket service:
/// it is string building and row parsing. Consumed with <c>using static</c>, so
/// the service's call sites read exactly as they did before.
/// </summary>
internal static class DeckRecommendationQueries
{
    internal static string BuildQuery(string commanderSlug, RecommendationFilter f)
    {
        var ctx = MtgVocab.CommanderContextUri(commanderSlug);
        var commander = MtgVocab.CommanderUri(commanderSlug);
        var maxPrice = f.MaxPriceEur ?? decimal.MaxValue;
        var minIncl = f.MinInclusionPct ?? 0m;
        var minSyn  = f.MinSynergy ?? decimal.MinValue;
        var lim     = Math.Clamp(f.Limit, 1, 500);
        var tourMode = f.Source == RecommendationSource.Tournament;
        var allMode  = f.Source == RecommendationSource.All;
        var includeTournamentCount = tourMode || allMode
                                     || f.MinTopCutAppearances is not null
                                     || f.MaxPlacement is not null;
        // When inclusion is optional the EDHREC context block is wrapped in
        // OPTIONAL and the inclusion floor filter is skipped — used by the
        // budget builder so tournament-only / unpriced cards still surface.
        var inclusionOptional = tourMode || !f.RequireInclusion;

        var sb = new StringBuilder();
        sb.AppendLine($"PREFIX mtg:  <{MtgVocab.Namespace}>");
        sb.AppendLine("PREFIX rdfs: <http://www.w3.org/2000/01/rdf-schema#>");
        sb.AppendLine("PREFIX xsd:  <http://www.w3.org/2001/XMLSchema#>");
        sb.AppendLine();
        sb.AppendLine("SELECT ?oracleId ?name ?categoryLabel ?inclusion ?synergy ?priceEur ?topCutCount ?wins ?losses ?imageUrl ?typeLine ?colorIdentity ?gameChanger ?oracleText WHERE {");

        // EDHREC context graph — required for Edhrec/All sources, optional when
        // inclusion is not required (Tournament source or the budget builder).
        if (inclusionOptional) sb.AppendLine("  OPTIONAL {");
        sb.AppendLine($"  GRAPH <{ctx}> {{");
        sb.AppendLine("    ?card mtg:hasInclusionPct ?inclusion .");
        sb.AppendLine("    OPTIONAL { ?card mtg:hasSynergyScore ?synergy }");
        sb.AppendLine("  }");
        if (inclusionOptional) sb.AppendLine("  }");

        sb.AppendLine("  ?card mtg:hasOracleId ?oracleId ;");
        sb.AppendLine("        mtg:hasName     ?name ;");
        sb.AppendLine("        mtg:hasTypeLine ?typeLine .");
        // Price and image can each have SEVERAL triples per card (repeated
        // ingestion over time / multiple printings). Fold them to one value per
        // card with grouped subqueries — inline OPTIONALs would cross-multiply
        // the outer rows so LIMIT keeps only a handful of distinct cards.
        // MIN price = the cheapest printing, which is the right budget semantic.
        // Many cards have no EUR price (reserved-list / older singles); fall back
        // to USD (EUR≈USD for most ranges) so budget queries still work.
        sb.AppendLine("  OPTIONAL { SELECT ?card (MIN(?e) AS ?eurMin) WHERE { ?card mtg:hasPriceEur ?e } GROUP BY ?card }");
        sb.AppendLine("  OPTIONAL { SELECT ?card (MIN(?u) AS ?usdMin) WHERE { ?card mtg:hasPriceUsd ?u } GROUP BY ?card }");
        sb.AppendLine("  BIND (COALESCE(?eurMin, ?usdMin) AS ?priceEur)");
        sb.AppendLine("  OPTIONAL { SELECT ?card (SAMPLE(?img) AS ?imageUrl) WHERE { ?card mtg:hasImageUrl ?img } GROUP BY ?card }");
        sb.AppendLine("  OPTIONAL { ?card mtg:isGameChanger ?gameChanger }");
        sb.AppendLine("  OPTIONAL { ?card mtg:hasOracleText ?oracleText }");

        // Colour identity as a comma-joined WUBRG string (e.g. "R,G,U"). Done as
        // a grouped subquery so multiple hasColorIdentity triples collapse into
        // one value instead of multiplying the outer rows.
        sb.AppendLine("  OPTIONAL {");
        sb.AppendLine("    SELECT ?card (GROUP_CONCAT(DISTINCT ?ci; SEPARATOR=\",\") AS ?colorIdentity) WHERE {");
        sb.AppendLine("      ?card mtg:hasColorIdentity ?ciNode .");
        sb.AppendLine("      BIND (STRAFTER(STR(?ciNode), \"color/\") AS ?ci)");
        sb.AppendLine("    } GROUP BY ?card");
        sb.AppendLine("  }");

        // EDHREC category labels, comma-joined per card. Also a grouped subquery:
        // a card sits in several categories, and joining inCategory inline would
        // multiply the outer rows (so LIMIT would keep only a few distinct cards).
        sb.AppendLine("  OPTIONAL {");
        sb.AppendLine($"    SELECT ?card (GROUP_CONCAT(DISTINCT ?lbl; SEPARATOR=\",\") AS ?categoryLabel) WHERE {{");
        sb.AppendLine($"      GRAPH <{ctx}> {{ ?card mtg:inCategory ?cat . OPTIONAL {{ ?cat rdfs:label ?lbl }} }}");
        sb.AppendLine("    } GROUP BY ?card");
        sb.AppendLine("  }");

        // Tournament subquery — per card, across this commander's tournament
        // decks: how many distinct decks played it, and the aggregate match
        // record of those decks. Deck <-> entry is 1:1 (the deck URI is keyed by
        // tournament + entry), so summing wins over rows sums them over entries.
        //
        // This is the actual win signal: EDHTop16 gives a Swiss and a bracket
        // record per entry, which the ingestion mapper already asserts. Counting
        // top-cut appearances alone answers "how often is this card played by
        // good decks", not "how often do decks playing it win".
        if (includeTournamentCount)
        {
            var wrap = tourMode ? "" : "OPTIONAL ";
            sb.AppendLine($"  {wrap}{{");
            sb.AppendLine("    SELECT ?card (COUNT(DISTINCT ?deck) AS ?topCutCount)");
            sb.AppendLine("                 (SUM(?entryWins) AS ?wins) (SUM(?entryLosses) AS ?losses) WHERE {");
            sb.AppendLine("      ?entry mtg:hasPlacement ?p ; mtg:hasDeck ?deck .");
            sb.AppendLine($"      ?deck  mtg:hasCommander <{commander}> ; mtg:containsCard ?card .");
            sb.AppendLine("      OPTIONAL { ?entry mtg:hasWinsSwiss     ?ws }");
            sb.AppendLine("      OPTIONAL { ?entry mtg:hasWinsBracket   ?wb }");
            sb.AppendLine("      OPTIONAL { ?entry mtg:hasLossesSwiss   ?ls }");
            sb.AppendLine("      OPTIONAL { ?entry mtg:hasLossesBracket ?lb }");
            sb.AppendLine("      BIND (COALESCE(?ws, 0) + COALESCE(?wb, 0) AS ?entryWins)");
            sb.AppendLine("      BIND (COALESCE(?ls, 0) + COALESCE(?lb, 0) AS ?entryLosses)");
            if (f.MaxPlacement is not null)
                sb.AppendLine($"      FILTER (?p <= {f.MaxPlacement.Value})");
            sb.AppendLine("    } GROUP BY ?card");
            sb.AppendLine("  }");
        }

        // Filters.
        // Budget filter semantics: when the caller sets MaxPriceEur, treat
        // unknown-price cards as "potentially expensive" and exclude them.
        // Pre-fix bug: "Best under €5" was including ~€60 cards whose EUR
        // price wasn't in Scryfall's data (BOUND was false → filter passed).
        // The COALESCE(eur, usd) BIND above already turns "USD-only" cards
        // into priced rows, so the remaining unbound cases really are
        // unknown — drop them from explicit budget queries.
        if (f.MaxPriceEur is not null)
            sb.AppendLine($"  FILTER (BOUND(?priceEur) && ?priceEur <= \"{Fmt(maxPrice)}\"^^xsd:decimal)");
        if (!inclusionOptional)
            sb.AppendLine($"  FILTER (BOUND(?inclusion) && ?inclusion >= \"{Fmt(minIncl)}\"^^xsd:decimal)");
        // When inclusion isn't required, still keep the pool commander-relevant:
        // a card must be in this commander's EDHREC context OR appear in one of
        // its tournament decks — otherwise the pool is the entire card database.
        else
            sb.AppendLine("  FILTER (BOUND(?inclusion) || BOUND(?topCutCount))");
        if (f.MinSynergy is not null)
            sb.AppendLine($"  FILTER (BOUND(?synergy) && ?synergy >= \"{Fmt(minSyn)}\"^^xsd:decimal)");
        if (f.ExcludeLands)
            sb.AppendLine("  FILTER (!CONTAINS(?typeLine, \"Land\"))");
        if (f.ExcludeBasicLands)
            sb.AppendLine("  FILTER (!CONTAINS(?typeLine, \"Basic Land\"))");
        // categoryLabel is now a comma-joined string (a card spans several
        // categories), so match with CONTAINS rather than IN.
        if (f.ExcludeCategories is { Count: > 0 })
        {
            var blocked = string.Join(" && ",
                f.ExcludeCategories.Select(c => $"!CONTAINS(?categoryLabel, \"{c}\")"));
            sb.AppendLine($"  FILTER (!BOUND(?categoryLabel) || ({blocked}))");
        }
        if (f.IncludeOnlyCategories is { Count: > 0 })
        {
            var allowed = string.Join(" || ",
                f.IncludeOnlyCategories.Select(c => $"CONTAINS(?categoryLabel, \"{c}\")"));
            sb.AppendLine($"  FILTER (BOUND(?categoryLabel) && ({allowed}))");
        }
        if (f.MinTopCutAppearances is not null)
            sb.AppendLine($"  FILTER (BOUND(?topCutCount) && ?topCutCount >= {f.MinTopCutAppearances.Value})");
        sb.AppendLine("}");

        sb.AppendLine(tourMode
            ? "ORDER BY DESC(?wins) DESC(?topCutCount) DESC(?inclusion)"
            : allMode
                ? "ORDER BY DESC(?topCutCount) DESC(?inclusion) DESC(?synergy)"
                : "ORDER BY DESC(?inclusion) DESC(?synergy)");
        sb.AppendLine($"LIMIT {lim}");
        return sb.ToString();
    }

    internal static bool Bool(VDS.RDF.Query.ISparqlResult row, string var)
        => row.HasBoundValue(var) && row[var] is ILiteralNode lit
        && bool.TryParse(lit.Value, out var b) && b;

    internal static string Fmt(decimal d) => d.ToString("0.############", CultureInfo.InvariantCulture);

    internal static string? Str(VDS.RDF.Query.ISparqlResult row, string var)
        => row.HasBoundValue(var) && row[var] is ILiteralNode lit ? lit.Value : null;

    internal static decimal? Dec(VDS.RDF.Query.ISparqlResult row, string var)
    {
        if (!row.HasBoundValue(var) || row[var] is not ILiteralNode lit) return null;
        return decimal.TryParse(lit.Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var d)
            ? d : null;
    }

    /// <summary>Oracle id, art and type line for the named basic lands.</summary>
    internal static string BuildBasicsQuery(IReadOnlyList<string> names)
    {
        var values = string.Join(" ", names.Select(n => $"\"{n}\""));
        return $@"
PREFIX mtg: <{MtgVocab.Namespace}>

SELECT ?name ?oracleId ?typeLine (SAMPLE(?img) AS ?imageUrl) WHERE {{
  ?card mtg:hasName ?name ; mtg:hasOracleId ?oracleId ; mtg:hasTypeLine ?typeLine .
  OPTIONAL {{ ?card mtg:hasImageUrl ?img }}
  VALUES ?name {{ {values} }}
  FILTER (STRSTARTS(?typeLine, ""Basic Land""))
}}
GROUP BY ?name ?oracleId ?typeLine";
    }
}
