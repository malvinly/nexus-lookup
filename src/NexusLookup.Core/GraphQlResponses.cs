namespace NexusLookup.Core;

// The shapes of the GraphQL responses, one record per thing we ask for. They mirror the
// API's field names and exist only to be deserialized, then mapped to the public result
// types. A non-nullable property here means "the API must send this": if it does not,
// deserialization fails and the caller gets an ApiException (see NexusGraphQlClient).

internal sealed record Page<T>(int TotalCount, List<T> Nodes);

internal sealed record GameRef(string DomainName);

// search
internal sealed record SearchData(Page<SearchMod> Mods);

internal sealed record SearchMod(
    int ModId,
    string Name,
    string? Author,
    string Summary,
    string Version,
    DateTimeOffset UpdatedAt,
    int Downloads,
    int Endorsements,
    bool? AdultContent,
    GameRef Game);
