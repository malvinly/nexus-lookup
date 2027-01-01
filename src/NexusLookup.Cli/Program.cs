using System.Text;
using NexusLookup.Cli;
using NexusLookup.Core;

// Mod names and descriptions contain non-English text. Without this, Windows consoles
// and pipes would turn those characters into question marks.
Console.OutputEncoding = Encoding.UTF8;

// The version from Directory.Build.props, sent to the API in the request headers.
var version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

// Redirects are not followed, so a request can never end up at a host other than the one
// it was sent to. A redirect response is reported as an API error instead.
using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
{
    Timeout = TimeSpan.FromSeconds(30),
};

var catalog = new NexusCatalog(
    new NexusGraphQlClient(http, new NexusClientOptions { ApplicationVersion = version }));

return await App.RunAsync(args, catalog);
