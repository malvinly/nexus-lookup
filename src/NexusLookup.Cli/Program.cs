using System.Text;
using NexusLookup.Cli;
using NexusLookup.Core;

// Mod names and descriptions contain non-English text. Without this, Windows consoles
// and pipes would turn those characters into question marks.
Console.OutputEncoding = Encoding.UTF8;

// The version from Directory.Build.props, sent to the API in the request headers.
var version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

// Redirects are not followed: see App.CreateNetwork.
var network = App.CreateNetwork();

// Every request passes through the gate, which keeps all copies of this tool together under
// the API's rate limit. Its state file is in the user's profile folder and not under AppData:
// some desktop apps give the programs they start a private copy of new AppData folders, and
// the tool would then keep two counts that know nothing of each other.
var throttleState = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nexus-lookup", "throttle.json");
var gate = new RequestGate(network, throttleState, () => DateTimeOffset.UtcNow, Task.Delay);

// The timeout also runs while the gate holds a request back, so the longest the gate can
// take is added: the API keeps its 30 seconds however long a request waited for its turn.
using var http = new HttpClient(gate)
{
    Timeout = TimeSpan.FromSeconds(30) + gate.LongestDelay,
};

// The personal API key, which only file-details, deps and download-link need. It goes to Core in the
// options and is never printed.
var options = App.CreateOptions(version, Environment.GetEnvironmentVariable(Runner.ApiKeyVariable));

var catalog = new NexusCatalog(new NexusGraphQlClient(http, options), new NexusRestClient(http, options));

return await App.RunAsync(args, catalog);
