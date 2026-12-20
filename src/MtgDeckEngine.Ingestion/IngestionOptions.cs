namespace MtgDeckEngine.Ingestion;

public sealed class IngestionOptions
{
    public const string SectionName = "Ingestion";

    /// <summary>Commander slugs to ingest from EDHREC.</summary>
    public string[] Commanders { get; set; } = ["xyris-the-writhing-storm"];

    /// <summary>Skip running ingestion at startup (e.g. for unit tests).</summary>
    public bool DisableStartupRun { get; set; }

    /// <summary>Inter-card delay for Scryfall lookups in ms.</summary>
    public int ScryfallDelayMs { get; set; } = 100;

    /// <summary>Max cards to resolve per commander (cap for Phase 1).</summary>
    /// <summary>
    /// How many of EDHREC's cards to ingest per commander, highest inclusion
    /// first.
    ///
    /// 400 rather than 250 because EDHREC's pages run past 250 for anything
    /// popular — Xyris 297, Kefka 295, Atraxa 288 — and the tail was being
    /// discarded. It matters more than it looks: the pool is also what Commander
    /// Spellbook is asked to find combos in, so a truncated pool silently loses
    /// combos. Niche commanders have fewer cards than this and are unaffected
    /// (Omarthis has 251 in total).
    /// </summary>
    public int MaxCardsPerCommander { get; set; } = 400;

    /// <summary>
    /// Enable EDHTop16 tournament data ingestion.
    ///
    /// <b>Off by default, and that is the fix rather than a regression.</b> Its
    /// production GraphQL endpoint accepts only persisted queries, so every
    /// plain-text request is refused — the flag defaulted to true for months
    /// while failing on every run, and the failure was swallowed into a warning.
    /// A setting that is on and cannot work is worse than one that is off and
    /// says why.
    ///
    /// Turning it on is still correct the moment access exists; the client is
    /// unchanged and will throw
    /// <see cref="Http.EdhTop16UnavailableException"/> with what to do until
    /// then. Tournament data meanwhile comes from TopDeck.gg, which sponsors
    /// EDHTop16 and is the same upstream one hop earlier.
    /// </summary>
    public bool EnableEdhTop16 { get; set; }

    /// <summary>Max tournament entries per commander to ingest from EDHTop16.</summary>
    public int MaxTournamentEntriesPerCommander { get; set; } = 100;

    /// <summary>Enable TopDeck.gg multi-format tournament ingestion (Phase 3).</summary>
    public bool EnableTopDeck { get; set; }

    /// <summary>
    /// When true, the worker stops the host after ingestion completes — used
    /// by the k8s CronJob so the container exits cleanly instead of staying
    /// up as an API. Default false (API stays up after ingest).
    /// </summary>
    public bool RunOnce { get; set; }
}
