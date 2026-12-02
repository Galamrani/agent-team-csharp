using System.Text.RegularExpressions;

namespace AgentTeam.Common;

/// <summary>Small text and file helpers shared by every layer.</summary>
public static partial class Text
{
    /// <summary>"T1" → "t1". Used in branch, folder and agent names.</summary>
    public static string Slug(string taskId)
    {
        var slug = NonSlugCharacters().Replace(taskId.ToLowerInvariant(), "-").Trim('-');
        return slug.Length > 16 ? slug[..16] : slug;
    }

    public static bool IsNonEmptyFile(string path) => File.Exists(path) && new FileInfo(path).Length > 0;

    /// <summary>
    /// The first non-blank line of a file, without markdown decoration (#, *, &gt;) around it,
    /// so "**VERDICT: PASS**" reads as "VERDICT: PASS". Empty when the file does not exist.
    /// </summary>
    public static string FirstLine(string path)
    {
        if (!File.Exists(path)) return "";
        var line = File.ReadLines(path).Select(l => l.Replace("\r", "")).FirstOrDefault(l => l.Trim().Length > 0) ?? "";
        return TrailingDecoration().Replace(LeadingDecoration().Replace(line, ""), "");
    }

    /// <summary>Markdown bullet list, one line per item.</summary>
    public static string Bullets(IEnumerable<string>? items) => string.Join("\n", (items ?? []).Select(i => "- " + i));

    public static string Pad(string? value, int width)
    {
        value ??= "";
        return value.Length >= width ? value[..width] : value.PadRight(width);
    }

    public static string OneLine(string text) => text.Replace('\n', ' ').Trim();

    [GeneratedRegex("[^a-z0-9]+")] private static partial Regex NonSlugCharacters();
    [GeneratedRegex(@"^[#*>\s]+")] private static partial Regex LeadingDecoration();
    [GeneratedRegex(@"[*\s]+$")] private static partial Regex TrailingDecoration();
}
