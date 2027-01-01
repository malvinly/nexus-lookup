namespace NexusLookup.Core;

/// <summary>Asks which dependencies one upload declares.</summary>
public sealed record FileDependenciesRequest
{
    /// <summary>The game's domain name, for example "stardewvalley".</summary>
    public required string GameDomain { get; init; }

    /// <summary>The upload's file ID, as "show" and "find-file" print it.</summary>
    public required int FileId { get; init; }

    internal FileDependenciesRequest Validated()
    {
        var game = Input.GameDomainInPath(GameDomain);
        Input.Range(FileId, 1, int.MaxValue, "file id");

        return this with { GameDomain = game };
    }
}

/// <summary>
/// One upload of a mod. The API does not say which mod an upload belongs to.
/// </summary>
/// <param name="Category">
/// MAIN, UPDATE, OPTIONAL, MISCELLANEOUS, OLD_VERSION, ARCHIVED, REMOVED or UNKNOWN: the same
/// words "show" and "find-file" use.
/// </param>
/// <param name="SecurityScanStatus">
/// Nexus's own scan result: "cleared", "pending", "quarantined" or "unverified".
/// </param>
public sealed record UploadInfo(
    string GameDomain,
    int FileId,
    string Name,
    string Version,
    string Category,
    DateTimeOffset UploadedAt,
    long SizeBytes,
    string SecurityScanStatus);

/// <param name="Dependencies">Every entry is required.</param>
/// <param name="DlcDependencies">Every entry is required.</param>
/// <param name="Caveats">
/// Warnings a reader must not miss, as plain sentences. An empty dependency list always
/// comes with one: the data exists only where someone filled it in.
/// </param>
public sealed record FileDependenciesResult(
    UploadInfo Upload,
    IReadOnlyList<FileDependency> Dependencies,
    IReadOnlyList<DlcDependency> DlcDependencies,
    IReadOnlyList<string> Caveats);

/// <param name="AnyOf">The ways to satisfy this dependency. One of them is enough.</param>
public sealed record FileDependency(IReadOnlyList<DependencyOption> AnyOf);

/// <summary>
/// One way to satisfy a dependency: an upload of another mod's file, within a range. The
/// range is set by uploads, not by version text.
/// </summary>
/// <param name="Status">The mod's status, or null when the API did not give one. See <see cref="ModStatus"/>.</param>
/// <param name="FileName">The name of the mod file the range is in: the chain of uploads that replace each other.</param>
/// <param name="From">The oldest upload that is accepted.</param>
/// <param name="Through">The newest upload that is accepted, or null when every later one is.</param>
public sealed record DependencyOption(
    string ModName,
    int ModId,
    string GameDomain,
    string ModUrl,
    string? Status,
    bool? AdultContent,
    string FileName,
    UploadRef From,
    UploadRef? Through);

public sealed record UploadRef(int FileId, string Name, string Version);

/// <param name="AnyOf">Names of the DLCs that satisfy this dependency. One of them is enough.</param>
public sealed record DlcDependency(IReadOnlyList<string> AnyOf);
