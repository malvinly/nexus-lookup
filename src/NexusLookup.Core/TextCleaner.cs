using System.Net;
using System.Text.RegularExpressions;

namespace NexusLookup.Core;

/// <summary>
/// Turns the BBCode/HTML mix that Nexus stores for descriptions into readable plain text.
/// This is for readability only. The result is still text written by strangers.
/// </summary>
internal static class TextCleaner
{
    // NonBacktracking makes every pattern run in time proportional to the text length.
    // Descriptions are written by strangers, and with the default engine a description
    // full of unclosed tags could take very long to process.
    private const RegexOptions Options =
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.NonBacktracking;

    // Tags that are removed while their content is kept. Only known BBCode tags are
    // stripped, so ordinary bracketed text such as "[WIP]" or "[1.4]" survives.
    private const string FormattingTags =
        "b|i|u|s|size|color|font|center|left|right|quote|code|spoiler|list|heading|url|img|email|indent";

    public static string ToPlainText(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return "";
        }

        var text = raw.Replace("\r", "");

        // Nexus stores a line break as a newline followed by "<br />". Treat the pair as one break.
        text = Regex.Replace(text, @"\n?<br\s*/?>", "\n", Options);

        // Images have no text form. Remove them before links, so a linked image leaves just the link.
        // The content may not contain brackets, so an [img] that is never closed cannot swallow
        // the text up to some later [/img]. Its stray tag is removed further down instead.
        text = Regex.Replace(text, @"\[img[^\]]*\][^\[\]]*\[/img\]", "", Options);
        text = Regex.Replace(text, @"<img\b[^>]*>", "", Options);

        // Links keep both their text and their target: "text (url)".
        text = Regex.Replace(text, @"\[url=([^\]]+)\](.*?)\[/url\]", m => Link(m.Groups[2].Value, m.Groups[1].Value), Options);
        text = Regex.Replace(text, @"<a\b[^>]*\bhref=[""']([^""']*)[""'][^>]*>(.*?)</a>", m => Link(m.Groups[2].Value, m.Groups[1].Value), Options);
        text = Regex.Replace(text, @"\[youtube\](.*?)\[/youtube\]", "https://www.youtube.com/watch?v=$1", Options);

        text = Regex.Replace(text, @"\[\*\][ \t]*", "- ", Options);
        text = Regex.Replace(text, @"\[line\]", "----", Options);

        text = Regex.Replace(text, $@"\[/?(?:{FormattingTags})(?:=[^\]]*)?\]", "", Options);
        text = Regex.Replace(text, @"</?[a-z][^>]*>", "", Options);

        // Decode entities last, so an encoded "&lt;b&gt;" stays visible text instead of being stripped as a tag.
        text = WebUtility.HtmlDecode(text).Replace('\u00A0', ' ');

        text = DropControlCharacters(text);

        text = Regex.Replace(text, @"[ \t]+\n", "\n", Options);
        text = Regex.Replace(text, @"\n{3,}", "\n\n", Options);
        return text.Trim();
    }

    /// <summary>Plain text squeezed onto one line, for summaries and notes shown in lists.</summary>
    public static string ToSingleLine(string? raw) =>
        Regex.Replace(ToPlainText(raw), @"\s+", " ", Options);

    /// <summary>
    /// For short fields that are not markup: names, authors, versions, tags, file paths.
    /// Line breaks and tabs become a space and other control characters are dropped, so a
    /// name cannot carry terminal escape codes or fake extra output lines. Nothing else is
    /// touched: no trimming and no squeezing of spaces, because a file path must come back
    /// exactly as it is in the archive.
    /// </summary>
    public static string Label(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return "";
        }

        // U+2028 and U+2029 are Unicode's own line and paragraph separators. They are not
        // control characters, but some readers break lines on them.
        var oneLine = raw
            .Replace("\r\n", " ")
            .Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ')
            .Replace('\u2028', ' ').Replace('\u2029', ' ');

        return string.Concat(oneLine.Where(c => !char.IsControl(c)));
    }

    /// <summary>Drops control characters (terminal escape codes, for example) but keeps line breaks and tabs.</summary>
    private static string DropControlCharacters(string text) =>
        string.Concat(text.Where(c => !char.IsControl(c) || c is '\n' or '\t'));

    /// <summary>Cuts text to at most <paramref name="maxChars"/> characters and says whether it had to.</summary>
    public static (string Text, bool Truncated) Truncate(string text, int maxChars)
    {
        if (text.Length <= maxChars)
        {
            return (text, false);
        }

        // Do not cut an emoji or other two-unit character in half.
        var length = char.IsHighSurrogate(text[maxChars - 1]) ? maxChars - 1 : maxChars;
        return (text[..length].TrimEnd(), true);
    }

    private static string Link(string text, string url)
    {
        url = url.Trim().Trim('"', '\'');
        text = text.Trim();
        return text.Length == 0 || text == url ? url : $"{text} ({url})";
    }
}
