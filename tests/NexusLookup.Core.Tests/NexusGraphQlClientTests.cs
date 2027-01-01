using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NexusLookup.Core.Tests;

public class NexusGraphQlClientTests
{
    private sealed record Greeting(string Hello);

    private static Task<Greeting> Query(FakeHandler handler, CancellationToken cancellationToken = default) =>
        handler.CreateClient().QueryAsync<Greeting>("{ hello }", new JsonObject { ["n"] = 1 }, cancellationToken);

    [Fact]
    public async Task Sends_query_to_the_graphql_endpoint_with_honest_headers()
    {
        var handler = new FakeHandler(FakeHandler.Json("""{"data":{"hello":"world"}}"""));

        await Query(handler);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://api.nexusmods.com/v2/graphql", request.Uri.ToString());
        Assert.Equal("nexus-lookup", request.Headers["Application-Name"]);
        Assert.Equal("1.2.3", request.Headers["Application-Version"]);
        Assert.Equal("nexus-lookup/1.2.3", request.Headers["User-Agent"]);

        var body = JsonDocument.Parse(request.Body).RootElement;
        Assert.Equal("{ hello }", body.GetProperty("query").GetString());
        Assert.Equal(1, body.GetProperty("variables").GetProperty("n").GetInt32());
    }

    [Fact]
    public async Task The_api_key_is_never_sent_to_graphql()
    {
        // The fake network's clients share one set of options, and those have a key.
        var handler = new FakeHandler(FakeHandler.Json("""{"data":{"hello":"world"}}"""));

        await Query(handler);

        var request = Assert.Single(handler.Requests);
        Assert.DoesNotContain(request.Headers, h => h.Key.Equals("apikey", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(request.Headers, h => h.Value.Contains("test-key"));
        Assert.DoesNotContain("test-key", request.Body);
    }

    [Fact]
    public async Task Returns_the_data_object()
    {
        var handler = new FakeHandler(FakeHandler.Json("""{"data":{"hello":"world"}}"""));

        var result = await Query(handler);

        Assert.Equal("world", result.Hello);
    }

    [Fact]
    public async Task Graphql_errors_with_http_200_become_an_api_error_with_every_message()
    {
        var handler = new FakeHandler(FakeHandler.Json(
            """{"errors":[{"message":"first problem"},{"message":"second problem"}]}"""));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Query(handler));

        Assert.Contains("first problem", ex.Message);
        Assert.Contains("second problem", ex.Message);
    }

    [Theory]
    [InlineData("NOT_FOUND")]
    [InlineData("GAME_NOT_FOUND")]
    public async Task Not_found_error_codes_become_not_found(string code)
    {
        var handler = new FakeHandler(FakeHandler.Json(
            """{"errors":[{"message":"Mod not found","path":["mod"],"extensions":{"code":"CODE"}}],"data":null}"""
                .Replace("CODE", code)));

        var ex = await Assert.ThrowsAsync<NotFoundException>(() => Query(handler));

        Assert.Equal("Mod not found", ex.Message);
    }

    [Fact]
    public async Task A_not_found_deeper_in_the_response_is_an_api_error_not_a_missing_mod()
    {
        var handler = new FakeHandler(FakeHandler.Json(
            """{"errors":[{"message":"User not found","path":["mod","uploader"],"extensions":{"code":"NOT_FOUND"}}],"data":null}"""));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Query(handler));

        Assert.Contains("User not found", ex.Message);
    }

    [Theory]
    [InlineData("""{"message":"Mod not found","path":["mod"],"extensions":{"code":"NOT_FOUND"}},{"message":"Internal server error"}""")]
    [InlineData("""{"message":"Internal server error"},{"message":"Mod not found","path":["mod"],"extensions":{"code":"NOT_FOUND"}}""")]
    public async Task A_not_found_mixed_with_another_error_is_an_api_error_in_either_order(string errors)
    {
        var handler = new FakeHandler(FakeHandler.Json("""{"errors":[ERRORS],"data":null}""".Replace("ERRORS", errors)));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Query(handler));

