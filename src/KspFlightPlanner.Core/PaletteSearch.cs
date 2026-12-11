namespace KspFlightPlanner.Core;

/// <summary>
/// The Ctrl+K palette's matching (docs/UI-OVERHAUL.md phase 7): every typed word must be found in the title or kind;
/// a title starting with it beats a word in it starting with it, which beats it anywhere; letters in order
/// ("trp" → "Transfer Planner") come last.
/// </summary>
public static class PaletteSearch
{
    /// <summary>The items matching <paramref name="query"/>, best first (all of them, in order, for an empty query).</summary>
    public static IReadOnlyList<T> Rank<T>(string query, IEnumerable<T> items, Func<T, string> title, Func<T, string> kind, int max = 50)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return items.Take(max).ToList();
        return items
            .Select((item, index) => (item, index, score: Score(words, title(item), kind(item))))
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score).ThenBy(x => title(x.item).Length).ThenBy(x => x.index)
            .Take(max)
            .Select(x => x.item)
            .ToList();
    }

    /// <summary>0 when some word doesn't match; more for better matches.</summary>
    public static int Score(IReadOnlyList<string> words, string title, string kind)
    {
        var total = 0;
        foreach (var word in words)
        {
            var best = Math.Max(Match(word, title), Match(word, kind) / 2);
            if (best == 0) return 0;
            total += best;
        }
        return total;
    }

    private static int Match(string word, string text)
    {
        if (text.StartsWith(word, StringComparison.CurrentCultureIgnoreCase)) return 100;
        var at = text.IndexOf(word, StringComparison.CurrentCultureIgnoreCase);
        if (at > 0 && !char.IsLetterOrDigit(text[at - 1])) return 80; // a word in it starts with it
        if (at > 0) return 50;
        if (!InOrder(word, text)) return 0;
        // Letters in order from the start ("trp" → Transfer Planner) beat ones picked from the middle.
        return char.ToUpperInvariant(text[0]) == char.ToUpperInvariant(word[0]) ? 30 : 20;
    }

    private static bool InOrder(string word, string text)
    {
        var i = 0;
        foreach (var c in text)
            if (i < word.Length && char.ToUpperInvariant(c) == char.ToUpperInvariant(word[i])) i++;
        return i == word.Length;
    }
}
