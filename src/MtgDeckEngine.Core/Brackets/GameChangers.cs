namespace MtgDeckEngine.Core.Brackets;

/// <summary>
/// The five buckets WotC sorts Game Changers into, introduced by the
/// 14 December 2026 brackets update.
///
/// The categories are not cosmetic: two bracket rules key on
/// <see cref="PermanentFastMana"/> specifically — Bracket 3 allows no fast-mana
/// Game Changer at all, and Bracket 4 allows at most three of its six. Counting
/// Game Changers without knowing which are fast mana cannot evaluate either.
/// </summary>
public enum GameChangerCategory
{
    Disruption,
    Tutors,
    ResourceAdvantage,
    PermanentFastMana,
    ComboPieces,
}

/// <summary>
/// WotC's Game Changers list, categorised. Current as of the 14 December 2026
/// brackets update (59 cards: 17 Disruption, 15 Tutors, 11 Resource Advantage,
/// 12 Permanent Fast Mana, 4 Combo Pieces).
///
/// <b>This table is not the source of truth for membership.</b> Scryfall
/// publishes a per-card <c>game_changer</c> flag that tracks WotC's revisions on
/// its own, and the ingestion already reads it into
/// <c>mtg:isGameChanger</c> — so whether a card is a Game Changer should always
/// come from the card data. Verified on 2026-12-19: Scryfall's
/// <c>is:gamechanger</c> returns exactly these 59 names, no additions and no
/// omissions.
///
/// What Scryfall does <i>not</i> publish is the category, which is why this
/// table exists at all. It doubles as the membership fallback for the name-only
/// local evaluator, which has no card data to read a flag from.
///
/// The predecessor of this table was a hand-maintained copy of the whole list,
/// and it had drifted badly: it still carried Coalition Victory and Panoptic
/// Mirror (since removed) while missing ten cards added over 2025–2026,
/// including Mox Opal and Mana Drain. A curated mirror of an upstream list goes
/// stale silently; keeping only the part upstream does not publish is what keeps
/// that from happening again.
/// </summary>
public static class GameChangers
{
    private static readonly Dictionary<string, GameChangerCategory> Table =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // Disruption (17)
            ["Aura Shards"] = GameChangerCategory.Disruption,
            ["Braids, Cabal Minion"] = GameChangerCategory.Disruption,
            ["Cyclonic Rift"] = GameChangerCategory.Disruption,
            ["Drannith Magistrate"] = GameChangerCategory.Disruption,
            ["Farewell"] = GameChangerCategory.Disruption,
            ["Fierce Guardianship"] = GameChangerCategory.Disruption,
            ["Force of Will"] = GameChangerCategory.Disruption,
            ["Glacial Chasm"] = GameChangerCategory.Disruption,
            ["Grand Arbiter Augustin IV"] = GameChangerCategory.Disruption,
            ["Humility"] = GameChangerCategory.Disruption,
            ["Narset, Parter of Veils"] = GameChangerCategory.Disruption,
            ["Notion Thief"] = GameChangerCategory.Disruption,
            ["Opposition Agent"] = GameChangerCategory.Disruption,
            ["Orcish Bowmasters"] = GameChangerCategory.Disruption,
            ["Teferi's Protection"] = GameChangerCategory.Disruption,
            ["Tergrid, God of Fright"] = GameChangerCategory.Disruption,
            ["The Tabernacle at Pendrell Vale"] = GameChangerCategory.Disruption,

            // Tutors (15)
            ["Crop Rotation"] = GameChangerCategory.Tutors,
            ["Demonic Consultation"] = GameChangerCategory.Tutors,
            ["Demonic Tutor"] = GameChangerCategory.Tutors,
            ["Enlightened Tutor"] = GameChangerCategory.Tutors,
            ["Entomb"] = GameChangerCategory.Tutors,
            ["Gamble"] = GameChangerCategory.Tutors,
            ["Gifts Ungiven"] = GameChangerCategory.Tutors,
            ["Imperial Seal"] = GameChangerCategory.Tutors,
            ["Intuition"] = GameChangerCategory.Tutors,
            ["Mystical Tutor"] = GameChangerCategory.Tutors,
            ["Natural Order"] = GameChangerCategory.Tutors,
            ["Survival of the Fittest"] = GameChangerCategory.Tutors,
            ["Tainted Pact"] = GameChangerCategory.Tutors,
            ["Vampiric Tutor"] = GameChangerCategory.Tutors,
            ["Worldly Tutor"] = GameChangerCategory.Tutors,

