using System.Net;
using System.Net.Http.Headers;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace NexusLookup.Core;

/// <summary>
/// The only class that talks to the Nexus Mods REST v3 API, and the only one that sends the
/// user's personal API key. It sends one GET, turns every kind of failure into a
/// <see cref="NexusException"/>, and deserializes the response. It knows nothing about mods
/// or files, and it never puts the key into a message.
///
/// The host must give it an HttpClient with automatic redirects turned off. A followed
/// redirect would carry the key to whatever host the redirect names.
/// </summary>
public sealed class NexusRestClient(HttpClient http, NexusClientOptions options)
{
    public static readonly Uri BaseAddress = new("https://api.nexusmods.com/v3/");

    // v3 names its fields in snake_case and sends IDs as strings. The Web defaults let a
    // number arrive as a string; the two Respect* settings make a missing or null field that
    // our types say is required fail loudly. These endpoints are marked Experimental and can
    // change without warning, so we want to know.
    private static readonly JsonSerializerOptions ResponseJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    // Writes JSON with no escape it does not need: of the characters a key can hold, only
    // the quote and the backslash stay escaped. WithoutKey depends on that.
    private static readonly JsonSerializerOptions PlainJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// GETs the path made of <paramref name="segments"/> below /v3/ and returns the response
    /// body as <typeparamref name="T"/>. Each segment is escaped here, so a value can never
    /// add a slash or a query string to the path.
    /// </summary>
    internal async Task<T> GetAsync<T>(IReadOnlyList<string> segments, CancellationToken cancellationToken)
    {
        var key = options.ApiKey;
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ApiKeyException("This command needs a personal Nexus Mods API key, and none is set.");
        }

        // A header value cannot hold these. Checked here so the failure is a clear message
        // and not an exception text that might quote the value.
        if (key.Any(c => c is < '!' or > '~'))
        {
            throw new ApiKeyException("The API key that is set contains a space, a line break or another character that cannot be sent. Check that it was copied whole and alone.");
        }

        var uri = new Uri(BaseAddress, string.Join('/', segments.Select(Uri.EscapeDataString)));

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Add("apikey", key);
        request.Headers.Add("Application-Name", options.ApplicationName);
        request.Headers.Add("Application-Version", options.ApplicationVersion);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue(options.ApplicationName, options.ApplicationVersion));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        try
        {
            using var response = await http.SendAsync(request, cancellationToken);

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                throw new RateLimitedException(ApiResponse.ReadRetryAfter(response));
            }

            // Nothing the API says is repeated with the key in it, should a response ever echo it.
            // Every message below is built from this text.
            string text;
            try
            {
                text = WithoutKey(await response.Content.ReadAsStringAsync(cancellationToken), key);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException)
            {
                // Not JSON (an HTML error page, a body that was cut off), JSON with a string
                // that cannot be decoded (half a surrogate pair), or a character set .NET does
                // not know or will not read (utf-7). Such a body cannot be searched for the key in every form it could
                // take there (an HTML entity, a percent escape), so none of it is quoted. The
                // text that stands in for it is not JSON, so it never becomes a result.
                text = NotQuoted;
            }

            if (response.StatusCode != HttpStatusCode.OK)
            {
                // The status line's text is cleaned first: a key can show once a control
                // character inside it is gone.
                throw ToException(response, text, Hide(TextCleaner.Label(response.ReasonPhrase), key) ?? "");
            }

            try
            {
                return JsonSerializer.Deserialize<T>(text, ResponseJson)
                    ?? throw new ApiException("The Nexus Mods API returned an empty response.");
            }
            catch (JsonException ex)
            {
                throw new ApiException(
                    $"The Nexus Mods API response did not have the expected shape (the API may have changed): {ex.Message}",
                    innerException: ex);
            }
        }
        catch (HttpRequestException ex)
        {
            // .NET quotes a malformed response header line in this message, so it is searched
            // like everything else, and the exception itself is not kept: its text would
            // come back in ToString.
            throw new ApiException($"Could not reach the Nexus Mods API: {Hide(ex.Message, key) ?? "the connection failed."}");
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            // HttpClient reports its own timeout as a cancellation. If the caller did not
            // cancel, it was the timeout, which is an API failure rather than a user action.
            throw new ApiException("The Nexus Mods API did not answer in time.", innerException: ex);
        }
    }

    private const string NotQuoted = "(the response body is not quoted here: it is not JSON that could be read)";

    /// <summary>
    /// A JSON body with the key replaced wherever it stands. JSON may write any character as
    /// \uXXXX, so a search of the raw body could miss a key that the decoded text then shows.
    /// The body is therefore first written out again without such escapes. Throws for a body
    /// that is not JSON or cannot be decoded; the caller then quotes nothing.
    /// </summary>
    private static string WithoutKey(string text, string key)
    {
        using var document = JsonDocument.Parse(text);
        var keyInJson = JsonSerializer.Serialize(key, PlainJson)[1..^1];
        return Hide(JsonSerializer.Serialize(document.RootElement, PlainJson), keyInJson) ?? NotQuoted;
    }

    /// <summary>
    /// The text with the key replaced, or null when the key would still stand in the result.
    /// That happens when the replacement spells it again out of what is left: with the key
    /// "abc[", the text "abcabc[" becomes "abc[API key]". Nothing is quoted then.
    /// </summary>
    private static string? Hide(string text, string key)
    {
        var hidden = text.Replace(key, "[API key]");
        return hidden.Contains(key) ? null : hidden;
    }

    private static NexusException ToException(HttpResponseMessage response, string text, string? reason)
    {
        var detail = ProblemDetail(text);
        var said = detail ?? ApiResponse.Shorten(text);

        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized =>
                new ApiKeyException($"The Nexus Mods API did not accept the API key (HTTP 401): {said}"),

            // "Not found" is only reported when the API itself says what is missing. A bare 404,
            // for example after a path changed, must not read as "this file does not exist".
            HttpStatusCode.NotFound when detail is not null => new NotFoundException(detail),

            _ => new ApiException(
                $"The Nexus Mods API returned HTTP {(int)response.StatusCode} {reason}: {said}",
                (int)response.StatusCode),
        };
    }

    /// <summary>
    /// v3 reports errors as RFC 9457 problem details. This returns the "detail" text, for
    /// example "Game not found: nope", or null when the body is not such an object.
    /// </summary>
    private static string? ProblemDetail(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;

            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("detail", out var detail)
                && detail.ValueKind == JsonValueKind.String)
            {
                // The detail repeats what was asked for, so it is cleaned like any other text.
                var cleaned = TextCleaner.Label(detail.GetString());
                return cleaned.Length > 0 ? ApiResponse.Shorten(cleaned) : null;
            }
        }
        catch (JsonException)
        {
            // Not JSON, for example an HTML error page: the caller quotes the start of the body.
        }

        return null;
    }
}
