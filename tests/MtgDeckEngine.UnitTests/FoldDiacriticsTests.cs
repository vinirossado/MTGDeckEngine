using MtgDeckEngine.Core;
using Xunit;

namespace MtgDeckEngine.UnitTests;

public class FoldDiacriticsTests
{
    [Theory]
    // Every one of these is a printed card name with an accent, and the second
    // column is what someone pasting a decklist actually types.
    [InlineData("Palantír of Orthanc", "Palantir of Orthanc")]
    [InlineData("Juzám Djinn", "Juzam Djinn")]
    [InlineData("Lim-Dûl's Vault", "Lim-Dul's Vault")]
    [InlineData("Márton Stromgald", "Marton Stromgald")]
    [InlineData("Jötun Grunt", "Jotun Grunt")]
    public void An_accented_name_folds_to_the_typed_one(string printed, string typed)
        => Assert.Equal(typed, MtgVocab.FoldDiacritics(printed));

    [Theory]
    [InlineData("Sol Ring")]
    [InlineData("Lion's Eye Diamond")]
    [InlineData("Fire // Ice")]
    [InlineData("")]
    public void A_name_with_no_accent_is_unchanged(string name)
        => Assert.Equal(name, MtgVocab.FoldDiacritics(name));

    [Fact]
    public void Folding_is_idempotent()
        // It runs on both sides of a lookup — the index key and the query — so a
        // name that folds differently the second time would miss its own entry.
        => Assert.Equal(
            MtgVocab.FoldDiacritics("Juzám Djinn"),
            MtgVocab.FoldDiacritics(MtgVocab.FoldDiacritics("Juzám Djinn")));

    [Fact]
    public void Case_is_not_touched()
        // Case-insensitivity belongs to the dictionary's comparer. Folding here
        // too would hide which of the two actually matched.
        => Assert.Equal("Juzam DJINN", MtgVocab.FoldDiacritics("Juzám DJINN"));

    [Fact]
    public void A_letter_with_no_decomposition_survives()
        // Not every accent is a combining mark: ø and æ decompose to nothing,
        // so they pass through rather than becoming o and ae. Pinned because
        // the opposite would be a silent change to names that already work.
        => Assert.Equal("Ødegard", MtgVocab.FoldDiacritics("Ødegård"));
}
