using MtgDeckEngine.Core.Brackets;

namespace MtgDeckEngine.Core.Models;

/// <summary>The inputs a single card contributes to a swap decision.</summary>
public readonly record struct ScorableCard(
    string Name,
    CardRole Role,
    CardFunction Functions,
    int ManaOutput,
    decimal? ManaValue,
    decimal? PriceEur,
    /// <summary>
    /// The card's colour identity, which for a land is what it taps for.
    ///
    /// Without it a Temur deck was offered a {U}{R} tapland in place of a
    /// {G}{U} dual: both are "a land that makes two colours", the labels tied,
    /// and the price term broke the tie toward the cheaper card.
    /// </summary>
    IReadOnlySet<string>? ColorIdentity = null);

/// <summary>
/// Ranks replacement candidates against the specific card leaving the slot.
///
/// The ranking deliberately does <b>not</b> lead with popularity. A commander's
/// EDHREC profile describes the archetype most people build, which for a
/// commander with both a casual and a competitive shell is the casual one — so
/// ranking replacements for a competitive list by inclusion rate recommends the
/// other deck. Function and output are properties of the card itself and do not
/// have that failure mode; popularity enters as a tiebreak the caller can add,
/// not as the signal.
/// </summary>
public static class UpgradeScorer
{
    /// <summary>The scorer's view of a resolved decklist line.</summary>
    public static ScorableCard Scorable(Interfaces.DeckCardFact f) => new(
        f.Name, f.Role, f.Functions, CardFunctions.ManaOutput(f.OracleText), f.ManaValue, f.PriceEur,
        f.ColorIdentity?.ToHashSet(StringComparer.OrdinalIgnoreCase));

    // Weights. Relative size is what matters: function similarity and mana
    // output dominate, deck fit and price are tiebreaks.
    private const double FunctionWeight = 3.0;
    private const double RoleWeight = 1.5;
    private const double OutputWeight = 2.0;
    private const double DeckFitWeight = 1.0;
    // Deliberately the smallest weight. It is a tiebreak between cards that are
    // otherwise comparable, never a reason to prefer one — when the other terms
    // failed to discriminate it was this that chose, and it always chooses the
    // cheapest thing in the catalogue.
    private const double PriceWeight = 0.3;
    // Colour coverage, for anything whose job includes producing mana.
    private const double ColorWeight = 2.5;
    // A land that enters tapped replacing one that did not.
    private const double TappedPenalty = 1.0;
    private const double DeployPenalty = 1.5;
    // Curve distance. Weighted high enough to matter: a nine-mana Eldrazi and a
    // two-mana rock can share every function label, and at 0.4 the shared labels
    // outvoted the seven-mana gap and put the Eldrazi in the rock's slot.
    private const double ManaValueWeight = 1.6;

    /// <summary>
    /// Score <paramref name="candidate"/> as a replacement for
    /// <paramref name="leaving"/>, with the rationale that produced the number.
    /// </summary>
    /// <param name="deckProfile">
    /// The union of function labels across the rest of the deck, used to ask
    /// whether a candidate fits the archetype at all.
    /// </param>
    /// <param name="priceCap">
    /// The budget ceiling the caller imposed, used only to normalise the price
    /// term. Candidates above it are expected to be filtered out beforehand.
    /// </param>
    public static (double Score, IReadOnlyList<string> Rationale) Score(
        ScorableCard candidate,
        ScorableCard leaving,
        CardFunction deckProfile,
        decimal priceCap)
    {
        var rationale = new List<string>();
        var score = 0.0;

        var similarity = CardFunctions.Similarity(candidate.Functions, leaving.Functions);
        score += FunctionWeight * similarity;
        var shared = candidate.Functions & leaving.Functions;
        if (shared != CardFunction.None)
            rationale.Add($"shares {string.Join(", ", CardFunctions.Describe(shared))} with {leaving.Name}");

        if (candidate.Role == leaving.Role)
        {
            score += RoleWeight;
            rationale.Add($"same role ({leaving.Role})");
        }

        // Mana output, only when the card being replaced made mana at all.
        if (leaving.ManaOutput > 0)
        {
            var ratio = Math.Min(1.0, (double)candidate.ManaOutput / leaving.ManaOutput);
            score += OutputWeight * ratio;
            rationale.Add(candidate.ManaOutput >= leaving.ManaOutput
                ? $"matches the {leaving.ManaOutput} mana {leaving.Name} produces"
                : $"produces {candidate.ManaOutput} against {leaving.ManaOutput} — a downgrade in output");
        }

        // Does it belong in this deck at all, or is it merely similar to one card?
        var fit = CardFunctions.Similarity(candidate.Functions, deckProfile);
        score += DeckFitWeight * fit;

        // Replacing something free to deploy with something that costs a turn is
        // not a replacement, however similar the text reads. This is the term
        // that keeps a five-mana rock away from a Mox's slot.
        if (leaving.Functions.HasFlag(CardFunction.FreeToDeploy)
            && !candidate.Functions.HasFlag(CardFunction.FreeToDeploy))
        {
            score -= DeployPenalty;
            rationale.Add($"costs mana to deploy where {leaving.Name} did not");
        }

        if (candidate.ManaValue is { } cmv && leaving.ManaValue is { } lmv)
        {
            var gap = Math.Abs((double)(cmv - lmv));
            score -= ManaValueWeight * Math.Min(gap / 6.0, 1.0);
            if (gap >= 4)
                rationale.Add($"costs {cmv:0} against {lmv:0} — a different point on the curve");
        }

        // Colour coverage: how much of what the outgoing card produced the
        // candidate still produces. Only meaningful when the card leaving made
        // coloured mana at all — a colourless deck's lands all score 1 here and
        // the term drops out, which is why it never surfaced before.
        if (leaving.ColorIdentity is { Count: > 0 } wanted)
        {
            var have = candidate.ColorIdentity ?? new HashSet<string>();
            var covered = wanted.Count(c => have.Contains(c)) / (double)wanted.Count;
            score += ColorWeight * covered;
            if (covered < 1)
                rationale.Add(covered == 0
                    ? $"produces none of {leaving.Name}'s colours"
                    : $"covers {covered:P0} of {leaving.Name}'s colours");
        }

        if (candidate.Functions.HasFlag(CardFunction.EntersTapped)
            && !leaving.Functions.HasFlag(CardFunction.EntersTapped))
        {
            score -= TappedPenalty;
            rationale.Add("enters tapped where the card it replaces did not");
        }

        if (priceCap > 0 && candidate.PriceEur is { } price)
        {
            var cheapness = 1.0 - Math.Min(1.0, (double)(price / priceCap));
            score += PriceWeight * cheapness;
        }

        if (rationale.Count == 0)
            rationale.Add("no functional overlap — ranked on deck fit alone");

        return (score, rationale);
    }

    /// <summary>
    /// The union of function labels across a set of cards: what this deck is
    /// about, expressed in the same vocabulary a candidate is scored in.
    /// </summary>
    public static CardFunction Profile(IEnumerable<CardFunction> cards)
    {
        var profile = CardFunction.None;
        foreach (var f in cards) profile |= f;
        return profile;
    }
}
