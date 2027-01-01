namespace NexusLookup.Core;

/// <summary>
/// Settings the host (CLI today, maybe an MCP server later) passes in.
/// Core never reads environment variables or arguments itself.
/// </summary>
public sealed record NexusClientOptions
{
    /// <summary>Sent as the Application-Name header and in the User-Agent.</summary>
    public string ApplicationName { get; init; } = "nexus-lookup";

    /// <summary>Sent as the Application-Version header and in the User-Agent.</summary>
    public required string ApplicationVersion { get; init; }

    /// <summary>
    /// The user's personal API key, or null when the host has none. Only
    /// <see cref="NexusRestClient"/> sends it, and only to the REST v3 API. The operations
    /// that use GraphQL work without it.
    /// </summary>
    public string? ApiKey { get; init; }

    /// <summary>
    /// A record's generated ToString would print every property, the key included, and a
    /// record ends up in a log or an error message easily. This one only says whether a key is set.
    /// </summary>
    public override string ToString() =>
        $"NexusClientOptions {{ ApplicationName = {ApplicationName}, ApplicationVersion = {ApplicationVersion}, ApiKey = {(ApiKey is null ? "not set" : "set")} }}";
}