        Assert.Contains("Mod not found", ex.Message);
        Assert.Contains("Internal server error", ex.Message);
    }

    [Fact]
    public async Task Several_top_level_not_found_errors_are_still_not_found()
    {
        // "show" asks for the mod and its files in one query, so a missing mod can be reported twice.
        var handler = new FakeHandler(FakeHandler.Json(
            """{"errors":[{"message":"Mod not found","path":["mod"],"extensions":{"code":"NOT_FOUND"}},{"message":"Mod not found","path":["modFiles"],"extensions":{"code":"NOT_FOUND"}}],"data":null}"""));

        await Assert.ThrowsAsync<NotFoundException>(() => Query(handler));
    }

    [Fact]
    public async Task A_not_found_with_no_path_is_about_the_request_not_a_missing_object()
    {
        var handler = new FakeHandler(FakeHandler.Json(
            """{"errors":[{"message":"PersistedQueryNotFound","extensions":{"code":"PERSISTED_QUERY_NOT_FOUND"}}]}"""));

        await Assert.ThrowsAsync<ApiException>(() => Query(handler));
    }

    [Fact]
    public async Task A_redirect_is_an_api_error_when_the_client_does_not_follow_it()
    {
        // The CLI turns automatic redirects off, so a redirect arrives here as a plain 3xx response.
        // This checks what happens to that response. It does not check the setting itself,
        // which lives in Program.cs where tests cannot reach it.
        var redirect = FakeHandler.Json("", HttpStatusCode.Found);
        redirect.Headers.Location = new Uri("https://elsewhere.example/graphql");
        var handler = new FakeHandler(redirect);

        var ex = await Assert.ThrowsAsync<ApiException>(() => Query(handler));

        Assert.Equal(302, ex.StatusCode);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Http_429_with_a_date_reports_the_time_left()
    {
        var response = FakeHandler.Json("", HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter = new RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddSeconds(90));
        var handler = new FakeHandler(response);

        var ex = await Assert.ThrowsAsync<RateLimitedException>(() => Query(handler));

        // The header carries whole seconds and a little time passes, so allow a margin.
        Assert.InRange(ex.RetryAfter!.Value, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(91));
    }

    [Fact]
    public async Task Http_429_with_a_date_in_the_past_means_no_wait()
    {
        var response = FakeHandler.Json("", HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter = new RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddMinutes(-5));
        var handler = new FakeHandler(response);

        var ex = await Assert.ThrowsAsync<RateLimitedException>(() => Query(handler));

        Assert.Equal(TimeSpan.Zero, ex.RetryAfter);
    }

    [Fact]
    public async Task Http_429_reports_retry_after_and_does_not_retry()
    {
        var response = FakeHandler.Json("", HttpStatusCode.TooManyRequests);
        response.Headers.Add("Retry-After", "120");
        var handler = new FakeHandler(response);

        var ex = await Assert.ThrowsAsync<RateLimitedException>(() => Query(handler));

        Assert.Equal(TimeSpan.FromSeconds(120), ex.RetryAfter);
        Assert.Contains("120 seconds", ex.Message);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Http_429_without_retry_after_says_so()
    {
        var handler = new FakeHandler(FakeHandler.Json("", HttpStatusCode.TooManyRequests));

        var ex = await Assert.ThrowsAsync<RateLimitedException>(() => Query(handler));

        Assert.Null(ex.RetryAfter);
        Assert.Contains("no Retry-After", ex.Message);
    }

    [Fact]
    public async Task Other_http_failures_become_an_api_error_with_the_status()
    {
        var handler = new FakeHandler(FakeHandler.Json("upstream broke", HttpStatusCode.BadGateway));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Query(handler));

        Assert.Equal(502, ex.StatusCode);
        Assert.Contains("upstream broke", ex.Message);
    }

    [Theory]
    [InlineData("<html>not json</html>")]
    [InlineData("[]")]
    [InlineData("""{"data":null}""")]
    [InlineData("""{"data":{}}""")]
    [InlineData("""{"data":{"hello":null}}""")]
    public async Task Unexpected_response_bodies_become_an_api_error(string body)
    {
        var handler = new FakeHandler(FakeHandler.Json(body));

        await Assert.ThrowsAsync<ApiException>(() => Query(handler));
    }

    [Fact]
    public async Task Network_failures_become_an_api_error()
    {
        var handler = new FakeHandler { Failure = new HttpRequestException("no such host") };

        var ex = await Assert.ThrowsAsync<ApiException>(() => Query(handler));

        Assert.Contains("no such host", ex.Message);
    }

    [Fact]
    public async Task A_timeout_becomes_an_api_error()
    {
        // HttpClient signals its own timeout with a cancellation the caller did not ask for.
        var handler = new FakeHandler { Failure = new TaskCanceledException() };

        var ex = await Assert.ThrowsAsync<ApiException>(() => Query(handler));

        Assert.Contains("did not answer in time", ex.Message);
    }

    [Fact]
    public async Task Caller_cancellation_is_not_turned_into_an_api_error()
    {
        var handler = new FakeHandler(FakeHandler.Json("""{"data":{"hello":"world"}}"""));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Query(handler, cancelled.Token));
    }
}
