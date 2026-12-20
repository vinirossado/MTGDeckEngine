using System.Text.RegularExpressions;
using MtgDeckEngine.Core.Brackets;
using Xunit;

namespace MtgDeckEngine.UnitTests;

/// <summary>
/// The bracket names the UI offers against the ones the API returns.
///
/// These had drifted and nobody noticed: the picker still said "Core",
/// "Upgraded", "Optimized" and "cEDH" while <c>BracketRules.Labels</c> had been
/// renamed to Battlecruiser, Clash, High-Power and Unlimited by WotC's
/// 14 December 2026 revision. The dropdown and the response disagreed about the
/// same number, which is the kind of thing a reader resolves by assuming one of
/// them is a different scale.
///
/// A frontend test cannot catch that — it would just restate its own constant.
/// So the check reads the TypeScript and compares it to the C# that is the
/// authority. It is the only place in the suite that crosses the language
/// boundary, and the only kind of bug that needs it.
/// </summary>
public class BracketLabelsMatchFrontendTests
{
    /// <summary>
    /// The picker's option list, as source. Read rather than imported because
    /// nothing else can: the two sides share no build.
    /// </summary>
    private static string PickerOptionsSource()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "frontend", "src", "app", "picker-options.ts"));

        Assert.True(File.Exists(path),
            $"expected the picker options at {path}; if the frontend moved, this test moves with it");

        return File.ReadAllText(path);
    }

    /// <summary>Every <c>{ value: N, label: 'N — Name' }</c> entry, in order.</summary>
    private static IReadOnlyList<(int Value, string Name)> FrontendBrackets()
    {
        var matches = Regex.Matches(
            PickerOptionsSource(),
            @"\{\s*value:\s*(\d+)\s*,\s*label:\s*'(\d+)\s*[—-]\s*([^']+)'\s*\}");

        return matches
            .Select(m => (Value: int.Parse(m.Groups[1].Value), Name: m.Groups[3].Value.Trim()))
            .ToList();
    }

    [Fact]
    public void The_picker_offers_every_bracket_the_rules_define()
    {
        // BracketRules.Labels is 1-based with an empty slot at 0.
        var expected = Enumerable.Range(1, BracketRules.MaxDerivable).ToList();

        Assert.Equal(expected, FrontendBrackets().Select(b => b.Value));
    }

    [Fact]
    public void Every_bracket_is_named_the_same_on_both_sides()
    {
        // The assertion the drift would have failed. If this breaks, the rename
        // happened on one side only — fix the TypeScript, not this test, unless
        // WotC renamed them again.
        foreach (var (value, name) in FrontendBrackets())
            Assert.Equal(BracketRules.Label(value), name);
    }

    [Fact]
    public void The_picker_keeps_an_any_bracket_entry()
    {
        // Not a bracket, but the default: without it the dropdown would force a
        // cap on a user who did not ask for one.
        Assert.Contains("value: null", PickerOptionsSource(), StringComparison.Ordinal);
    }
}
