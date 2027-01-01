using System.Net;
using System.Text;

namespace NexusLookup.Core.Tests;

/// <summary>
/// Stands in for the network. It hands back the queued responses in order and records
/// what was sent, so tests can check requests without calling the real API.
/// </summary>
internal sealed class FakeHandler(params HttpResponseMessage[] responses) : HttpMessageHandler
{
    private readonly Queue<HttpResponseMessage> _responses = new(responses);

    /// <summary>When set, every request fails with this exception instead of a response.</summary>
    public Exception? Failure { get; init; }

    public List<SentRequest> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // The request is disposed once the call returns, so copy what the tests look at.
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(" ", h.Value));
        Requests.Add(new SentRequest(request.Method, request.RequestUri!, headers, body));

        if (Failure is not null)
        {
            throw Failure;
        }

        return _responses.Dequeue();
    }

    public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary>The API key the clients are given. Null stands for a host that has none.</summary>
    public string? ApiKey { get; init; } = "test-key";

    private NexusClientOptions Options => new() { ApplicationVersion = "1.2.3", ApiKey = ApiKey };

    /// <summary>A GraphQL client wired to this handler.</summary>
    public NexusGraphQlClient CreateClient() => new(new HttpClient(this), Options);

    /// <summary>A REST v3 client wired to this handler.</summary>
    public NexusRestClient CreateRestClient() => new(new HttpClient(this), Options);

    /// <summary>A catalog whose two clients are both wired to this handler.</summary>
    public NexusCatalog CreateCatalog() => new(CreateClient(), CreateRestClient());
}

internal sealed record SentRequest(
    HttpMethod Method, Uri Uri, IReadOnlyDictionary<string, string> Headers, string Body);
