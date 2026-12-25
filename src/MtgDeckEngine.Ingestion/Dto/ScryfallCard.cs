using System.Text.Json.Serialization;

namespace MtgDeckEngine.Ingestion.Dto;

public sealed class ScryfallCard
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("oracle_id")] public string? OracleId { get; set; }
    [JsonPropertyName("colors")] public List<string>? Colors { get; set; }
    [JsonPropertyName("color_identity")] public List<string>? ColorIdentity { get; set; }
    [JsonPropertyName("type_line")] public string? TypeLine { get; set; }
    [JsonPropertyName("oracle_text")] public string? OracleText { get; set; }
    [JsonPropertyName("prices")] public ScryfallPrices? Prices { get; set; }
    [JsonPropertyName("legalities")] public Dictionary<string, string>? Legalities { get; set; }
    [JsonPropertyName("image_uris")] public ScryfallImageUris? ImageUris { get; set; }

    /// <summary>
    /// The halves of a double-faced card. Present exactly when <c>image_uris</c>
    /// and <c>oracle_text</c> are not: Scryfall puts those on the faces instead,
    /// so a reader that only looks at the top level sees a card with no picture
    /// and no rules text.
    /// </summary>
    [JsonPropertyName("card_faces")] public List<ScryfallCardFace>? CardFaces { get; set; }

    // Printing-level fields. The bulk "default_cards" feed carries one arbitrary
    // printing per card, and some of them are not purchasable products (gold-
    // bordered World Championship decks, oversized memorabilia, digital-only
    // printings). Those carry all-null prices, so picking one makes an expensive
    // card look free. See PricePreference in ScryfallBulkCache.
    // WotC's official Commander "Game Changer" flag, published per card by
    // Scryfall. Reading it here keeps the list current automatically instead of
    // relying on a curated copy that silently goes stale.
    [JsonPropertyName("game_changer")] public bool GameChanger { get; set; }

    [JsonPropertyName("digital")] public bool Digital { get; set; }
    [JsonPropertyName("set_type")] public string? SetType { get; set; }
    [JsonPropertyName("border_color")] public string? BorderColor { get; set; }
    [JsonPropertyName("games")] public List<string>? Games { get; set; }
    [JsonPropertyName("set")] public string? Set { get; set; }
    [JsonPropertyName("layout")] public string? Layout { get; set; }
    [JsonPropertyName("released_at")] public string? ReleasedAt { get; set; }

    /// <summary>Converted mana cost / mana value.</summary>
    [JsonPropertyName("cmc")] public decimal? Cmc { get; set; }

    /// <summary>
    /// On WotC's Reserved List, which means it will never be reprinted. The
    /// budget answer to a Reserved List card is therefore never "wait for a
    /// reprint" — it is a replacement. Four of the five most expensive cards in
    /// a typical old colourless list are on it.
    /// </summary>
    [JsonPropertyName("reserved")] public bool Reserved { get; set; }

    /// <summary>
    /// Earliest release date across every printing of this card, not the release
    /// of the printing this object happens to represent.
    ///
    /// These differ for any reprint, and the difference is the whole question
    /// when asking "what has been printed since my list stopped": the chosen
    /// printing of a 1994 card can carry a 2025 date because that is when its
    /// cheapest reprint shipped. Populated by the bulk cache at load time, where
    /// every printing of the card is in hand; null when read outside that path.
    /// </summary>
    [JsonIgnore] public DateOnly? FirstReleasedAt { get; set; }

    /// <summary>Release date of this printing, parsed; null when unparseable.</summary>
    public DateOnly? PrintingReleasedAt
        => DateOnly.TryParse(ReleasedAt, System.Globalization.CultureInfo.InvariantCulture,
               System.Globalization.DateTimeStyles.None, out var d) ? d : null;

    /// <summary>
    /// Whether Commander bans this card. Distinct from "not legal": a card can
    /// be unlisted (not in the legalities map at all) without being banned, and
    /// conflating the two reports every unknown card as a forced cut.
    /// </summary>
    /// <summary>
    /// Whether this is a real card someone can put in a deck. Scryfall's card
    /// objects also cover things that are not: sticker sheets, attractions, art
    /// series, tokens, emblems and the Un-set "funny" products. Several of those
    /// come back with <c>commander: legal</c>, so legality alone does not filter
    /// them — the Unfinity sticker "Happy Dead Squirrel" was ranked as the best
    /// replacement for a Mox on exactly that basis.
    /// </summary>
    public bool IsPlayableCard
        => !string.Equals(SetType, "funny", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(TypeLine, "Stickers", StringComparison.OrdinalIgnoreCase)
        && Layout is not ("art_series" or "token" or "double_faced_token"
                          or "emblem" or "sticker" or "augment" or "host"
                          or "scheme" or "planar" or "vanguard");

    /// <summary>
    /// The card's picture: its own, or its front face's.
    ///
    /// Front face, not both, because one image is what a list renders — and the
    /// front is the half the card is named and slugged for everywhere else.
    /// </summary>
    public string? BestImageUrl
        => ImageUris?.Normal ?? ImageUris?.Large ?? ImageUris?.Small
        ?? CardFaces?.Select(f => f.ImageUris?.Normal ?? f.ImageUris?.Large ?? f.ImageUris?.Small)
                     .FirstOrDefault(u => !string.IsNullOrWhiteSpace(u));

    /// <summary>
    /// The card's rules text, with both faces' when it has faces.
    ///
    /// Both, not just the front, because every consumer of this asks what the
    /// card can <i>do</i>: a modal land on the back face really is a mana
    /// source, and omitting it reported zero mana output for every one. The
    /// cost is that a transforming creature reads as though it did both halves
    /// at once, which overstates it — acceptable for keyword classification,
    /// and not something to quote as fact about one card.
    /// </summary>
    public string? CombinedOracleText
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(OracleText)) return OracleText;
            var parts = (CardFaces ?? [])
                .Select(f => f.OracleText)
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .ToList();
            return parts.Count == 0 ? null : string.Join("\n//\n", parts);
        }
    }

    public bool IsCommanderBanned
        => Legalities is not null
        && Legalities.TryGetValue("commander", out var v)
        && string.Equals(v, "banned", StringComparison.OrdinalIgnoreCase);

    /// <summary>Cheapest known price for this printing, EUR preferred then USD.</summary>
    public decimal? BestPrice
    {
        get
        {
            if (decimal.TryParse(Prices?.Eur, System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out var e)) return e;
            if (decimal.TryParse(Prices?.Usd, System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out var u)) return u;
            return null;
        }
    }

    /// <summary>
    /// Whether this printing is a real paper product someone could buy. Gold-
    /// bordered and memorabilia sets are never priced; digital-only printings
    /// are priced in tickets, not currency.
    /// </summary>
    public bool IsPurchasablePaper
        => !Digital
        && !string.Equals(BorderColor, "gold", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(SetType, "memorabilia", StringComparison.OrdinalIgnoreCase)
        && (Games is null || Games.Count == 0 || Games.Contains("paper"));
}

public sealed class ScryfallCardFace
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("type_line")] public string? TypeLine { get; set; }
    [JsonPropertyName("oracle_text")] public string? OracleText { get; set; }
    [JsonPropertyName("image_uris")] public ScryfallImageUris? ImageUris { get; set; }
}

public sealed class ScryfallImageUris
{
    [JsonPropertyName("small")] public string? Small { get; set; }
    [JsonPropertyName("normal")] public string? Normal { get; set; }
    [JsonPropertyName("large")] public string? Large { get; set; }
    [JsonPropertyName("png")] public string? Png { get; set; }
    [JsonPropertyName("art_crop")] public string? ArtCrop { get; set; }
}

public sealed class ScryfallPrices
{
    [JsonPropertyName("eur")] public string? Eur { get; set; }
    [JsonPropertyName("usd")] public string? Usd { get; set; }
}

public sealed class ScryfallSearchPage
{
    [JsonPropertyName("data")] public List<ScryfallCard> Data { get; set; } = new();
    [JsonPropertyName("has_more")] public bool HasMore { get; set; }
    [JsonPropertyName("next_page")] public string? NextPage { get; set; }
}