            // Resource Advantage (11)
            ["Bolas's Citadel"] = GameChangerCategory.ResourceAdvantage,
            ["Field of the Dead"] = GameChangerCategory.ResourceAdvantage,
            ["Griselbrand"] = GameChangerCategory.ResourceAdvantage,
            ["Jeska's Will"] = GameChangerCategory.ResourceAdvantage,
            ["Mana Drain"] = GameChangerCategory.ResourceAdvantage,
            ["Necropotence"] = GameChangerCategory.ResourceAdvantage,
            ["Rhystic Study"] = GameChangerCategory.ResourceAdvantage,
            ["Seedborn Muse"] = GameChangerCategory.ResourceAdvantage,
            ["Smothering Tithe"] = GameChangerCategory.ResourceAdvantage,
            ["Sylvan Primordial"] = GameChangerCategory.ResourceAdvantage,
            ["The One Ring"] = GameChangerCategory.ResourceAdvantage,

            // Permanent Fast Mana (12)
            ["Ancient Tomb"] = GameChangerCategory.PermanentFastMana,
            ["Chrome Mox"] = GameChangerCategory.PermanentFastMana,
            ["Gaea's Cradle"] = GameChangerCategory.PermanentFastMana,
            ["Gemstone Caverns"] = GameChangerCategory.PermanentFastMana,
            ["Grim Monolith"] = GameChangerCategory.PermanentFastMana,
            ["Lion's Eye Diamond"] = GameChangerCategory.PermanentFastMana,
            ["Mana Vault"] = GameChangerCategory.PermanentFastMana,
            ["Mishra's Workshop"] = GameChangerCategory.PermanentFastMana,
            ["Mox Amber"] = GameChangerCategory.PermanentFastMana,
            ["Mox Diamond"] = GameChangerCategory.PermanentFastMana,
            ["Mox Opal"] = GameChangerCategory.PermanentFastMana,
            ["Serra's Sanctum"] = GameChangerCategory.PermanentFastMana,

            // Combo Pieces (4)
            ["Ad Nauseam"] = GameChangerCategory.ComboPieces,
            ["Displacer Kitten"] = GameChangerCategory.ComboPieces,
            ["Thassa's Oracle"] = GameChangerCategory.ComboPieces,
            ["Underworld Breach"] = GameChangerCategory.ComboPieces,
        };

    /// <summary>Every Game Changer name, as WotC prints it.</summary>
    public static IReadOnlyCollection<string> AllNames => Table.Keys;

    /// <summary>
    /// Membership fallback for callers holding nothing but card names. Prefer the
    /// card's own <c>IsGameChanger</c> flag, which comes from Scryfall and
    /// updates itself.
    /// </summary>
    public static bool IsGameChanger(string cardName) => CategoryOf(cardName) is not null;

    /// <summary>
    /// Which bucket a Game Changer sits in, or null when it is not one. A card
    /// can serve more than one function — Tainted Pact is both a tutor and a
    /// combo piece — but WotC files each under exactly one heading, and these
    /// are those headings.
    /// </summary>
    public static GameChangerCategory? CategoryOf(string cardName)
    {
        if (string.IsNullOrWhiteSpace(cardName)) return null;
        var trimmed = cardName.Trim();
        if (Table.TryGetValue(trimmed, out var direct)) return direct;

        // Fall back to the front face, for exporters that write "Front // Back".
        // Checked second so a card named exactly like another's front face keeps
        // its own categorisation.
        var split = trimmed.IndexOf(" // ", StringComparison.Ordinal);
        return split > 0 && Table.TryGetValue(trimmed[..split], out var front) ? front : null;
    }

    /// <summary>
    /// Whether this card is one of the twelve Permanent Fast Mana Game Changers.
    /// Bracket 3 permits none of them and Bracket 4 permits three, so this is the
    /// one category that changes a bracket verdict on its own.
    /// </summary>
    public static bool IsPermanentFastMana(string cardName)
        => CategoryOf(cardName) == GameChangerCategory.PermanentFastMana;
}
