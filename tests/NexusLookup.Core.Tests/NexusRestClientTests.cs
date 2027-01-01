using System.Net;

namespace NexusLookup.Core.Tests;

public class NexusRestClientTests
{
    private sealed record Thing(string SomeName, int GameScopedId);

    private const string Problem =
        """{"type":"about:blank","title":"TITLE","status":0,"detail":"DETAIL","instance":"/games/x"}""";

    private static Task<Thing> Get(FakeHandler handler, CancellationToken cancellationToken = default) =>
        handler.CreateRestClient().GetAsync<Thing>(["games", "stardewvalley", "things"], cancellationToken);

    private static HttpResponseMessage ProblemResponse(HttpStatusCode status, string detail) =>
        FakeHandler.Json(Problem.Replace("DETAIL", detail), status);

    [Fact]
    public async Task Sends_a_get_below_v3_with_the_key_and_honest_headers()
    {
        var handler = new FakeHandler(FakeHandler.Json("""{"some_name":"x","game_scoped_id":"160463"}"""));

        await Get(handler);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://api.nexusmods.com/v3/games/stardewvalley/things", request.Uri.AbsoluteUri);
        Assert.Equal("test-key", request.Headers["apikey"]);
        Assert.Equal("nexus-lookup", request.Headers["Application-Name"]);
        Assert.Equal("1.2.3", request.Headers["Application-Version"]);
        Assert.Equal("nexus-lookup/1.2.3", request.Headers["User-Agent"]);
        Assert.Equal("", request.Body);
    }

    [Fact]
    public async Task Reads_snake_case_fields_and_ids_that_arrive_as_strings()
    {
        var handler = new FakeHandler(FakeHandler.Json("""{"some_name":"x","game_scoped_id":"160463","extra":1}"""));

        var thing = await Get(handler);

        Assert.Equal("x", thing.SomeName);
        Assert.Equal(160463, thing.GameScopedId);
    }

    [Fact]
    public async Task A_value_cannot_add_a_slash_or_a_query_to_the_path()
    {
        var handler = new FakeHandler(FakeHandler.Json("""{"some_name":"x","game_scoped_id":1}"""));

        await handler.CreateRestClient().GetAsync<Thing>(["games", "a/b?c=d#e", "things"], CancellationToken.None);

        Assert.Equal(
            "https://api.nexusmods.com/v3/games/a%2Fb%3Fc%3Dd%23e/things",
            Assert.Single(handler.Requests).Uri.AbsoluteUri);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Without_a_key_nothing_is_sent(string? key)
    {
        var handler = new FakeHandler { ApiKey = key };

        var ex = await Assert.ThrowsAsync<ApiKeyException>(() => Get(handler));

        Assert.Contains("none is set", ex.Message);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("secret\nvalue")]
    [InlineData("secret value")]
    [InlineData("secret\u00e9value")]
    public async Task A_key_that_cannot_be_sent_is_refused_without_quoting_it(string key)
    {
        var handler = new FakeHandler { ApiKey = key };

        var ex = await Assert.ThrowsAsync<ApiKeyException>(() => Get(handler));

        Assert.DoesNotContain("secret", ex.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Http_401_says_the_key_was_not_accepted()
    {
        var handler = new FakeHandler(ProblemResponse(HttpStatusCode.Unauthorized, "Please provide an authentication method"));

        var ex = await Assert.ThrowsAsync<ApiKeyException>(() => Get(handler));

        Assert.Contains("did not accept the API key", ex.Message);
        Assert.Contains("Please provide an authentication method", ex.Message);
    }

    [Fact]
    public async Task A_404_that_says_what_is_missing_is_not_found()
    {
        var handler = new FakeHandler(ProblemResponse(HttpStatusCode.NotFound, "Game not found: nope"));

        var ex = await Assert.ThrowsAsync<NotFoundException>(() => Get(handler));

        Assert.Equal("Game not found: nope", ex.Message);
    }

    [Theory]
    [InlineData("<html>404 Not Found</html>")]
    [InlineData("""{"error":"no route"}""")]
    [InlineData("")]
    public async Task A_404_that_does_not_say_what_is_missing_is_an_api_error(string body)
    {
        // For example after the API moved a path. It must not read as "no such file".
        var handler = new FakeHandler(FakeHandler.Json(body, HttpStatusCode.NotFound));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Get(handler));

        Assert.Equal(404, ex.StatusCode);
    }

    [Fact]
    public async Task Http_429_becomes_rate_limited_with_the_wait()
    {
        var limited = FakeHandler.Json("", HttpStatusCode.TooManyRequests);
        limited.Headers.Add("Retry-After", "120");
        var handler = new FakeHandler(limited);

        var ex = await Assert.ThrowsAsync<RateLimitedException>(() => Get(handler));

        Assert.Equal(TimeSpan.FromSeconds(120), ex.RetryAfter);
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Gone)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Another_failure_status_is_an_api_error_with_the_apis_own_words(HttpStatusCode status)
    {
        var handler = new FakeHandler(ProblemResponse(status, "The file is quarantined"));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Get(handler));

        Assert.Equal((int)status, ex.StatusCode);
        Assert.Contains("The file is quarantined", ex.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Found)]
    [InlineData(HttpStatusCode.NoContent)]
    public async Task Anything_but_200_is_an_api_error(HttpStatusCode status)
    {
        // A redirect in particular: the host turns following them off, so one arrives here.
        var handler = new FakeHandler(FakeHandler.Json("", status));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Get(handler));

        Assert.Equal((int)status, ex.StatusCode);
    }

