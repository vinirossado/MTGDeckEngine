using System.Text.Json.Serialization;

namespace MtgDeckEngine.Ingestion.Dto;

/// <summary>
/// Request body for <c>POST /estimate-bracket</c>. Cards are identified by name;
/// the backend resolves them itself (including non-English names).
/// </summary>
public sealed class SpellbookBracketRequest
{
    [JsonPropertyName("commanders")] public List<SpellbookCardRef> Commanders { get; set; } = new();
    [JsonPropertyName("main")] public List<SpellbookCardRef> Main { get; set; } = new();
}

public sealed class SpellbookCardRef
{
    [JsonPropertyName("card")] public string Card { get; set; } = "";
    [JsonPropertyName("quantity")] public int Quantity { get; set; } = 1;
}

/// <summary>
/// Response of <c>POST /estimate-bracket</c>. The backend converts its snake_case
/// model to camelCase on the way out, so these names match the wire format.
/// </summary>
public sealed class SpellbookBracketResponse
{
    [JsonPropertyName("bracketTag")] public string? BracketTag { get; set; }
    [JsonPropertyName("cards")] public List<SpellbookCardResult> Cards { get; set; } = new();
    [JsonPropertyName("combos")] public List<SpellbookComboResult> Combos { get; set; } = new();
}

public sealed class SpellbookCardResult
{
    [JsonPropertyName("card")] public SpellbookCardInfo? Card { get; set; }
    [JsonPropertyName("banned")] public bool Banned { get; set; }
    [JsonPropertyName("gameChanger")] public bool GameChanger { get; set; }
    [JsonPropertyName("massLandDenial")] public bool MassLandDenial { get; set; }
    [JsonPropertyName("extraTurn")] public bool ExtraTurn { get; set; }
}

public sealed class SpellbookCardInfo
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("oracleId")] public string? OracleId { get; set; }
}

public sealed class SpellbookComboResult
{
    [JsonPropertyName("combo")] public SpellbookCombo? Combo { get; set; }
    [JsonPropertyName("relevant")] public bool Relevant { get; set; }
    [JsonPropertyName("definitelyTwoCard")] public bool DefinitelyTwoCard { get; set; }
    [JsonPropertyName("arguablyTwoCard")] public bool ArguablyTwoCard { get; set; }
    /// <summary>Roughly "how fast this combo wins"; 4+ is a cEDH-speed line.</summary>
    [JsonPropertyName("speed")] public int Speed { get; set; }
    [JsonPropertyName("lock")] public bool Lock { get; set; }
    [JsonPropertyName("skipTurns")] public bool SkipTurns { get; set; }
}

public sealed class SpellbookCombo
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("uses")] public List<SpellbookComboUse> Uses { get; set; } = new();
}

public sealed class SpellbookComboUse
{
    [JsonPropertyName("card")] public SpellbookCardInfo? Card { get; set; }
}

// ---- find-my-combos ----
//
// A different endpoint and a different shape from estimate-bracket. It answers
// "which combos does this card pool contain, and which is it one card away
// from" — the second half being the one a deck builder actually wants, because
// it names the single card that would unlock a line.

public sealed class SpellbookFindCombosResponse
{
    [JsonPropertyName("results")] public SpellbookFindCombosResults? Results { get; set; }
}

public sealed class SpellbookFindCombosResults
{
    /// <summary>Combos every piece of which is already in the pool.</summary>
    [JsonPropertyName("included")] public List<SpellbookVariant> Included { get; set; } = new();

    /// <summary>
    /// Combos missing at least one card. Spellbook does not promise exactly one
    /// is missing, so callers that want "one card away" must count the gap
    /// themselves against their own pool.
    /// </summary>
    [JsonPropertyName("almostIncluded")] public List<SpellbookVariant> AlmostIncluded { get; set; } = new();
}

public sealed class SpellbookVariant
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("uses")] public List<SpellbookComboUse> Uses { get; set; } = new();
    [JsonPropertyName("produces")] public List<SpellbookProduces> Produces { get; set; } = new();
    [JsonPropertyName("identity")] public string? Identity { get; set; }
    [JsonPropertyName("popularity")] public int? Popularity { get; set; }
    [JsonPropertyName("bracketTag")] public string? BracketTag { get; set; }
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("notablePrerequisites")] public string? NotablePrerequisites { get; set; }

    /// <summary>
    /// The prerequisites, or null when there are none.
    ///
    /// Spellbook writes the literal string "None" rather than leaving the field
    /// empty, so a plain emptiness check renders "None" to the reader as though
    /// it were a requirement.
    /// </summary>
    public string? PrerequisitesOrNull
    {
        get
        {
            var s = NotablePrerequisites?.Trim();
            return string.IsNullOrEmpty(s) || s.Equals("none", StringComparison.OrdinalIgnoreCase)
                ? null
                : s;
        }
    }

    public IEnumerable<string> CardNames =>
        Uses.Select(u => u.Card?.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!);

    public IEnumerable<string> FeatureNames =>
        Produces.Select(p => p.Feature?.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!);
}

public sealed class SpellbookProduces
{
    [JsonPropertyName("feature")] public SpellbookFeature? Feature { get; set; }
}

public sealed class SpellbookFeature
{
    [JsonPropertyName("id")] public int Id { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
}
