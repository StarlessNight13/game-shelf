using System.Text;
using System.Text.RegularExpressions;

namespace GameShelf.Core.Artwork;

/// <summary>Conservative title matching; an unresolved match always needs a user's choice.</summary>
public static partial class ArtworkMatcher
{
    public static ArtworkGame? Match(string title, IReadOnlyList<ArtworkGame> games)
    {
        var normalized = Normalize(title);
        var unique = games.DistinctBy(game => game.Id)
            .Select(game => (Game: game, Normalized: Normalize(game.Name))).ToArray();
        ArtworkGame? exactMatch = null;
        var exactCount = 0;
        for (var i = 0; i < unique.Length; i++)
        {
            if (unique[i].Normalized != normalized) continue;
            exactMatch = unique[i].Game;
            if (++exactCount > 1) return null;
        }
        if (exactCount == 1) return exactMatch;
        var targetDistinctions = Distinctions(normalized);
        var ranked = unique.Where(item => Distinctions(item.Normalized) == targetDistinctions)
            .Select(item => (Game: item.Game, Score: Similarity(normalized, item.Normalized)))
            .OrderByDescending(item => item.Score).ThenBy(item => item.Game.Id).ToArray();
        return ranked.Length > 0 && ranked[0].Score >= 0.92
            && (ranked.Length == 1 || ranked[0].Score - ranked[1].Score >= 0.10) ? ranked[0].Game : null;
    }

    public static IEnumerable<ArtworkCandidate> Rank(IEnumerable<ArtworkCandidate> candidates) => candidates
        .Where(candidate => candidate.Id > 0 && candidate.Width > 0 && candidate.Width < candidate.Height
            && candidate.Height <= 4096 && candidate.Width <= 4096)
        .OrderBy(candidate => Math.Abs((double)candidate.Width / candidate.Height - 294.0 / 442))
        .ThenByDescending(candidate => candidate.Score)
        .ThenByDescending(candidate => (long)candidate.Width * candidate.Height).ThenBy(candidate => candidate.Id);

    public static string Normalize(string title) => string.Join(' ', Words().Matches(title.Replace("™", "").Replace("®", "")
        .Normalize(NormalizationForm.FormKC).ToLowerInvariant()).Select(match => match.Value));

    // Roman numerals, sequel numbers and edition qualifiers are identities, not spelling noise.
    private static string Distinctions(string title) => string.Join(' ', title.Split(' ').Where(word =>
        word.Any(char.IsDigit) || word is "i" or "ii" or "iii" or "iv" or "v" or "vi" or "vii" or "viii" or "ix" or "x"
            or "edition" or "deluxe" or "ultimate" or "definitive" or "remastered" or "remake" or "goty" or "complete" or "anniversary"
            or "gold" or "special" or "enhanced" or "collectors" or "directors" or "cut" or "year"));

    private static double Similarity(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) previous[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1),
                    previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (previous, current) = (current, previous);
        }
        return 1 - (double)previous[b.Length] / Math.Max(a.Length, b.Length);
    }
    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex Words();
}
