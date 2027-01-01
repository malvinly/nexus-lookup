using System.CommandLine;
using NexusLookup.Core;

namespace NexusLookup.Cli;

internal static class FileDetailsCommand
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
            "file-details",
            $"""
            Show one upload's details: name, version, category, upload date, exact size in bytes and Nexus's security scan status. Needs your API key in the {Runner.ApiKeyVariable} environment variable.

            It sends one request and has no side effect. Use it to see what a file is before asking for its download links.

            Example:
              nexus-lookup file-details 160463 --game stardewvalley
            """)
        {
            fileId, game,
        };

        command.SetAction((parse, cancellationToken) => Runner.RunAsync(
            parse,
            () => catalog.GetFileDetailsAsync(
                new FileDetailsRequest
                {
                    GameDomain = parse.GetRequiredValue(game),
                    FileId = parse.GetValue(fileId),
                },
                cancellationToken),
            TextOutput.FileDetails));

        return command;
    }
}
