using System.Text.RegularExpressions;

namespace MtgDeckEngine.Core.Models;

/// <summary>
/// What a card does, as a set of overlapping labels rather than the single
/// bucket <see cref="Brackets.CardRole"/> assigns.
///
/// The role classifier answers "which quota slot does this fill", which is the
/// right question when building 99 cards from nothing. Replacing a specific card
/// needs a finer answer: Mishra's Workshop and Sol Ring are both Ramp, and
/// proposing one for the other on that basis alone is useless. These labels are
/// what makes "a land that taps for several colourless, restricted to artifact
/// spells" comparable to another card.
///
/// Keyword heuristics over oracle text, in the same spirit and with the same
/// limits as the role classifier: good enough to rank candidates and to explain
/// a ranking, not a statement of fact about any one card.
/// </summary>
[Flags]
public enum CardFunction
{
    None = 0,
    /// <summary>Taps or sacrifices for mana.</summary>
    ManaProduction = 1 << 0,
    /// <summary>Costs nothing to deploy — a free rock, a suspended rock, a land.</summary>
    FreeToDeploy = 1 << 1,
    /// <summary>Makes spells cheaper to cast.</summary>
    CostReduction = 1 << 2,
    /// <summary>Taxes or restricts opponents' spells, untaps or resources.</summary>
    Stax = 1 << 3,
    /// <summary>Searches the library.</summary>
    Tutor = 1 << 4,
    /// <summary>Returns permanents from the graveyard.</summary>
    Recursion = 1 << 5,
    /// <summary>A free or repeatable outlet to sacrifice permanents.</summary>
    SacrificeOutlet = 1 << 6,
    /// <summary>Untaps permanents — the other half of every mana-rock engine.</summary>
    Untapper = 1 << 7,
    /// <summary>Cares about artifacts specifically.</summary>
    ArtifactMatters = 1 << 8,
    /// <summary>Cares about +1/+1 counters.</summary>
    CounterMatters = 1 << 9,
    /// <summary>Draws or otherwise accrues cards.</summary>
    CardAdvantage = 1 << 10,
    /// <summary>Removes or answers a permanent.</summary>
    Interaction = 1 << 11,
    /// <summary>
    /// Refills every hand, not just yours.
    ///
    /// Separate from <see cref="CardAdvantage"/> because for a commander that
    /// triggers on opponents drawing, this is the deck and plain card draw is
    /// not. Without it Timetwister and Divination carry identical labels, and
    /// the scorer offered a EUR 0.02 Divination for a EUR 4,311 Timetwister in
    /// a Xyris list — the one card the archetype is named after.
    /// </summary>
    WheelEffect = 1 << 12,
    /// <summary>Enters the battlefield tapped — a land's main drawback.</summary>
    EntersTapped = 1 << 13,
}

public static class CardFunctions
{
    /// <summary>
    /// Every label a card's type line and oracle text support.
    /// </summary>
    public static CardFunction Classify(string? typeLine, string? oracleText, decimal? manaValue)
    {
        var type = typeLine ?? "";
        var t = (oracleText ?? "").ToLowerInvariant();
        var f = CardFunction.None;

        if (ManaOutput(oracleText) > 0) f |= CardFunction.ManaProduction;

        // A land costs nothing to cast; so does a zero-cost artifact and a
        // suspended one. All three accelerate without spending the turn's mana,
        // which is the property that matters when replacing fast mana.
        if (type.Contains("Land", StringComparison.OrdinalIgnoreCase)
            || manaValue is 0
            || t.Contains("suspend", StringComparison.Ordinal))
            f |= CardFunction.FreeToDeploy;

        if (CostReductionPattern.IsMatch(t)) f |= CardFunction.CostReduction;
        if (StaxPattern.IsMatch(t)) f |= CardFunction.Stax;
        if (t.Contains("search your library", StringComparison.Ordinal)) f |= CardFunction.Tutor;
        if (RecursionPattern.IsMatch(t)) f |= CardFunction.Recursion;
        if (SacrificeOutletPattern.IsMatch(t)) f |= CardFunction.SacrificeOutlet;
        if (UntapPattern.IsMatch(t)) f |= CardFunction.Untapper;
        if (ArtifactMattersPattern.IsMatch(t)) f |= CardFunction.ArtifactMatters;
        if (t.Contains("+1/+1 counter", StringComparison.Ordinal)) f |= CardFunction.CounterMatters;
        if (DrawPattern.IsMatch(t)) f |= CardFunction.CardAdvantage;
        if (InteractionPattern.IsMatch(t)) f |= CardFunction.Interaction;
        if (WheelPattern.IsMatch(t)) f |= CardFunction.WheelEffect;
        if (EntersTappedUnconditionally(t)) f |= CardFunction.EntersTapped;

        return f;
    }

