namespace NexusLookup.Core;

// The shapes of the REST v3 responses, one record per thing we read. Like the GraphQL ones,
// they mirror the API's field names (snake_case there, see NexusRestClient) and exist only
// to be deserialized, then mapped to the public result types. A non-nullable property
// without a default means "the API must send this": if it does not, deserialization fails
// and the caller gets an ApiException.
//
// What is required follows the API's OpenAPI document (read on 2027-01-01): a property is
// nullable or has a default here exactly where the document does not list it as required
// or marks it nullable. IDs arrive as strings. The ones used as numbers are declared int,
// which the serializer settings allow.

/// <summary>Most v3 responses put their content in "data". The dependency ones do not.</summary>
internal sealed record RestData<T>(T Data);

/// <summary>A mod file: the chain of uploads that replace each other on a mod page.</summary>
internal sealed record RestModFile(string Name);

/// <summary>One upload, which v3 calls a mod file version. "GameScopedId" is the file ID shown on the site.</summary>
internal sealed record RestUpload(
    string Id,
    int GameScopedId,
    string Name,
    string Version,
    string Category,
    DateTimeOffset UploadedAt,
    string SecurityScanStatus,
    long SizeInBytes);

// deps
internal sealed record RestDependencies(
    List<RestDependencyDefinition> DependencyDefinitions,
    List<RestDlcDefinition> DlcDependencyDefinitions);

internal sealed record RestDependencyDefinition(List<RestDependencyRange> Ranges);

internal sealed record RestDependencyRange(RestTargetFile TargetModFile, RestUpload MinVersion, RestUpload? MaxVersion);

internal sealed record RestTargetFile(string Name, RestMod Mod);

internal sealed record RestMod(
    int GameScopedId,
    string Name,
    RestGame Game,
    string? Status = null,
    bool? AdultContent = null);

internal sealed record RestGame(string DomainName);

internal sealed record RestDlcDefinition(List<RestDlcTarget> DlcTargets);

internal sealed record RestDlcTarget(string Name);

// download-link
internal sealed record RestDownloadLinks(List<RestDownloadLink> Links, DateTimeOffset ExpiresAt);

internal sealed record RestDownloadLink(string Name, string Url);
