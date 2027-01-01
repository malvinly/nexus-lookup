using System.CommandLine;
using NexusLookup.Core;

namespace NexusLookup.Cli;

internal static class SearchCommand
{
    public static Command Create(NexusCatalog catalog)
    {
        var phrase = new Option<string[]>("--phrase", "-p")
        {
            Description = "Text to look for. Repeat the option to search several phrases at once; a mod matches if any phrase matches. Within one phrase every word must be present, in any order.",
        };
        var game = new Option<string?>("--game", "-g")
        {
            Description = "Game domain name, for example kingdomcomedeliverance2 (find it with the 'games' command). Leave out to search all games.",
        };
        // --match and --sort are read as text and limited to these exact words. Letting the
        // library parse them as enums also accepts numbers and comma lists: "both,title" would
        // quietly become "title".
        var match = new Option<string>("--match")
        {
            Description = "Where to look for the phrases.",
            DefaultValueFactory = _ => "both",
        };
        match.AcceptOnlyFromAmong(StringComparer.OrdinalIgnoreCase, "both", "title", "description");
        var author = new Option<string?>("--author") { Description = "Part of the author's or uploader's name." };
        var category = new Option<string?>("--category") { Description = "Part of the category name, for example gameplay." };
        var tag = new Option<string?>("--tag") { Description = "Part of a tag name." };
        var updatedSince = new Option<string?>("--updated-since") { Description = "Only mods updated on or after this date (yyyy-MM-dd, UTC)." };
        var createdSince = new Option<string?>("--created-since") { Description = "Only mods first published on or after this date (yyyy-MM-dd, UTC)." };
        var minDownloads = new Option<int?>("--min-downloads") { Description = "Only mods with at least this many downloads." };
        var minEndorsements = new Option<int?>("--min-endorsements") { Description = "Only mods with at least this many endorsements." };
        var sort = new Option<string?>("--sort")
        {
            Description = "Order of the results, highest or newest first. Default: relevance when a phrase is given, otherwise downloads.",
        };
        sort.AcceptOnlyFromAmong(StringComparer.OrdinalIgnoreCase, "relevance", "downloads", "endorsements", "updated", "created");
        var limit = new Option<int>("--limit")
        {
            Description = $"How many mods to show (1-{SearchRequest.MaxLimit}).",
            DefaultValueFactory = _ => 20,
        };
        var offset = new Option<int>("--offset")
        {
            Description = $"How many matches to skip, for paging (0-{SearchRequest.MaxOffset}).",
        };
        var excludeAdult = new Option<bool>("--exclude-adult")
        {
            Description = "Leave out adult mods. By default they are included and marked [ADULT].",
        };

        var command = new Command(
            "search",
            """
            Search mods by phrase and filters. Always prints the total number of matches.

            Examples:
              nexus-lookup search --game kingdomcomedeliverance2 --phrase lockpicking --phrase "lock pick" --min-downloads 1000 --sort relevance
              nexus-lookup search --phrase "photo mode" --match title --updated-since 2026-06-01 --json
            """)
        {
            phrase, game, match, author, category, tag, updatedSince, createdSince,
            minDownloads, minEndorsements, sort, limit, offset, excludeAdult,
        };

        command.SetAction((parse, cancellationToken) => Runner.RunAsync(
            parse,
            () => catalog.SearchAsync(
                new SearchRequest
                {
                    Phrases = parse.GetValue(phrase) ?? [],
                    GameDomain = parse.GetValue(game),
                    Match = parse.GetValue(match)?.ToLowerInvariant() switch
                    {
                        "title" => MatchField.Title,
                        "description" => MatchField.Description,
                        _ => MatchField.Both,
                    },
                    Author = parse.GetValue(author),
                    Category = parse.GetValue(category),
                    Tag = parse.GetValue(tag),
                    UpdatedSince = ParseDate(parse.GetValue(updatedSince)),
                    CreatedSince = ParseDate(parse.GetValue(createdSince)),
                    MinDownloads = parse.GetValue(minDownloads),
                    MinEndorsements = parse.GetValue(minEndorsements),
                    Sort = parse.GetValue(sort)?.ToLowerInvariant() switch
                    {
                        "relevance" => ModSort.Relevance,
                        "downloads" => ModSort.Downloads,
                        "endorsements" => ModSort.Endorsements,
                        "updated" => ModSort.Updated,
                        "created" => ModSort.Created,
                        _ => null,
                    },
                    Limit = parse.GetValue(limit),
                    Offset = parse.GetValue(offset),
                    ExcludeAdult = parse.GetValue(excludeAdult),
                },
                cancellationToken),
            TextOutput.Search));

        return command;
    }

    // Dates are parsed by Core so every host reads them the same way. A bad date throws
    // InvalidInputException, which Runner reports like any other invalid input.
    private static DateTimeOffset? ParseDate(string? text) =>
        text is null ? null : DateInput.Parse(text);
}
