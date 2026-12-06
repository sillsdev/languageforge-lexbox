using System.Runtime.CompilerServices;
using System.Text.Json;
using MiniLcm.Culture;

namespace MiniLcm.Tests;

/// <summary>
/// The viewer highlights search matches itself (frontend/viewer/src/lib/utils/text-match.ts), so its matching
/// has to agree with the backend's. Both run the same fixture: here, and in text-match.fixture.test.ts (vitest).
/// "matches" is the backend's answer; "clientDiffers" marks a case where the viewer is known to disagree, and why.
/// </summary>
public class TextMatchFixtureTests
{
    public record Case(string Text, string Query, bool MatchDiacritics, bool Matches, string? ClientDiffers = null);

    private static string FixturePath([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(here)!, "../../../frontend/viewer/src/lib/utils/text-match.fixture.json"));

    public static IEnumerable<object[]> Cases() => JsonSerializer
        .Deserialize<Case[]>(File.ReadAllText(FixturePath()), new JsonSerializerOptions(JsonSerializerDefaults.Web))!
        .Select(c => new object[] { c });

    [Theory]
    [MemberData(nameof(Cases))]
    public void BackendMatcherAgreesWithFixture(Case c)
    {
        c.Text.ContainsDiacriticMatch(c.Query, c.MatchDiacritics).Should().Be(c.Matches,
            $"'{c.Text}' / '{c.Query}' (matchDiacritics: {c.MatchDiacritics})");
    }
}
