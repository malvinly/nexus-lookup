using System.CommandLine;
using NexusLookup.Core;

namespace NexusLookup.Cli;

internal static class GamesCommand
{
    public static Command Create(NexusCatalog catalog)
    {
        var name = new Argument<string>("name")
        {
            Description = "Part of the game's name. Case is ignored.",
        };
        var limit = new Option<int>("--limit")
        {
            Description = $"How many games to show (1-{GamesRequest.MaxLimit}).",
            DefaultValueFactory = _ => 10,
        };

        var command = new Command(
            "games",
            """
            Find a game's domain name and numeric ID from part of its name, most downloaded games first. The domain name is what the other commands take as --game.

            Examples:
              nexus-lookup games "kingdom come"
              nexus-lookup games skyrim --json
            """)
        {
            name, limit,
        };

        command.SetAction((parse, cancellationToken) => Runner.RunAsync(
            parse,
            () => catalog.FindGamesAsync(
                new GamesRequest
                {
                    Name = parse.GetRequiredValue(name),
                    Limit = parse.GetValue(limit),
                },
                cancellationToken),
            TextOutput.Games));

        return command;
    }
}
