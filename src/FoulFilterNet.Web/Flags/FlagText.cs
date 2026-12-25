namespace FoulFilterNet.Web.Flags;

/// <summary>Length caps for text that came from a web page or a user.</summary>
public static class FlagText
{
    public const int MaxTitleLength = 300;
    public const int MaxNoteLength = 2000;
    public const int MaxPhraseLength = 100;
    public const int MaxLabelLength = 200;

    /// <summary>At most <paramref name="length"/> characters, never half a surrogate pair.</summary>
    public static string Cap(string text, int length)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length <= length)
        {
            return text;
        }

        return text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
    }

    /// <summary>Trimmed and capped; null when there is nothing left.</summary>
    public static string? Optional(string? text, int length) =>
        string.IsNullOrWhiteSpace(text) ? null : Cap(text.Trim(), length);
}
