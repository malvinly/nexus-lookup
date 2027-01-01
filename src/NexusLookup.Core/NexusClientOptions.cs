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
}
