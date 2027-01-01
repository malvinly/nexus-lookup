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
            Description = "Game domain name, for example kingdomcomedeliverance2. Recommended: without it all games are searched and the order of the results means nothing.",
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

        var oldestFirst = new Option<bool>("--oldest-first")
        {
            Description = "List the oldest mods first instead of the newest. Use it with --game for a file that belongs to one particular mod, such as a plugin named after it: that mod is usually among the oldest, and by default its patches and translations come first. Keep it when paging with --offset.",
        };

        var command = new Command(
            "find-file",
            """
            Find mods whose archives contain a file name or path, grouped by mod. The total counts matching files, not mods. With --game the newest mods come first, or the oldest with --oldest-first. Each match is labeled with its upload's category: MAIN, UPDATE, OPTIONAL and MISCELLANEOUS are current, OLD_VERSION, ARCHIVED and REMOVED are not. A mod that is not published, such as a hidden or removed one, is marked with its status. No match proves little, because files packed inside a .pak or similar archive are not listed and some mods are not in the file index at all.

            Examples:
              nexus-lookup find-file rpg_param --game kingdomcomedeliverance2
              nexus-lookup find-file LooksMenu.esp --game fallout4 --oldest-first
              nexus-lookup find-file Libs/Tables/rpg/rpg_param.xml --game kingdomcomedeliverance2 --json
            """)
        {
            pattern, game, limit, offset, oldestFirst,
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
                    OldestFirst = parse.GetValue(oldestFirst),
                },
                cancellationToken),
            TextOutput.Files));

        return command;
    }
}
