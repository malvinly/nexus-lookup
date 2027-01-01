using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NexusLookup.Core;

/// <summary>
/// The only class that talks to the Nexus Mods GraphQL v2 API. It sends one query,
/// turns every kind of failure into a <see cref="NexusException"/>, and deserializes
/// the "data" part of the response. It knows nothing about mods or games.
/// </summary>
public sealed class NexusGraphQlClient(HttpClient http, NexusClientOptions options)
{
    public static readonly Uri Endpoint = new("https://api.nexusmods.com/v2/graphql");

    // Web defaults give camelCase names and let numbers arrive as strings (the API sends
    // BigInt values such as file sizes that way). The two Respect* settings make a missing
    // or null field that our types say is required fail loudly, instead of leaving a null
    // in a non-nullable property. The API can change without warning, so we want to know.
    private static readonly JsonSerializerOptions ResponseJson = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>Runs one GraphQL query and returns its "data" object as <typeparamref name="T"/>.</summary>
    public async Task<T> QueryAsync<T>(string query, JsonObject? variables, CancellationToken cancellationToken)
    {
        var body = new JsonObject { ["query"] = query, ["variables"] = variables };

        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
        request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        request.Headers.Add("Application-Name", options.ApplicationName);
        request.Headers.Add("Application-Version", options.ApplicationVersion);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue(options.ApplicationName, options.ApplicationVersion));

        try
        {
            using var response = await http.SendAsync(request, cancellationToken);

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                throw new RateLimitedException(ReadRetryAfter(response));
            }

            var text = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new ApiException(
                    $"The Nexus Mods API returned HTTP {(int)response.StatusCode} {response.ReasonPhrase}: {Shorten(text)}",
                    (int)response.StatusCode);
            }

            return ReadData<T>(text);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiException($"Could not reach the Nexus Mods API: {ex.Message}", innerException: ex);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            // HttpClient reports its own timeout as a cancellation. If the caller did not
            // cancel, it was the timeout, which is an API failure rather than a user action.
            throw new ApiException("The Nexus Mods API did not answer in time.", innerException: ex);
        }
    }

    /// <summary>
    /// Pulls "data" out of a GraphQL response body. GraphQL reports most failures as
    /// HTTP 200 with an "errors" array, so that is checked first.
    /// </summary>
    private static T ReadData<T>(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new ApiException($"The Nexus Mods API returned an unexpected response: {Shorten(text)}");
            }

            if (root.TryGetProperty("errors", out var errors)
                && errors.ValueKind == JsonValueKind.Array
                && errors.GetArrayLength() > 0)
            {
                throw ToException(errors);
            }

            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            {
                throw new ApiException("The Nexus Mods API returned a response with no data.");
            }

            return data.Deserialize<T>(ResponseJson)
                ?? throw new ApiException("The Nexus Mods API returned a response with no data.");
        }
        catch (JsonException ex)
        {
            throw new ApiException(
                $"The Nexus Mods API response did not have the expected shape (the API may have changed): {ex.Message}",
                innerException: ex);
        }
    }

    /// <summary>
    /// Turns a GraphQL "errors" array into one exception carrying every message.
    /// "Not found" is recognized by the error code ("NOT_FOUND", "GAME_NOT_FOUND").
    /// </summary>
    private static NexusException ToException(JsonElement errors)
    {
        var messages = new List<string>();
        var notFound = false;

        foreach (var error in errors.EnumerateArray())
        {
            if (error.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (error.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String)
            {
                messages.Add(message.GetString()!);
            }

            if (error.TryGetProperty("extensions", out var extensions)
                && extensions.ValueKind == JsonValueKind.Object
                && extensions.TryGetProperty("code", out var code)
                && code.ValueKind == JsonValueKind.String
                && code.GetString()!.EndsWith("NOT_FOUND", StringComparison.Ordinal))
            {
                notFound = true;
            }
        }

        var summary = messages.Count > 0 ? string.Join("; ", messages) : "no message given";

        return notFound
            ? new NotFoundException(summary)
            : new ApiException($"The Nexus Mods API reported an error: {summary}");
    }

    /// <summary>Retry-After is either a number of seconds or a date. Both become a wait time.</summary>
    private static TimeSpan? ReadRetryAfter(HttpResponseMessage response)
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

    private static string Shorten(string text) =>
        text.Length <= 300 ? text : text[..300] + "...";
}
