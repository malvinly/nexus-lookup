using System.CommandLine;
using NexusLookup.Core;

namespace NexusLookup.Cli;

internal static class DepsCommand
{
    public static Command Create(NexusCatalog catalog)
    {
        var fileId = new Argument<int>("file-id")
        {
            Description = "The upload's file ID: the number show and find-file print for each file.",
        };
        var game = new Option<string>("--game", "-g")
        {
            Description = "Game domain name, for example stardewvalley.",
            Required = true,
        };

        var command = new Command(
            "deps",
            $"""
            List the dependencies one upload declares: which other mods' files it needs, and which of their uploads it accepts. Needs your API key in the {Runner.ApiKeyVariable} environment variable.

            This is per upload, and exists only where someone filled it in. An empty list is not proof that the file needs nothing: see the mod's own requirements with show.

            Example:
              nexus-lookup deps 160463 --game stardewvalley
            """)
        {
            fileId, game,
        };

        command.SetAction((parse, cancellationToken) => Runner.RunAsync(
            parse,
            () => catalog.GetFileDependenciesAsync(
                new FileDependenciesRequest
                {
                    GameDomain = parse.GetRequiredValue(game),
                    FileId = parse.GetValue(fileId),
                },
                cancellationToken),
            TextOutput.Dependencies));

        return command;
    }
}
