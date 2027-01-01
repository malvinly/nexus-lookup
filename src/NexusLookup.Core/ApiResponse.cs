namespace NexusLookup.Core;

/// <summary>Reading parts of an HTTP response that both API clients need.</summary>
internal static class ApiResponse
{
    /// <summary>Retry-After is either a number of seconds or a date. Both become a wait time.</summary>
    public static TimeSpan? ReadRetryAfter(HttpResponseMessage response)
    {
        var retryAfter = response.Headers.RetryAfter;

        if (retryAfter?.Delta is { } delta)
        {
            return delta;
        }

        if (retryAfter?.Date is { } date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }

        return null;
    }

    public static string Shorten(string text) =>
        text.Length <= 300 ? text : text[..300] + "...";
}
