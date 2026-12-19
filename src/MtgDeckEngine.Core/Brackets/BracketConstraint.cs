namespace MtgDeckEngine.Core.Brackets;

/// <summary>
/// The deck-composition rules a build must respect to legally sit at or below a
/// target Commander Bracket. Derived from WotC's bracket definitions as revised
/// on 14 December 2026; only the parts checkable from card names are here.
///
/// <b>Bracket 4 is no longer unconstrained.</b> It caps Game Changers at six, of
/// which at most three may be Permanent Fast Mana, and it forbids mass land
/// denial outright. Bracket 5 is the only target that leaves the builder free.
/// Treating 4 as unconstrained — which this type used to do — let a build
/// overshoot into 5 while reporting that it had honoured the cap.
/// </summary>
public sealed record BracketConstraint(
    int TargetBracket,
    int MaxGameChangers,
    bool AllowMassLandDenial,
    int MaxExtraTurnSpells,
    /// <summary>
    /// How many of <see cref="MaxGameChangers"/> may be Permanent Fast Mana.
    /// Bracket 3 allows none, so a build that respects only the total can still
    /// land a bracket above its target.
    /// </summary>
    int MaxFastManaGameChangers = int.MaxValue,
    /// <summary>
    /// Whether two-card infinite combos are permitted. Brackets 1–3 permit none;
    /// the pre-2026 allowance for combos that only assembled late is gone.
    /// Unenforceable while building — combos are a property of card pairs that
    /// only Commander Spellbook knows — so the builder repairs afterwards. See
    /// ComboBreaker.
    /// </summary>
    bool AllowTwoCardCombos = true)
{
    public static BracketConstraint For(int targetBracket) => targetBracket switch
    {
        // Exhibition — ultra-casual. Same card rules as Battlecruiser; the two
        // differ by theme, which no constraint can express.
        1 => new BracketConstraint(1,
                 MaxGameChangers: 0,
                 AllowMassLandDenial: false,
                 MaxExtraTurnSpells: BracketRules.MaxFlatExtraTurnEffects,
                 MaxFastManaGameChangers: 0,
                 AllowTwoCardCombos: false),

        // Battlecruiser — precon-level; Game Changers are off the table.
        2 => new BracketConstraint(2,
                 MaxGameChangers: 0,
                 AllowMassLandDenial: false,
                 MaxExtraTurnSpells: BracketRules.MaxFlatExtraTurnEffects,
                 MaxFastManaGameChangers: 0,
                 AllowTwoCardCombos: false),

        // Clash — up to three Game Changers, but none of them fast mana, and no
        // two-card combos at any speed.
        3 => new BracketConstraint(3,
                 MaxGameChangers: BracketRules.Bracket3MaxGameChangers,
                 AllowMassLandDenial: false,
                 MaxExtraTurnSpells: BracketRules.MaxFlatExtraTurnEffects,
                 MaxFastManaGameChangers: 0,
                 AllowTwoCardCombos: false),

        // High-Power — six Game Changers, three of them fast mana, combos and
        // extra turns allowed, mass land denial still not.
        4 => new BracketConstraint(4,
                 MaxGameChangers: BracketRules.Bracket4MaxGameChangers,
                 AllowMassLandDenial: false,
                 MaxExtraTurnSpells: int.MaxValue,
                 MaxFastManaGameChangers: BracketRules.Bracket4MaxFastManaGameChangers,
                 AllowTwoCardCombos: true),

        // Unlimited — no restrictions whatsoever.
        _ => new BracketConstraint(5,
                 MaxGameChangers: int.MaxValue,
                 AllowMassLandDenial: true,
                 MaxExtraTurnSpells: int.MaxValue,
                 MaxFastManaGameChangers: int.MaxValue,
                 AllowTwoCardCombos: true),
    };

    public bool IsUnconstrained => MaxGameChangers == int.MaxValue && AllowMassLandDenial;

    public bool IsGameChanger(string cardName) => GameChangers.IsGameChanger(cardName);
    public bool IsFastManaGameChanger(string cardName) => GameChangers.IsPermanentFastMana(cardName);
    public bool IsMassLandDenial(string cardName) => Matches(BracketEvaluator.MassLandDenial, cardName);
    public bool IsExtraTurn(string cardName) => Matches(BracketEvaluator.ExtraTurnSpells, cardName);

    /// <summary>Cards this constraint forbids outright, regardless of count.</summary>
    public bool IsBanned(string cardName)
        => (!AllowMassLandDenial && IsMassLandDenial(cardName))
        || (MaxExtraTurnSpells == 0 && IsExtraTurn(cardName))
        || (MaxGameChangers == 0 && IsGameChanger(cardName))
        || (MaxFastManaGameChangers == 0 && IsFastManaGameChanger(cardName));

    private static bool Matches(IReadOnlySet<string> set, string name)
    {
        var trimmed = name.Trim();
        if (set.Contains(trimmed)) return true;
        var idx = trimmed.IndexOf(" // ", StringComparison.Ordinal);
        return idx > 0 && set.Contains(trimmed[..idx]);
    }
}
