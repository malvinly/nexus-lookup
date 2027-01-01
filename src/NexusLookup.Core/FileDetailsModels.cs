namespace NexusLookup.Core;

/// <summary>Asks for the details of one upload: name, version, category, size and scan status.</summary>
public sealed record FileDetailsRequest
{
    /// <summary>The game's domain name, for example "stardewvalley".</summary>
    public required string GameDomain { get; init; }

    /// <summary>The upload's file ID, as "show" and "find-file" print it.</summary>
    public required int FileId { get; init; }

    internal FileDetailsRequest Validated()
    {
        var game = Input.GameDomainInPath(GameDomain);
        Input.Range(FileId, 1, int.MaxValue, "file id");

        return this with { GameDomain = game };
    }
}

/// <param name="Caveats">
/// Warnings a reader must not miss, as plain sentences: that the API does not say which mod
/// the upload belongs to, and anything about the upload itself that "download-link" would
/// also warn about.
/// </param>
public sealed record FileDetailsResult(UploadInfo Upload, IReadOnlyList<string> Caveats);
