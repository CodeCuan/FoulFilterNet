using FoulFilterNet.Domain;

namespace FoulFilterNet.Web.Flags;

/// <summary>Finds the Bad Words List's own name for a word the user typed.</summary>
public static class FlagPhrases
{
    /// <summary>
    /// The longest entry in <paramref name="typed"/>, the earliest of equals, or null
    /// when none is on the list. It has to be the list's spelling because that is
    /// what a Hit carries, and the evaluator pairs a mark with a Hit by phrase; and the
    /// longest because that is the one <see cref="PhraseMatcher"/> reports.
    /// </summary>
    public static string? Resolve(string? typed, BadWordsList list)
    {
        ArgumentNullException.ThrowIfNull(list);

        var tokens = Tokenizer.Tokenize(typed);
        for (var size = Math.Min(BadWordsList.MaxPhraseWords, tokens.Count); size > 0; size--)
        {
            for (var start = 0; start + size <= tokens.Count; start++)
            {
                var phrase = string.Join(' ', tokens.Skip(start).Take(size));
                if (list.Contains(phrase))
                {
                    return phrase;
                }
            }
        }

        return null;
    }
}