    /// <summary>
    /// The most mana a single activation <b>nets</b>, 0 when the card makes none
    /// or never profits.
    ///
    /// Counting symbols rather than reading a number is what catches the shapes
    /// that matter here: "{T}: Add {C}{C}{C}" (Mishra's Workshop) and "{T}: Add
    /// three mana of any one color" (Gilded Lotus) are the same output written
    /// two ways, and a rule matching only "{t}: add {" misses the second as well
    /// as every activation whose cost is not a tap — Phyrexian Altar sacrifices
    /// a creature, Lion's Eye Diamond discards a hand.
    ///
    /// <b>Net, not gross.</b> Cascading Cataracts reads "{5}, {T}: Add five mana
    /// in any combination of colors", which is a colour fixer and not
    /// acceleration at all: it nets zero. Reading the output side alone ranked it
    /// as the best replacement in the game for Mishra's Workshop, ahead of every
    /// card that actually produces mana, because five is a bigger number than
    /// three. The activation cost has to come off the total.
    /// </summary>
    public static int ManaOutput(string? oracleText)
    {
        var t = (oracleText ?? "").ToLowerInvariant();
        var best = 0;

        // Walk ability by ability so each "Add" is netted against its own cost
        // rather than against some other ability's.
        foreach (var ability in t.Split('\n'))
        {
            foreach (Match m in AbilityPattern.Matches(ability))
            {
                var cost = GenericCost(m.Groups[1].Value);
                var gross = GrossMana(m.Groups[2].Value);
                if (gross > 0) best = Math.Max(best, gross - cost);
            }
        }

        return Math.Max(0, best);
    }

    /// <summary>
    /// Splits an activated ability into its cost and the clause that follows the
    /// colon. A line with no colon produces no match, which is correct: a static
    /// ability does not tap for mana.
    /// </summary>
    private static readonly Regex AbilityPattern =
        new(@"([^:\n]*):\s*(add [^.\n]*)", RegexOptions.Compiled);

    /// <summary>
    /// Generic mana in an activation cost — the <c>{3}</c> of "{3}, {T}: …".
    /// Coloured pips in a cost are ignored because this engine only ever asks
    /// about colourless pools; counting them would understate cards that are
    /// irrelevant here anyway.
    /// </summary>
    private static int GenericCost(string cost)
    {
        var total = 0;
        foreach (Match m in GenericCostPattern.Matches(cost))
            if (int.TryParse(m.Groups[1].Value, out var n)) total += n;
        return total;
    }

    private static readonly Regex GenericCostPattern =
        new(@"\{(\d+)\}", RegexOptions.Compiled);

    private static int GrossMana(string effect)
    {
        var best = 0;
        foreach (Match m in SymbolManaPattern.Matches(effect))
            best = Math.Max(best, m.Groups[1].Value.Count(ch => ch == '{'));
        foreach (Match m in WordManaPattern.Matches(effect))
            if (NumberWords.TryGetValue(m.Groups[1].Value, out var n))
                best = Math.Max(best, n);
        return best;
    }

    private static readonly Dictionary<string, int> NumberWords = new(StringComparer.Ordinal)
    {
        ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4,
        ["five"] = 5, ["six"] = 6, ["seven"] = 7,
    };

    // Matched against the clause after the colon, so no colon here.
    private static readonly Regex SymbolManaPattern =
        new(@"add ((?:\{[cwubrg0-9]\}\s*)+)", RegexOptions.Compiled);

    private static readonly Regex WordManaPattern =
        new(@"add (one|two|three|four|five|six|seven) mana", RegexOptions.Compiled);

    private static readonly Regex CostReductionPattern = new(
        @"(spells?|creature spells?|artifact spells?) .{0,40}cost(s)? \{\d+\} less"
      + @"|cost(s)? \{\d+\} less to cast",
        RegexOptions.Compiled);

