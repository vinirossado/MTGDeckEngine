namespace MtgDeckEngine.Core.Brackets;

/// <summary>
/// What a decklist alone can tell you about its Commander Bracket, applying
/// WotC's published rules as revised on 14 December 2026.
///
/// <b>Bracket 5 is now derivable, and that is the headline change.</b> Under the
/// earlier rules, brackets 4 and 5 had identical card-list rules — both allowed
/// unlimited Game Changers, mass land denial and combos — so no analysis of a
/// list could tell them apart, and this type refused to return 5. Bracket 4 is
/// now itself constrained: at most six Game Changers, at most three of which may
/// be Permanent Fast Mana, and no mass land denial. A list that breaks any of
/// those is above Bracket 4, and the only thing above Bracket 4 is 5.
///
/// What a list still cannot show:
/// <list type="bullet">
/// <item><b>Bracket 1 versus 2.</b> Exhibition and Battlecruiser forbid exactly
/// the same cards; they differ by theme and intent. 2 remains the floor.</item>
/// <item><b>Intent.</b> Several rules are written as "no intent to" — a deck
/// inside every Bracket 4 limit may still be built and piloted as Bracket 5.
/// The derived level is a floor, not a ceiling.</item>
/// <item><b>Game length.</b> Each bracket carries an expectation of how many
/// turns of setup a table gets (around nine at Bracket 1 down to around five at
/// Bracket 4). Nothing in a card list measures that.</item>
/// </list>
/// </summary>
public static class BracketRules
{
    public const int Illegal = 0;
    public const int Floor = 2;

    /// <summary>
    /// The highest bracket a card list can establish. 5 since the December 2026
    /// revision gave Bracket 4 limits of its own to exceed.
    /// </summary>
    public const int MaxDerivable = 5;

    /// <summary>Game Changers permitted at Bracket 3.</summary>
    public const int Bracket3MaxGameChangers = 3;

    /// <summary>Game Changers permitted at Bracket 4.</summary>
    public const int Bracket4MaxGameChangers = 6;

    /// <summary>
    /// Permanent Fast Mana Game Changers permitted at Bracket 4. Bracket 3
    /// permits none, which is why the count matters and not just the total.
    /// </summary>
    public const int Bracket4MaxFastManaGameChangers = 3;

    /// <summary>
    /// Extra-turn effects permitted before a deck reads as planning to chain
    /// them. WotC states the heuristic as intent — "no intent to take multiple
    /// extra turns" — and then gives one card per deck as the practical version
    /// of it, which is the only form a list can be measured against.
    /// </summary>
    public const int MaxFlatExtraTurnEffects = 1;

    public sealed record Signals(
        int GameChangerCount,
        bool HasMassLandDenial,
        bool HasExtraTurns,
        int TwoCardCombos,
        bool HasBannedCards,
        /// <summary>
        /// How many of <paramref name="GameChangerCount"/> are Permanent Fast
        /// Mana. Left at 0 by callers that cannot categorise, which under-reports
        /// rather than over-reports: the bracket comes back lower than the truth,
        /// never higher.
        /// </summary>
        int FastManaGameChangerCount = 0,
        /// <summary>
        /// Distinct flat extra-turn effects. Separate from
        /// <paramref name="HasExtraTurns"/> so a caller that can only answer
        /// yes/no keeps working while one that can count gets the real rule.
        /// </summary>
        int ExtraTurnCount = 0);

    public static (int Level, string Label) Evaluate(Signals s)
    {
        if (s.HasBannedCards)
            return (Illegal, "Illegal — contains banned cards");

        // Bracket 5 triggers: the things Bracket 4 itself now forbids. Mass land
        // denial is the one that moved — it used to force 4 and now forces 5,
        // because 4 prohibits it outright.
        if (s.HasMassLandDenial)
            return (5, Label(5));
        if (s.GameChangerCount > Bracket4MaxGameChangers)
            return (5, Label(5));
        if (s.FastManaGameChangerCount > Bracket4MaxFastManaGameChangers)
            return (5, Label(5));

        // Bracket 4 triggers: everything Bracket 3 forbids.
        //
        // Two-card combos are an outright Bracket 4 trigger now. They used to be
        // graded by speed, because Bracket 3 allowed combos that only assembled
        // late; the December 2026 revision removed the "before turn six" wording
        // and Bracket 3 permits none at all. Combo speed no longer changes a
        // verdict.
        if (s.TwoCardCombos > 0)
            return (4, Label(4));
        if (s.GameChangerCount > Bracket3MaxGameChangers)
            return (4, Label(4));
        if (s.FastManaGameChangerCount > 0)
            return (4, Label(4));
        if (ExtraTurnEffects(s) > MaxFlatExtraTurnEffects)
            return (4, Label(4));

        // Bracket 3 allows up to three Game Changers, none of them fast mana.
        if (s.GameChangerCount > 0)
            return (3, Label(3));

        // A single extra-turn effect is fine at 2 by the letter of the rule, but
        // it is not what a Battlecruiser deck is, so it reads as Clash.
        if (ExtraTurnEffects(s) > 0)
            return (3, Label(3));

        return (Floor, Label(Floor));
    }

    /// <summary>
    /// Extra-turn effects as a count, honouring either field a caller filled in.
    /// </summary>
    private static int ExtraTurnEffects(Signals s)
        => s.ExtraTurnCount > 0 ? s.ExtraTurnCount : (s.HasExtraTurns ? 1 : 0);

    private static readonly string[] Labels =
        ["", "Exhibition", "Battlecruiser", "Clash", "High-Power", "Unlimited"];

    /// <summary>
    /// WotC's name for a bracket. Renamed by the December 2026 revision: 2 was
    /// Core, 3 was Upgraded, 4 was Optimized and 5 was cEDH.
    /// </summary>
    public static string Label(int level)
        => level >= 0 && level < Labels.Length ? Labels[level] : "";

    /// <summary>
    /// What a derived bracket still cannot account for, phrased for a caller to
    /// surface alongside the number.
    /// </summary>
    public const string FloorNote =
        "A card list sets a floor, not a ceiling. Several bracket rules are "
      + "written as intent — \"no intent to take multiple extra turns\" — and "
      + "each bracket also carries an expectation of game length that no list "
      + "can show. A deck inside every Bracket 4 limit may still be built and "
      + "piloted as Bracket 5.";
}
