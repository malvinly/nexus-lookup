namespace NexusLookup.Core;

/// <summary>Asks which mods ship a file with a given name or path inside their archives.</summary>
public sealed record FindFileRequest
{
    /// <summary>The API silently returns at most 80 files per call.</summary>
    public const int MaxLimit = 80;

    /// <summary>A deliberate cap on paging depth. This tool is for lookups, not for crawling.</summary>
    public const int MaxOffset = 1000;

    /// <summary>Shorter patterns match a huge share of all files and say nothing useful.</summary>
    public const int MinPatternLength = 3;

    /// <summary>
    /// Part of a file name ("rpg_param") or, when it contains a slash, part of a path
    /// ("Libs/Tables/rpg"). Matching is partial and ignores case.
    /// </summary>
    public required string Pattern { get; init; }

    /// <summary>The game's domain name. Null searches every game.</summary>
    public string? GameDomain { get; init; }

    /// <summary>How many matching files to fetch. They are then grouped by mod.</summary>
    public int Limit { get; init; } = MaxLimit;

    public int Offset { get; init; }

    internal FindFileRequest Validated()
    {
        // Archive listings use forward slashes, so accept Windows-style paths too.
        var pattern = Input.Clean(Pattern)?.Replace('\\', '/')
            ?? throw new InvalidInputException("A file name or path to look for is required.");

        if (pattern.Length < MinPatternLength)
        {
            throw new InvalidInputException($"The file name or path must be at least {MinPatternLength} characters long.");
        }

        if (pattern.Contains('*'))
        {
            throw new InvalidInputException("Remove '*' from the file name or path. Partial matching is already built in.");
        }

        Input.Range(Limit, 1, MaxLimit, "limit");
        Input.Range(Offset, 0, MaxOffset, "offset");

        return this with { Pattern = pattern, GameDomain = Input.GameDomain(GameDomain) };
    }
}

/// <param name="TotalFiles">How many files match in total. This counts files, not mods.</param>
/// <param name="Offset">How many matching files were skipped before the first returned one.</param>
/// <param name="FilesReturned">How many matching files this result holds, across all its mods.</param>
/// <param name="Caveats">
/// Plain sentences a reader needs in order not to over-read this result, for example that
/// an empty result proves little. Built here so every host shows the same warnings.
/// </param>
public sealed record FindFileResult(
    int TotalFiles, int Offset, int FilesReturned, IReadOnlyList<ModFileMatches> Mods, IReadOnlyList<string> Caveats);

/// <summary>
/// One mod and its matching files. When the mod could not be looked up, which happens for
/// hidden or removed mods, Name, Author, Downloads and AdultContent are null. Test Name to
/// tell: Author and AdultContent can also be null for a mod that was found. GameDomain and
/// Url are null only when the mod was not looked up and no game was given.
/// </summary>
public sealed record ModFileMatches(
    int GameId,
    string? GameDomain,
    int ModId,
    string? Name,
    string? Author,
    int? Downloads,
    bool? AdultContent,
    string? Url,
    IReadOnlyList<FileMatch> Files);

/// <param name="FileId">The uploaded archive this path is inside.</param>
/// <param name="Path">The path inside the archive.</param>
/// <param name="Category">
/// The upload's category as Nexus names it. MAIN, UPDATE, OPTIONAL and MISCELLANEOUS are
/// current; OLD_VERSION, ARCHIVED and REMOVED are not. Null when the upload could not be
/// looked up, so it is not known whether it is current.
/// </param>
public sealed record FileMatch(int FileId, string Path, long SizeBytes, string? Category);