    private static readonly Regex StaxPattern = new(
        @"cost(s)? \{\d+\} more"
      + @"|don't untap|doesn't untap|can't untap"
      + @"|skip (your|their|the)"
      + @"|players? can't"
      + @"|each opponent sacrifices"
      + @"|an opponent can't",
        RegexOptions.Compiled);

    private static readonly Regex RecursionPattern = new(
        @"return target .{0,40}from (your|a) graveyard"
      + @"|from your graveyard to the battlefield"
      + @"|return .{0,30}card from your graveyard",
        RegexOptions.Compiled | RegexOptions.Singleline);

    private static readonly Regex SacrificeOutletPattern = new(
        @"sacrifice (a|an|another|target) (creature|artifact|permanent|token)",
        RegexOptions.Compiled);

    private static readonly Regex UntapPattern = new(
        @"untap target|untap (that|this|each|all)|you may untap",
        RegexOptions.Compiled);

    private static readonly Regex ArtifactMattersPattern = new(
        @"artifacts? you control"
      + @"|artifact spell"
      + @"|whenever an artifact"
      + @"|number of artifacts"
      + @"|artifact creature",
        RegexOptions.Compiled);

    private static readonly Regex DrawPattern = new(
        @"draws? (a|one|two|three|four|five|six|seven|x|that many) cards?"
      + @"|draws? cards equal to",
        RegexOptions.Compiled);

    /// <summary>
    /// Whether the card always enters tapped, as opposed to doing so only when
    /// a condition is unmet.
    ///
    /// The flat substring is not enough. A shock land reads "you may pay 2 life.
    /// If you don't, it enters tapped", a check land "unless you control a
    /// Mountain", a fast land "unless you control two or fewer other lands" —
    /// all of which contain the phrase and none of which deserve the penalty.
    /// Reading only the sentence the phrase sits in keeps a neighbouring
    /// condition from excusing an unconditional tapland.
    /// </summary>
    private static bool EntersTappedUnconditionally(string text)
    {
        foreach (var sentence in text.Split('.', '\n'))
        {
            if (!sentence.Contains("enters tapped", StringComparison.Ordinal)
                && !sentence.Contains("enters the battlefield tapped", StringComparison.Ordinal))
                continue;
            if (ConditionalTapPattern.IsMatch(sentence)) continue;
            return true;
        }
        return false;
    }

    private static readonly Regex ConditionalTapPattern = new(
        @"unless|if you don'?t|you may pay|if you do|choose not to",
        RegexOptions.Compiled);

    /// <summary>
    /// A wheel refills every hand. The wordings share almost nothing — "each
    /// player discards their hand, then draws seven" (Wheel of Fortune), "each
    /// player shuffles their hand and graveyard into their library, then draws
    /// seven" (Timetwister), "draws cards equal to the greatest number a player
    /// discarded" (Windfall) — so the match is on the "each player … draws"
    /// shape rather than any one phrase.
    ///
    /// The role classifier has carried this pattern since the Xyris work; this
    /// copy exists because the function labels were written later and did not
    /// reuse it, which is exactly how Timetwister ended up indistinguishable
    /// from Divination.
    /// </summary>
    private static readonly Regex WheelPattern = new(
        @"each player (discards their hand|shuffles).{0,80}draws?"
      + @"|draws? cards equal to the greatest number",
        RegexOptions.Compiled | RegexOptions.Singleline);

    private static readonly Regex InteractionPattern = new(
        @"destroy (target|all|each)"
      + @"|exile (target|all|each)"
      + @"|counter target",
        RegexOptions.Compiled);

    /// <summary>
    /// How much two cards overlap functionally, in [0,1] — shared labels over the
    /// union. Zero when either side has no labels at all, which is the honest
    /// answer for a card whose oracle text we could not read.
    /// </summary>
    public static double Similarity(CardFunction a, CardFunction b)
    {
        var shared = System.Numerics.BitOperations.PopCount((uint)(a & b));
        var union = System.Numerics.BitOperations.PopCount((uint)(a | b));
        return union == 0 ? 0 : (double)shared / union;
    }

    /// <summary>Human-readable label list, for explaining a ranking.</summary>
    public static IReadOnlyList<string> Describe(CardFunction f)
        => Enum.GetValues<CardFunction>()
            .Where(v => v != CardFunction.None && f.HasFlag(v))
            .Select(v => v.ToString())
            .ToList();
}
