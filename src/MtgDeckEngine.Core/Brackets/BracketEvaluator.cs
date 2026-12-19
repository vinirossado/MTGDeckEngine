using MtgDeckEngine.Core.Models;

namespace MtgDeckEngine.Core.Brackets;

/// <summary>
/// Estimates a deck's Commander Bracket (1–5) from card names alone, using the
/// deterministic parts of WotC's bracket system: Game Changer membership and
/// category, mass land denial, and extra-turn spells.
///
/// LIMITATION: two-card infinite combos — an outright Bracket 4 trigger since
/// the December 2026 revision — are NOT detected here. That needs a combo
/// database such as Commander Spellbook. The result is therefore a floor,
/// surfaced as <see cref="DeckBracket.IsEstimate"/>.
///
/// Game Changer membership and category come from <see cref="GameChangers"/>,
/// which mirrors only what Scryfall does not publish. The full hand-maintained
/// copy that used to live in this file had gone stale by ten additions and four
/// removals.
/// </summary>
public static class BracketEvaluator
{
    // Mass land denial — presence forces at least Bracket 4.
    public static readonly IReadOnlySet<string> MassLandDenial = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Armageddon", "Ravages of War", "Catastrophe", "Cataclysm", "Jokulhaups", "Obliterate",
        "Decree of Annihilation", "Boom // Bust", "Impending Disaster", "Devastation",
        "Fall of the Thran", "Sunder", "Wildfire", "Burning of Xinye",
    };

    // Extra-turn spells — a soft signal that pushes a deck up a bracket.
    public static readonly IReadOnlySet<string> ExtraTurnSpells = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Time Warp", "Temporal Manipulation", "Capture of Jingzhou", "Temporal Mastery",
        "Nexus of Fate", "Time Stretch", "Karn's Temporal Sundering", "Alrund's Epiphany",
        "Time Walk", "Timestream Navigator", "Expropriate",
    };

    /// <summary>Normalise a card name for matching: trim and take the front face
    /// of split/MDFC cards (except where the full "A // B" name is itself listed).</summary>
    private static string FrontFace(string name)
    {
        var trimmed = name.Trim();
        var idx = trimmed.IndexOf(" // ", StringComparison.Ordinal);
        return idx > 0 ? trimmed[..idx] : trimmed;
    }

    public static DeckBracket Evaluate(IEnumerable<string> cardNames)
    {
        var gameChangers = new List<string>();
        var fastMana = new List<string>();
        var hasMld = false;
        var extraTurns = 0;

        foreach (var raw in cardNames)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var name = raw.Trim();
            var front = FrontFace(name);

            if (GameChangers.CategoryOf(name) is { } category)
            {
                gameChangers.Add(name);
                if (category == GameChangerCategory.PermanentFastMana) fastMana.Add(name);
            }

            // Match either the full printed name (handles "Boom // Bust") or the
            // front face.
            if (MassLandDenial.Contains(name) || MassLandDenial.Contains(front))
                hasMld = true;
            if (ExtraTurnSpells.Contains(name) || ExtraTurnSpells.Contains(front))
                extraTurns++;
        }

        var (level, label) = BracketRules.Evaluate(new BracketRules.Signals(
            GameChangerCount:         gameChangers.Count,
            HasMassLandDenial:        hasMld,
            HasExtraTurns:            extraTurns > 0,
            TwoCardCombos:            0,   // not detectable without a combo DB
            HasBannedCards:           false,
            FastManaGameChangerCount: fastMana.Count,
            ExtraTurnCount:           extraTurns));

        var reasons = new List<string>();

        if (gameChangers.Count > 0)
        {
            reasons.Add($"{gameChangers.Count} Game Changer(s): {string.Join(", ", gameChangers)}.");
            if (fastMana.Count > 0)
                reasons.Add(
                    $"{fastMana.Count} of them are Permanent Fast Mana, which Bracket 3 allows none of "
                  + $"and Bracket 4 allows {BracketRules.Bracket4MaxFastManaGameChangers} of: "
                  + $"{string.Join(", ", fastMana)}.");
        }

        if (hasMld)
            reasons.Add(
                "Mass land denial is forbidden through Bracket 4, so it forces Bracket 5.");

        if (extraTurns > BracketRules.MaxFlatExtraTurnEffects)
            reasons.Add($"{extraTurns} extra-turn spells — more than the one a deck below Bracket 4 may run.");
        else if (extraTurns > 0)
            reasons.Add($"{extraTurns} extra-turn spell.");

        if (reasons.Count == 0)
            reasons.Add("No Game Changers, mass land denial, or extra-turn spells detected.");

        reasons.Add("Estimate only: two-card infinite combos are not detected (no combo database).");
        reasons.Add(BracketRules.FloorNote);

        return new DeckBracket(
            Level:             level,
            Label:             label,
            GameChangerCount:  gameChangers.Count,
            GameChangersFound: gameChangers,
            HasMassLandDenial: hasMld,
            HasExtraTurns:     extraTurns > 0,
            Reasons:           reasons);
    }
}
