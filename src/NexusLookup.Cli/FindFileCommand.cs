using System.CommandLine;
using NexusLookup.Core;

namespace NexusLookup.Cli;

internal static class FindFileCommand
{
    public static Command Create(NexusCatalog catalog)
    {
        var pattern = new Argument<string>("name-or-path")
        {
            Description = "Part of a file name (rpg_param) or, with a slash, part of a path (Libs/Tables/rpg). Case is ignored.",
        };
        var game = new Option<string?>("--game", "-g")
        {
            Description = "Game domain name, for example kingdomcomedeliverance2. Leave out to search all games.",
        };
        var limit = new Option<int>("--limit")
        {
            Description = $"How many matching files to fetch (1-{FindFileRequest.MaxLimit}). They are then grouped by mod.",
            DefaultValueFactory = _ => FindFileRequest.MaxLimit,
        };
        var offset = new Option<int>("--offset")
        {
            Description = $"How many matching files to skip, for paging (0-{FindFileRequest.MaxOffset}).",
        };

        var command = new Command(
            "find-file",
            """
            Find mods whose archives contain a file name or path, grouped by mod, newest mods first. The total counts matching files, not mods. Archive listings show a .pak file but not what is inside it.

            Examples:
              nexus-lookup find-file rpg_param --game kingdomcomedeliverance2
              nexus-lookup find-file Libs/Tables/rpg/rpg_param.xml --game kingdomcomedeliverance2 --json
            """)
        {
            pattern, game, limit, offset,
        };

        command.SetAction((parse, cancellationToken) => Runner.RunAsync(
            parse,
            () => catalog.FindFileAsync(
                new FindFileRequest
                {
                    Pattern = parse.GetRequiredValue(pattern),
                    GameDomain = parse.GetValue(game),
                    Limit = parse.GetValue(limit),
                    Offset = parse.GetValue(offset),
                },
                cancellationToken),
            TextOutput.Files));

        return command;
    }
}
