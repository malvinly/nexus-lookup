using System.CommandLine;
using NexusLookup.Core;

namespace NexusLookup.Cli;

internal static class DownloadLinkCommand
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
            "download-link",
            $"""
            Print download links for one upload. Needs your API key in the {Runner.ApiKeyVariable} environment variable, and works without a visit to the website only for Premium accounts.

            This command does not download anything. Nexus records a download each time links are issued, so run it only when the file is going to be downloaded. The links are signed for your account and expire after a few hours: do not share or store them. Only https links on {DownloadHosts.NexusFiles} or on a host under {DownloadHosts.CdnDomain} are printed.

            Example:
              nexus-lookup download-link 160463 --game stardewvalley
            """)
        {
            fileId, game,
        };

        command.SetAction((parse, cancellationToken) => Runner.RunAsync(
            parse,
            () => catalog.GetDownloadLinkAsync(
                new DownloadLinkRequest
                {
                    GameDomain = parse.GetRequiredValue(game),
                    FileId = parse.GetValue(fileId),
                },
                cancellationToken),
            TextOutput.DownloadLinks));

        return command;
    }
}
