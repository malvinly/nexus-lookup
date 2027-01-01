using System.Globalization;
using System.Text;
using NexusLookup.Core;

namespace NexusLookup.Cli;

/// <summary>
/// Turns Core's typed results into the compact text printed by default. Every list
/// result starts with a line stating the total, so "nothing matched" is never ambiguous.
/// </summary>
internal static class TextOutput
{
    public static string Search(SearchResult result)
    {
        var text = new StringBuilder();
        text.AppendLine(Showing(result.TotalCount, "match", "matches", result.Offset, result.Mods.Count, SearchRequest.MaxOffset));
        AppendCaveats(text, result.Caveats);

        foreach (var mod in result.Mods)
        {
            text.AppendLine();
            text.AppendLine($"[{mod.ModId}] {mod.Name}  (v{mod.Version}{By(mod.Author)}){Adult(mod.AdultContent)}");
            text.AppendLine($"    {Number(mod.Downloads)} downloads, {Number(mod.Endorsements)} endorsements, updated {Date(mod.UpdatedAt)}");
            if (mod.Summary.Length > 0)
            {
                text.AppendLine($"    {mod.Summary}");
            }

            text.AppendLine($"    {mod.Url}");
        }

        return text.ToString().TrimEnd();
    }

    public static string Mod(ModDetails mod)
    {
        var text = new StringBuilder();
        text.AppendLine($"{mod.Name}{Adult(mod.AdultContent)}");
        text.AppendLine(mod.Url);
        text.AppendLine();
        text.AppendLine($"Game:      {mod.GameName} ({mod.GameDomain})");
        text.AppendLine($"Mod ID:    {mod.ModId}");
        text.AppendLine($"Author:    {mod.Author ?? "(not given)"} (uploaded by {mod.Uploader})");
        text.AppendLine($"Version:   {mod.Version}");
        text.AppendLine($"Category:  {mod.Category}");
        text.AppendLine($"Status:    {mod.Status}");
        text.AppendLine($"Created:   {Date(mod.CreatedAt)}, updated {Date(mod.UpdatedAt)}");
        text.AppendLine($"Downloads: {Number(mod.Downloads)}, endorsements {Number(mod.Endorsements)}");
        text.AppendLine($"Tags:      {(mod.Tags.Count > 0 ? string.Join(", ", mod.Tags) : "(none)")}");

        text.AppendLine();
        text.AppendLine("Summary:");
        text.AppendLine(mod.Summary);

        text.AppendLine();
        text.AppendLine("Description:");
        text.AppendLine(mod.Description);
        if (mod.DescriptionTruncated)
        {
            text.AppendLine($"[Description truncated: showing {Number(mod.Description.Length)} of {Number(mod.DescriptionLength)} characters. Use --max-chars to see more.]");
        }

        text.AppendLine();
        text.AppendLine($"Requires{Count(mod.RequirementCount, mod.Requirements.Count)}:");
        AppendRequirements(text, mod.Requirements);

        if (mod.DlcRequirements.Count > 0)
        {
            text.AppendLine();
            text.AppendLine($"Requires DLC ({mod.DlcRequirements.Count}):");
            foreach (var dlc in mod.DlcRequirements)
            {
                text.AppendLine($"  - {dlc}");
            }
        }

        text.AppendLine();
        text.AppendLine($"Required by{Count(mod.RequiredByCount, mod.RequiredBy.Count)}:");
        AppendRequirements(text, mod.RequiredBy);

        text.AppendLine();
        text.AppendLine($"Files{Count(mod.FileCount, mod.Files.Count)}:");
        foreach (var file in mod.Files)
        {
            text.AppendLine($"  [{file.FileId}] {file.Name}  v{file.Version}, {file.Category}, {Date(file.UploadedAt)}, {Size(file.SizeBytes)}, {Number(file.Downloads)} downloads");
            text.AppendLine($"      {file.FileName}");
            if (file.Description is not null)
            {
                text.AppendLine($"      {file.Description}");
            }
        }

        if (mod.Files.Count < mod.FileCount)
        {
            text.AppendLine($"  [File list truncated: showing {mod.Files.Count} of {mod.FileCount}. Use --max-files to see more.]");
        }

        return text.ToString().TrimEnd();
    }

