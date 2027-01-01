using System.CommandLine;
using System.CommandLine.Invocation;
using NexusLookup.Core;

namespace NexusLookup.Cli;

/// <summary>
/// The command line itself: builds the commands and runs one invocation. It is separate
/// from Program.cs so tests can run a whole command line against a catalog that uses a
/// fake network, and check what was printed and which exit code came back.
/// </summary>
internal static class App
{
    /// <summary>
    /// The network every request goes out through. Redirects are not followed, so a request
    /// can never end up at a host other than the one it was sent to, and the API key can never
    /// be carried along to one. A redirect response is reported as an API error instead.
    /// </summary>
    public static HttpClientHandler CreateNetwork() => new() { AllowAutoRedirect = false };

    /// <summary>
    /// The settings handed to Core. <paramref name="apiKey"/> is the value of the
    /// <see cref="Runner.ApiKeyVariable"/> environment variable: blank counts as not set, and
    /// spaces around it, which are easy to copy along, are dropped.
    /// </summary>
    public static NexusClientOptions CreateOptions(string version, string? apiKey) => new()
    {
        ApplicationVersion = version,
        ApiKey = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim(),
    };

    public static async Task<int> RunAsync(string[] args, NexusCatalog catalog)
    {
        var root = new RootCommand(
            """
            Search the Nexus Mods catalog. Unofficial personal tool, not affiliated with Nexus Mods.

            Results are printed to stdout and errors to stderr. The exit code is 0 on success,
            including when nothing matched, and nonzero on errors:
              1  API or network error    2  invalid input    3  game, mod or file not found    4  rate limited
              5  API key missing or not accepted (file-details, deps, download-link)    130  cancelled

            Examples:
              nexus-lookup games "kingdom come"
              nexus-lookup search --game kingdomcomedeliverance2 --phrase lockpicking --phrase "lock pick"
              nexus-lookup show 157 --game kingdomcomedeliverance2
              nexus-lookup find-file rpg_param --game kingdomcomedeliverance2
              nexus-lookup file-details 160463 --game stardewvalley
              nexus-lookup deps 160463 --game stardewvalley
              nexus-lookup download-link 160463 --game stardewvalley
            """)
        {
            SearchCommand.Create(catalog),
            ShowCommand.Create(catalog),
            FindFileCommand.Create(catalog),
            GamesCommand.Create(catalog),
            FileDetailsCommand.Create(catalog),
            DepsCommand.Create(catalog),
            DownloadLinkCommand.Create(catalog),
        };
        root.Add(Runner.Json);

        // By default the library reads a value that starts with '@' as the name of a file
        // holding more arguments. That would make an author or file name such as "@ace"
        // impossible to search for, so it is turned off.
        var parse = root.Parse(args, new ParserConfiguration { ResponseFileTokenReplacer = null });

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
    }
}
