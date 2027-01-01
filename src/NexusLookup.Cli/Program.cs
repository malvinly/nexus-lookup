using System.CommandLine;
using System.CommandLine.Invocation;
using System.Text;
using NexusLookup.Cli;
using NexusLookup.Core;

// Mod names and descriptions contain non-English text. Without this, Windows consoles
// and pipes would turn those characters into question marks.
Console.OutputEncoding = Encoding.UTF8;

// The version from Directory.Build.props, sent to the API in the request headers.
var version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
var catalog = new NexusCatalog(
    new NexusGraphQlClient(http, new NexusClientOptions { ApplicationVersion = version }));

var root = new RootCommand(
    """
    Search the Nexus Mods catalog. Unofficial personal tool, not affiliated with Nexus Mods.

    Results are printed to stdout and errors to stderr. The exit code is 0 on success,
    including when nothing matched, and nonzero on errors:
      1  API or network error    2  invalid input    3  game or mod not found    4  rate limited

    Examples:
      nexus-lookup games "kingdom come"
      nexus-lookup search --game kingdomcomedeliverance2 --phrase lockpicking --phrase "lock pick"
      nexus-lookup show 157 --game kingdomcomedeliverance2
      nexus-lookup find-file rpg_param --game kingdomcomedeliverance2
    """)
{
    SearchCommand.Create(catalog),
    ShowCommand.Create(catalog),
    FindFileCommand.Create(catalog),
    GamesCommand.Create(catalog),
};
root.Add(Runner.Json);

var parse = root.Parse(args);

// By default System.CommandLine answers a bad command line by printing the whole help
// text to stdout and exiting with 1. Here stdout is for results only and 1 means an API
// error, so report the problem on stderr and exit with the "invalid input" code instead.
if (parse.Action is ParseErrorAction)
{
    foreach (var error in parse.Errors)
    {
        Console.Error.WriteLine($"error: {error.Message}");
    }

    Console.Error.WriteLine("Add --help to the command to see its options.");
    return Runner.InvalidInput;
}

return await parse.InvokeAsync();
