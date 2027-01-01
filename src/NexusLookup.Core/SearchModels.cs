namespace NexusLookup.Core;

/// <summary>
/// Where search phrases are looked for. The member names of this enum and of
/// <see cref="ModSort"/> are what users type (the CLI accepts them, in lower case, for
/// --match and --sort), so renaming one changes the command line. A new member must also
/// be handled in FilterBuilder.
/// </summary>
public enum MatchField
{
    Both,
    Title,
    Description,
}

/// <summary>What to order search results by. See the note on <see cref="MatchField"/> about the names.</summary>
public enum ModSort
{
    Relevance,
    Downloads,
    Endorsements,
    Updated,
    Created,
}

/// <summary>What to search for. Everything is optional, but at least one narrowing field must be set.</summary>
public sealed record SearchRequest
{
    /// <summary>The API silently returns at most 80 mods per call, whatever count is asked for.</summary>
    public const int MaxLimit = 80;

    /// <summary>A deliberate cap on paging depth. This tool is for lookups, not for crawling the catalog.</summary>
    public const int MaxOffset = 1000;

    public const int MaxPhrases = 10;

    /// <summary>Phrases are ORed together, so synonyms fit in one call. Within a phrase every word must match.</summary>
    public IReadOnlyList<string> Phrases { get; init; } = [];

    /// <summary>The game's domain name, for example "kingdomcomedeliverance2". Null searches all games.</summary>
    public string? GameDomain { get; init; }

    public MatchField Match { get; init; } = MatchField.Both;

    /// <summary>Part of the author's or uploader's name.</summary>
    public string? Author { get; init; }

    /// <summary>Part of the category name.</summary>
    public string? Category { get; init; }

    /// <summary>Part of a tag name.</summary>
    public string? Tag { get; init; }

    public DateTimeOffset? UpdatedSince { get; init; }

    public DateTimeOffset? CreatedSince { get; init; }

    public int? MinDownloads { get; init; }

    public int? MinEndorsements { get; init; }

    /// <summary>Null picks relevance when there are phrases, and downloads when there are none.</summary>
    public ModSort? Sort { get; init; }

    /// <summary>The order actually used. Relevance only means something when there is text to be relevant to.</summary>
    internal ModSort EffectiveSort => Sort ?? (Phrases.Count > 0 ? ModSort.Relevance : ModSort.Downloads);

    public int Limit { get; init; } = 20;

    public int Offset { get; init; }

    /// <summary>Adult mods are included by default, so an existence check does not miss anything.</summary>
    public bool ExcludeAdult { get; init; }

    /// <summary>Returns a cleaned-up copy, or throws <see cref="InvalidInputException"/>.</summary>
    internal SearchRequest Validated()
    {
        if (Phrases.Any(string.IsNullOrWhiteSpace))
        {
            // Dropping it instead would turn "search for this text" into "list everything".
            throw new InvalidInputException("A phrase was given but is empty. Leave it out or give it some text.");
        }

        var phrases = Phrases
            .Select(p => p.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (phrases.Count > MaxPhrases)
        {
            throw new InvalidInputException($"At most {MaxPhrases} phrases can be searched at once, but {phrases.Count} were given.");
        }

        if (phrases.FirstOrDefault(p => p.Contains('*')) is { } starred)
        {
            // The API adds wildcards itself. A literal '*' in the value would be searched for as text.
            // Same advice as Input.NoWildcard. Just removing the '*' is not always right: "kingdom*deliverance" would become text that matches nothing.
            throw new InvalidInputException($"'*' is not a wildcard in the phrase '{starred}'. Partial matching is already built in: give one part of the text, without the '*'.");
        }

        var cleaned = this with
        {
            Phrases = phrases,
            GameDomain = Input.GameDomain(GameDomain),
            Author = Input.Optional(Author, "author"),
            Category = Input.Optional(Category, "category"),
            Tag = Input.Optional(Tag, "tag"),
        };

        Input.NoWildcard(cleaned.Author, "author");
        Input.NoWildcard(cleaned.Category, "category");
        Input.NoWildcard(cleaned.Tag, "tag");

        // An enum can hold numbers that are not one of its names (a host can be handed "7" or
        // "title,description"). Such a value would build a filter with no phrases in it.
        if (!Enum.IsDefined(Match))
        {
            throw new InvalidInputException($"match must be one of: {Names<MatchField>()}.");
        }

        if (Sort is { } sort && !Enum.IsDefined(sort))
        {
            throw new InvalidInputException($"sort must be one of: {Names<ModSort>()}.");
        }

        if (phrases.Count == 0
            && cleaned.GameDomain is null
            && cleaned.Author is null
            && cleaned.Category is null
            && cleaned.Tag is null)
        {
            throw new InvalidInputException("Give at least one of: a phrase, a game, an author, a category or a tag.");
        }

        Input.Range(Limit, 1, MaxLimit, "limit");
        Input.Range(Offset, 0, MaxOffset, "offset");
        Input.NotNegative(MinDownloads, "min-downloads");
        Input.NotNegative(MinEndorsements, "min-endorsements");

        return cleaned;
    }

    /// <summary>An enum's names as the user types them: "both, title, description".</summary>
    private static string Names<T>() where T : struct, Enum =>
        string.Join(", ", Enum.GetNames<T>()).ToLowerInvariant();
}

/// <param name="TotalCount">How many mods match in total, which can be more than were returned.</param>
/// <param name="Offset">How many matches were skipped before the first returned mod.</param>
/// <param name="Caveats">
/// Plain sentences a reader needs in order not to over-read this result, for example that
/// an empty result is not proof that no such mod exists.
/// </param>
public sealed record SearchResult(
    int TotalCount, int Offset, IReadOnlyList<ModSummary> Mods, IReadOnlyList<string> Caveats);

public sealed record ModSummary(
    string GameDomain,
    int ModId,
    string Name,
    string? Author,
    string Summary,
    string Version,
    DateTimeOffset UpdatedAt,
    int Downloads,
    int Endorsements,
    bool AdultContent,
    string Url);
