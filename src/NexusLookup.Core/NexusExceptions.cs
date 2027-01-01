namespace NexusLookup.Core;

/// <summary>
/// Base type for every failure Core expects. A host catches this one type and
/// switches on the concrete type to produce its own error format.
/// </summary>
public abstract class NexusException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>The request was rejected by Core's own validation, before anything was sent.</summary>
public sealed class InvalidInputException(string message) : NexusException(message);

/// <summary>The API said the game, mod or file does not exist.</summary>
public sealed class NotFoundException(string message) : NexusException(message);

/// <summary>
/// An operation that needs the user's personal API key was run without one, or the API did
/// not accept the key. The message never contains the key. The host adds how to set it.
/// </summary>
public sealed class ApiKeyException(string message) : NexusException(message);

/// <summary>The API answered HTTP 429. Core never retries; the host decides what to do.</summary>
public sealed class RateLimitedException(TimeSpan? retryAfter) : NexusException(
    retryAfter is { } wait
        ? $"Rate limited by the Nexus Mods API (HTTP 429). Retry after {(long)Math.Ceiling(wait.TotalSeconds)} seconds."
        : "Rate limited by the Nexus Mods API (HTTP 429). The response had no Retry-After value.")
{
    /// <summary>How long the API asked us to wait, or null when it did not say.</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

/// <summary>
/// Anything else that went wrong talking to the API: a network failure, a non-success
/// status, GraphQL errors in the response, or a response with an unexpected shape.
/// </summary>
public sealed class ApiException(string message, int? statusCode = null, Exception? innerException = null)
    : NexusException(message, innerException)
{
    /// <summary>The HTTP status code, when there was an HTTP response.</summary>
    public int? StatusCode { get; } = statusCode;
}
