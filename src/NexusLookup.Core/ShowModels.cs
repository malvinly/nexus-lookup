namespace NexusLookup.Core;

/// <summary>Asks for everything about one mod.</summary>
public sealed record ShowRequest
{
    public const int MaxDescriptionLimit = 100_000;
    public const int MaxFilesLimit = 500;

    /// <summary>The game's domain name, for example "kingdomcomedeliverance2".</summary>
    public required string GameDomain { get; init; }

    /// <summary>The number in the mod's URL.</summary>
    public required int ModId { get; init; }

    /// <summary>Descriptions can be very long. Anything past this many characters is cut off.</summary>
    public int MaxDescriptionChars { get; init; } = 4000;

    /// <summary>At most this many files are listed, current files first.</summary>
    public int MaxFiles { get; init; } = 20;

    internal ShowRequest Validated()
    {
        var game = Input.GameDomain(GameDomain)
            ?? throw new InvalidInputException("A game is required, for example kingdomcomedeliverance2.");

        Input.Range(ModId, 1, int.MaxValue, "mod id");
        Input.Range(MaxDescriptionChars, 1, MaxDescriptionLimit, "max-chars");
        Input.Range(MaxFiles, 0, MaxFilesLimit, "max-files");

        return this with { GameDomain = game };
    }
}

public sealed record ModDetails
{
    public required string GameDomain { get; init; }
    public required string GameName { get; init; }
    public required int GameId { get; init; }
    public required int ModId { get; init; }

    /// <summary>The mod's global ID. The REST v3 API uses the same value as its mod id.</summary>
    public required string Uid { get; init; }

    public required string Name { get; init; }
    public required string Summary { get; init; }
    public required string? Author { get; init; }
    public required string Uploader { get; init; }
    public required string Version { get; init; }
    public required string Status { get; init; }
    public required string Category { get; init; }
    public required bool AdultContent { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public required DateTimeOffset UpdatedAt { get; init; }
    public required int Downloads { get; init; }
    public required int Endorsements { get; init; }
    public required string Url { get; init; }
    public required IReadOnlyList<string> Tags { get; init; }

    /// <summary>The description as plain text, cut to the requested length.</summary>
    public required string Description { get; init; }

    /// <summary>The length of the whole plain-text description, before any cut.</summary>
    public required int DescriptionLength { get; init; }

    public required bool DescriptionTruncated { get; init; }

    /// <summary>Mods this mod needs. <see cref="RequirementCount"/> is the real total when the list is capped.</summary>
    public required IReadOnlyList<ModRequirement> Requirements { get; init; }
    public required int RequirementCount { get; init; }

    /// <summary>Names of the DLCs this mod needs.</summary>
    public required IReadOnlyList<string> DlcRequirements { get; init; }

    /// <summary>Mods that need this mod. <see cref="RequiredByCount"/> is the real total when the list is capped.</summary>
    public required IReadOnlyList<ModRequirement> RequiredBy { get; init; }
    public required int RequiredByCount { get; init; }

    /// <summary>The mod's files. <see cref="FileCount"/> is the real total when the list is capped.</summary>
    public required IReadOnlyList<ModFileInfo> Files { get; init; }
    public required int FileCount { get; init; }
}

/// <param name="Url">Null when the requirement is a mod for another game, whose domain is not known here.</param>
/// <param name="External">True when the requirement is not hosted on Nexus Mods.</param>
public sealed record ModRequirement(string Name, string? Url, string? Notes, bool External);

/// <param name="Uid">The file's global ID, kept for the phase 2 REST commands.</param>
/// <param name="Category">MAIN, UPDATE, OPTIONAL, MISCELLANEOUS, OLD_VERSION, ARCHIVED or REMOVED.</param>
/// <param name="FileName">The archive's file name as uploaded.</param>
public sealed record ModFileInfo(
    int FileId,
    string Uid,
    string Name,
    string Version,
    string Category,
    DateTimeOffset UploadedAt,
    long? SizeBytes,
    string FileName,
    string? Description,
    int Downloads);