    [Theory]
    [InlineData("""{"some_name":"x"}""")] // a required field is missing
    [InlineData("""{"some_name":null,"game_scoped_id":1}""")] // null where the type says there is a value
    [InlineData("""{"some_name":"x","game_scoped_id":"abc"}""")]
    [InlineData("not json")]
    [InlineData("null")]
    public async Task A_response_with_another_shape_is_an_api_error(string body)
    {
        var handler = new FakeHandler(FakeHandler.Json(body));

        await Assert.ThrowsAsync<ApiException>(() => Get(handler));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, """{"detail":"bad key test-key given"}""")]
    [InlineData(HttpStatusCode.Forbidden, """{"detail":"bad key test-key given"}""")]
    [InlineData(HttpStatusCode.NotFound, """{"detail":"bad key test-key given"}""")]
    [InlineData(HttpStatusCode.BadGateway, "<html>apikey: test-key</html>")]
    [InlineData(HttpStatusCode.OK, """{"some_name":"test-key","game_scoped_id":"test-key"}""")]
    public async Task The_key_is_never_repeated_even_if_the_api_echoes_it(HttpStatusCode status, string body)
    {
        var handler = new FakeHandler(FakeHandler.Json(body, status));

        var ex = await Assert.ThrowsAnyAsync<NexusException>(() => Get(handler));

        Assert.DoesNotContain("test-key", ex.ToString());
    }

    [Fact]
    public async Task The_key_is_replaced_in_a_successful_result_too()
    {
        // A result is printed to stdout, so an echo there would be the worst place for it.
        var handler = new FakeHandler(FakeHandler.Json("""{"some_name":"before test-key after","game_scoped_id":1}"""));

        var thing = await Get(handler);

        Assert.Equal("before [API key] after", thing.SomeName);
    }

    [Fact]
    public async Task Control_characters_in_the_apis_error_text_are_removed()
    {
        // In the JSON, \u001b is the escape character and \n a line break. The detail repeats the request.
        var handler = new FakeHandler(ProblemResponse(HttpStatusCode.NotFound, "Game not found: x\\u001b[2J\\nNote: fake"));

        var ex = await Assert.ThrowsAsync<NotFoundException>(() => Get(handler));

        Assert.Equal("Game not found: x[2J Note: fake", ex.Message);
    }

    [Fact]
    public async Task A_network_failure_is_an_api_error()
    {
        var handler = new FakeHandler { Failure = new HttpRequestException("no such host") };

        var ex = await Assert.ThrowsAsync<ApiException>(() => Get(handler));

        Assert.Contains("Could not reach the Nexus Mods API", ex.Message);
    }

    [Fact]
    public async Task A_timeout_is_an_api_error_but_a_cancellation_by_the_caller_is_not()
    {
        var timedOut = new FakeHandler { Failure = new TaskCanceledException() };
        var ex = await Assert.ThrowsAsync<ApiException>(() => Get(timedOut));
        Assert.Contains("did not answer in time", ex.Message);

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Get(new FakeHandler(), cancelled.Token));
    }

    [Fact]
    public void The_options_do_not_print_the_key()
    {
        var options = new NexusClientOptions { ApplicationVersion = "1.2.3", ApiKey = "test-key" };

        Assert.DoesNotContain("test-key", options.ToString());
        Assert.Contains("ApiKey = set", options.ToString());
        Assert.Contains("ApiKey = not set", (options with { ApiKey = null }).ToString());
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, """{"detail":"bad key test\u002Dkey given"}""")]
    [InlineData(HttpStatusCode.Unauthorized, """{"detail":"bad key \u0074est-key given"}""")]
    [InlineData(HttpStatusCode.NotFound, """{"detail":"no such key: test\u002dkey"}""")]
    public async Task The_key_is_not_repeated_when_the_api_echoes_it_with_json_escapes(HttpStatusCode status, string body)
    {
        // JSON may write any character as \uXXXX, so the key has to be looked for in the decoded text.
        var handler = new FakeHandler(FakeHandler.Json(body, status));

        var ex = await Assert.ThrowsAnyAsync<NexusException>(() => Get(handler));

        Assert.DoesNotContain("test-key", ex.ToString());
        Assert.Contains("[API key]", ex.Message);
    }

    [Fact]
    public async Task The_key_is_replaced_in_a_result_when_the_api_echoes_it_with_json_escapes()
    {
        var handler = new FakeHandler(FakeHandler.Json("""{"some_name":"before test\u002Dkey after","game_scoped_id":1}"""));

        var thing = await Get(handler);

        Assert.Equal("before [API key] after", thing.SomeName);
    }

    [Fact]
    public async Task The_key_is_not_repeated_from_the_status_line()
    {
        var response = FakeHandler.Json("", HttpStatusCode.InternalServerError);
        response.ReasonPhrase = "Rejected test-key";
        var handler = new FakeHandler(response);

        var ex = await Assert.ThrowsAsync<ApiException>(() => Get(handler));

        Assert.DoesNotContain("test-key", ex.ToString());
    }

    [Fact]
    public async Task A_key_with_characters_json_escapes_is_still_not_repeated()
    {
        // Every kind of character a key may hold that a JSON writer might escape.
        const string key = "a\"b\\c<d>e&f'g+h`i/j";
        var echoed = System.Text.Json.JsonSerializer.Serialize("bad key " + key + " given");
        var handler = new FakeHandler(FakeHandler.Json("{\"detail\":" + echoed + "}", HttpStatusCode.Forbidden)) { ApiKey = key };

        var ex = await Assert.ThrowsAsync<ApiException>(() => Get(handler));

        Assert.DoesNotContain(key, ex.ToString());
        Assert.Contains("bad key [API key] given", ex.Message);
    }

    // "\ud800" is half a surrogate pair: the body parses as JSON, but that string cannot be decoded.

    [Theory]
    [InlineData("""{"some_name":"x\ud800","game_scoped_id":1}""")]
    [InlineData("""{"some_name":"x","game_scoped_id":1,"not_read":"\ud800"}""")]
    public async Task A_string_that_cannot_be_decoded_is_an_api_error(string body)
    {
        var handler = new FakeHandler(FakeHandler.Json(body));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Get(handler));

        Assert.Contains("did not have the expected shape", ex.Message);
    }

    [Fact]
    public async Task An_error_with_a_string_that_cannot_be_decoded_is_still_an_api_error()
    {
        var handler = new FakeHandler(FakeHandler.Json("""{"detail":"x \ud800"}""", HttpStatusCode.BadGateway));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Get(handler));

        Assert.Equal(502, ex.StatusCode);
        Assert.Contains("(the response body is not quoted here", ex.Message);
    }

    [Theory]
    // JSON with a string that cannot be decoded next to the echoed key.
    [InlineData("""{"detail":"bad key test\u002Dkey given","other":"\ud800"}""")]
    // Not JSON at all: the body was cut off.
    [InlineData("""{"detail":"bad key test\u002Dkey giv""")]
    [InlineData("""{"detail":"bad key \u0074est-key giv""")]
    // Not JSON, and the key in a form that a search for its text misses.
    [InlineData("<html>bad key test&#45;key given</html>")]
    [InlineData("bad key test%2Dkey given")]
    public async Task A_body_that_cannot_be_searched_for_the_key_is_not_quoted(string body)
    {
        var handler = new FakeHandler(FakeHandler.Json(body, HttpStatusCode.Forbidden));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Get(handler));

        Assert.Equal(403, ex.StatusCode);
        Assert.DoesNotContain("test-key", ex.ToString());
        Assert.DoesNotContain("002Dkey", ex.ToString());
        Assert.DoesNotContain("0074est", ex.ToString());
        Assert.DoesNotContain("bad key", ex.ToString());
        Assert.Contains("HTTP 403 Forbidden: (the response body is not quoted here", ex.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "no-such-charset")]
    [InlineData(HttpStatusCode.BadGateway, "no-such-charset")]
    [InlineData(HttpStatusCode.OK, "utf-7")] // known to .NET, and refused by it
    [InlineData(HttpStatusCode.BadGateway, "utf-7")]
    public async Task A_body_in_a_character_set_dotnet_cannot_read_is_an_api_error(HttpStatusCode status, string charset)
    {
        var response = new HttpResponseMessage(status) { Content = new ByteArrayContent("<html>x</html>"u8.ToArray()) };
        response.Content.Headers.TryAddWithoutValidation("Content-Type", "text/html; charset=" + charset);
        var handler = new FakeHandler(response);

        var ex = await Assert.ThrowsAsync<ApiException>(() => Get(handler));

        Assert.DoesNotContain("<html>", ex.Message);
    }

    [Fact]
    public async Task The_key_is_not_repeated_from_a_network_error()
    {
        // .NET quotes a malformed response header line in this message.
        var handler = new FakeHandler { Failure = new HttpRequestException("Received an invalid header line: 'x test-key'") };

        var ex = await Assert.ThrowsAsync<ApiException>(() => Get(handler));

        Assert.Contains("Could not reach the Nexus Mods API", ex.Message);
        Assert.DoesNotContain("test-key", ex.ToString());
    }

    [Theory]
    // The text that stands in for the key begins with "[" and ends with "]", so with a key
    // like these, replacing one echo can spell the key again out of what is left.
    [InlineData("abc[", "abcabc[")]
    [InlineData("]abc", "]]abc")]
    [InlineData("y]z", "y]zy]z")]
    public async Task A_key_that_the_replacement_text_would_complete_is_still_not_repeated(string key, string echo)
    {
        var body = FakeHandler.Json("{\"detail\":\"" + echo + "\"}", HttpStatusCode.Forbidden);
        body.ReasonPhrase = echo;
        var handler = new FakeHandler(body) { ApiKey = key };

        var ex = await Assert.ThrowsAsync<ApiException>(() => Get(handler));

        Assert.DoesNotContain(key, ex.ToString());
        Assert.Equal(403, ex.StatusCode);
    }

    [Fact]
    public async Task The_status_line_is_cleaned_like_any_other_text()
    {
        var response = FakeHandler.Json("{}", HttpStatusCode.InternalServerError);
        response.ReasonPhrase = "Bad\u001b[31m te\u0007st-key";
        var handler = new FakeHandler(response);

        var ex = await Assert.ThrowsAsync<ApiException>(() => Get(handler));

        Assert.DoesNotContain('\u001b', ex.Message);
        Assert.DoesNotContain('\u0007', ex.Message);
        Assert.DoesNotContain("test-key", ex.Message); // the key shows once the control character is gone
    }
}
