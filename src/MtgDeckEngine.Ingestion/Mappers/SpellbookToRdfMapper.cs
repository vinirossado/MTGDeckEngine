using MtgDeckEngine.Core;
using MtgDeckEngine.Ingestion.Dto;
using VDS.RDF;
using VDS.RDF.Parsing;

namespace MtgDeckEngine.Ingestion.Mappers;

/// <summary>
/// Writes Commander Spellbook combos into the graph as first-class nodes.
///
/// A combo is a relationship between cards, which is exactly the shape RDF is
/// for and exactly the shape the rest of this engine could not express. Until
/// now Spellbook's answer was consumed once, used to grade a bracket, and
/// thrown away — so "which cards in this pool combo with each other" was a
/// question the graph could not answer at all, despite being the question a
/// combo deck is built around.
///
/// Combos are written into the commander's context graph, not the default one.
/// Which combos are reachable depends on the pool they were found in, and that
/// pool is commander-scoped; asserting them globally would claim a card pair
/// combos in every deck that happens to run both.
/// </summary>
public static class SpellbookToRdfMapper
{
    /// <summary>
    /// A combo's distance from being playable: how many of its pieces the pool
    /// does not have. Zero means assembled.
    /// </summary>
    public const string MissingCountProperty = "hasMissingCardCount";

    public static int AssertCombos(
        IGraph g,
        SpellbookFindCombosResults results,
        IReadOnlyDictionary<string, string> nameToOracleId,
        IReadOnlySet<string> pool)
    {
        var written = 0;
        foreach (var variant in results.Included.Concat(results.AlmostIncluded))
        {
            if (string.IsNullOrWhiteSpace(variant.Id)) continue;
            if (AssertCombo(g, variant, nameToOracleId, pool)) written++;
        }
        return written;
    }

    private static bool AssertCombo(
        IGraph g,
        SpellbookVariant variant,
        IReadOnlyDictionary<string, string> nameToOracleId,
        IReadOnlySet<string> pool)
    {
        var names = variant.CardNames.ToList();
        if (names.Count == 0) return false;

        var combo = g.CreateUriNode(new Uri(MtgVocab.ComboUri(variant.Id!)));
        g.Assert(combo,
            g.CreateUriNode(new Uri(RdfSpecsHelper.RdfType)),
            g.CreateUriNode(new Uri(MtgVocab.Class("Combo"))));

        Assert(g, combo, "hasSourceId", g.CreateLiteralNode(variant.Id!));
        Assert(g, combo, "hasSource", g.CreateLiteralNode("commanderspellbook"));

        if (!string.IsNullOrWhiteSpace(variant.NotablePrerequisites))
            Assert(g, combo, "hasPrerequisites", g.CreateLiteralNode(variant.NotablePrerequisites!));
        if (variant.Popularity is int pop)
            Assert(g, combo, "hasPopularity", Int(g, pop));

        var missing = 0;
        foreach (var name in names)
        {
            Assert(g, combo, "usesCardNamed", g.CreateLiteralNode(name));

            // The oracle-id edge is what makes a combo joinable to the rest of
            // the graph. It only exists for cards we have ingested, so a combo
            // reaching outside the pool keeps its name edge and loses this one —
            // which is precisely the case the missing count is counting.
            if (nameToOracleId.TryGetValue(name, out var oracleId))
                Assert(g, combo, "usesCard", g.CreateUriNode(new Uri(MtgVocab.CardUri(oracleId))));

            // Which card is missing, not merely how many. Without this edge the
            // only way to answer "what single card unlocks this line" is to
            // re-derive the pool at query time, which the graph does not hold.
            if (!pool.Contains(name))
            {
                missing++;
                Assert(g, combo, "missingCardNamed", g.CreateLiteralNode(name));
            }
        }

        Assert(g, combo, MissingCountProperty, Int(g, missing));
        Assert(g, combo, "hasCardCount", Int(g, names.Count));

        foreach (var feature in variant.FeatureNames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var node = g.CreateUriNode(new Uri(MtgVocab.ComboFeatureUri(MtgVocab.Slugify(feature))));
            g.Assert(node,
                g.CreateUriNode(new Uri(RdfSpecsHelper.RdfType)),
                g.CreateUriNode(new Uri(MtgVocab.Class("ComboFeature"))));
            g.Assert(node,
                g.CreateUriNode(new Uri("http://www.w3.org/2000/01/rdf-schema#label")),
                g.CreateLiteralNode(feature));
            Assert(g, combo, "produces", node);
        }

        return true;
    }

    private static void Assert(IGraph g, INode subject, string localProp, INode obj)
        => g.Assert(subject, g.CreateUriNode(new Uri(MtgVocab.Property(localProp))), obj);

    private static ILiteralNode Int(IGraph g, int i) =>
        g.CreateLiteralNode(i.ToString(System.Globalization.CultureInfo.InvariantCulture),
            new Uri(XmlSpecsHelper.XmlSchemaDataTypeInteger));
}
