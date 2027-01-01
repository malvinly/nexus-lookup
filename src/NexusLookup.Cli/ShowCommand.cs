using System.CommandLine;
using NexusLookup.Core;

namespace NexusLookup.Cli;

internal static class ShowCommand
{
    public static Command Create(NexusCatalog catalog)
    {
        var modId = new Argument<int>("mod-id")
        {
            Description = "The mod's ID: the number in its URL and in search results.",
        };
        var game = new Option<string>("--game", "-g")
        {
            Description = "Game domain name, for example kingdomcomedeliverance2.",
            Required = true,
        };
        var maxChars = new Option<int>("--max-chars")
        {
            Description = "Cut the description off after this many characters.",
            DefaultValueFactory = _ => 4000,
        };
        var maxFiles = new Option<int>("--max-files")
        {
            Description = "List at most this many files, current files first.",
            DefaultValueFactory = _ => 20,
        };

        var command = new Command(
            "show",
            """
            Show one mod in full: description as plain text, tags, category, requirements, mods that require it, and its files. Long output is cut off and says so.

            Examples:
              nexus-lookup show 157 --game kingdomcomedeliverance2
              nexus-lookup show 157 --game kingdomcomedeliverance2 --max-chars 20000 --json
            """)
        {
            modId, game, maxChars, maxFiles,
        };

        command.SetAction((parse, cancellationToken) => Runner.RunAsync(
            parse,
            () => catalog.GetModAsync(
                new ShowRequest
                {
                    GameDomain = parse.GetRequiredValue(game),
                    ModId = parse.GetValue(modId),
                    MaxDescriptionChars = parse.GetValue(maxChars),
                    MaxFiles = parse.GetValue(maxFiles),
                },
                cancellationToken),
            TextOutput.Mod));

        return command;
    }
}