    public static string Files(FindFileResult result)
    {
        var text = new StringBuilder();
        text.AppendLine(Showing(result.TotalFiles, "matching file", "matching files", result.Offset, result.FilesReturned, FindFileRequest.MaxOffset));

        AppendCaveats(text, result.Caveats);

        if (result.Mods.Count > 0)
        {
            text.AppendLine($"The files shown are in {Number(result.Mods.Count)} mod(s).");
        }

        foreach (var mod in result.Mods)
        {
            var details = mod.Name is null
                ? "(name unavailable: the mod could not be looked up)"
                : $"{mod.Name}  ({(string.IsNullOrWhiteSpace(mod.Author) ? "" : $"by {mod.Author}, ")}{Number(mod.Downloads ?? 0)} downloads){Adult(mod.AdultContent ?? false)}{NotPublished(mod.Status)}";

            text.AppendLine();
            text.AppendLine($"[{mod.ModId}] {details}");
            text.AppendLine($"    {mod.Url ?? $"game ID {mod.GameId}"}");
            foreach (var file in mod.Files)
            {
                text.AppendLine($"    - {file.Path}  (file {file.FileId}, {file.Category ?? "category unknown"}, {Size(file.SizeBytes)})");
            }
        }

        return text.ToString().TrimEnd();
    }

    public static string Games(GamesResult result)
    {
        var text = new StringBuilder();
        text.AppendLine(Showing(result.TotalCount, "game", "games", 0, result.Games.Count, maxOffset: null));
        AppendCaveats(text, result.Caveats);

        foreach (var game in result.Games)
        {
            text.AppendLine();
            text.AppendLine(game.Name);
            text.AppendLine($"    domain: {game.DomainName}    id: {game.Id}    mods: {(game.ModCount is { } mods ? Number(mods) : "unknown")}");
        }

        return text.ToString().TrimEnd();
    }

    /// <summary>
    /// The first line of every list: the total, and which slice of it follows. When more
    /// remain, it says how to get them, and only suggests something the command accepts:
    /// <paramref name="maxOffset"/> is the command's paging cap, or null when the command
    /// has no --offset option at all.
    /// </summary>
    private static string Showing(int total, string singular, string plural, int offset, int shown, int? maxOffset)
    {
        var noun = total == 1 ? singular : plural;

        if (shown == 0)
        {
            return total == 0 ? $"0 {plural}." : $"{Number(total)} {noun}, none at offset {Number(offset)}.";
        }

        var last = offset + shown;
        var more = "";
        if (last < total)
        {
            more = maxOffset switch
            {
                null => $" Not all are shown: use a more specific name, or raise --limit (at most {GamesRequest.MaxLimit}).",
                { } max when last <= max => $" Use --offset {last} for more.",
                { } max when offset < max => $" Use --offset {max} for the last page that can be reached.",
                { } max => $" More remain, but paging stops at offset {max}. Narrow the search instead.",
            };
        }

        return $"{Number(total)} {noun}, showing {Number(offset + 1)}-{Number(last)}.{more}";
    }

    /// <summary>Core's warnings about a result, printed right under the total so they are not missed.</summary>
    private static void AppendCaveats(StringBuilder text, IReadOnlyList<string> caveats)
    {
        foreach (var caveat in caveats)
        {
            text.AppendLine($"Note: {caveat}");
        }
    }

    private static void AppendRequirements(StringBuilder text, IReadOnlyList<ModRequirement> requirements)
    {
        foreach (var requirement in requirements)
        {
            var external = requirement.External ? " (not on Nexus)" : "";
            text.AppendLine($"  - {requirement.Name}{external}  {requirement.Url ?? "(no link available)"}");
            if (requirement.Notes is not null)
            {
                text.AppendLine($"      {requirement.Notes}");
            }
        }
    }

    /// <summary>" (41, showing 20)" when a list is capped, " (3)" when it is complete.</summary>
    private static string Count(int total, int shown) =>
        shown < total ? $" ({Number(total)}, showing {shown})" : $" ({Number(total)})";

    private static string By(string? author) => string.IsNullOrWhiteSpace(author) ? "" : $", by {author}";

    private static string Adult(bool adult) => adult ? "  [ADULT]" : "";

    /// <summary>
    /// Marks a mod whose status is not published, for example "  [HIDDEN]". Core's caveats
    /// say what the mark means; ModStatus keeps the two in step.
    /// </summary>
    private static string NotPublished(string? status) =>
        status is null or ModStatus.Published ? "" : $"  [{(status.Length == 0 ? "STATUS UNKNOWN" : status.ToUpperInvariant())}]";

    // Invariant culture, so output looks the same on every machine.
    private static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string Date(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Size(long? bytes) => bytes switch
    {
        null => "size unknown",
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0.#} KB"),
        < 1024L * 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024):0.#} MB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024 * 1024):0.##} GB"),
    };
}
