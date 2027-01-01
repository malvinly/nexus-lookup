using System.Text.Json.Nodes;

namespace NexusLookup.Core;

/// <summary>
/// Builds the filter and sort objects the GraphQL API expects. Nothing here touches
/// the network, so the shapes can be unit tested on their own.
///
/// Filters are built as JsonObject rather than typed classes because the shape is
/// dynamic: fields are optional and groups nest. A filter looks like this:
///
///   { "op": "AND",
///     "gameDomainName": [{ "value": "skyrim", "op": "EQUALS" }],
///     "filter": [ { "op": "OR", ...a nested group... } ] }
///
/// Each field holds a list of { value, op } entries, and "op" on the group says
/// whether its entries and nested groups are combined with AND or OR.
/// </summary>
internal static class FilterBuilder
{
    /// <summary>Expects a request that has already been through <see cref="SearchRequest.Validated"/>.</summary>
    public static JsonObject ModsFilter(SearchRequest request)
    {
        var filter = new JsonObject { ["op"] = "AND" };
        var groups = new JsonArray();

        if (request.GameDomain is { } game)
        {
            filter["gameDomainName"] = One(game, "EQUALS");
        }

        if (request.Phrases.Count > 0)
        {
            groups.Add(PhraseGroup(request.Phrases, request.Match));
        }

        if (request.Author is { } author)
        {
            // "author" is free text typed by the uploader and "uploader" is the account name.
            // People know a modder by either, so match both.
            groups.Add(new JsonObject
            {
                ["op"] = "OR",
                ["author"] = One(author, "WILDCARD"),
                ["uploader"] = One(author, "WILDCARD"),
            });
        }

        // WILDCARD is a case-insensitive "contains". EQUALS on these fields is case-sensitive,
        // which would make "gameplay" silently match nothing.
        if (request.Category is { } category)
        {
            filter["categoryName"] = One(category, "WILDCARD");
        }

        if (request.Tag is { } tag)
        {
            filter["tag"] = One(tag, "WILDCARD");
        }

        if (request.UpdatedSince is { } updatedSince)
        {
            filter["updatedAt"] = One(DateInput.ToUnixSeconds(updatedSince), "GTE");
        }

        if (request.CreatedSince is { } createdSince)
        {
            filter["createdAt"] = One(DateInput.ToUnixSeconds(createdSince), "GTE");
        }

        if (request.MinDownloads is { } minDownloads)
        {
            filter["downloads"] = One(minDownloads, "GTE");
        }

        if (request.MinEndorsements is { } minEndorsements)
        {
            filter["endorsements"] = One(minEndorsements, "GTE");
        }

        if (request.ExcludeAdult)
        {
            filter["adultContent"] = One(false, "EQUALS");
        }

        if (groups.Count > 0)
        {
            filter["filter"] = groups;
        }

        return filter;
    }

    public static JsonArray ModsSort(SearchRequest request)
    {
        // Relevance only means something when there is text to be relevant to.
        var sort = request.Sort ?? (request.Phrases.Count > 0 ? ModSort.Relevance : ModSort.Downloads);

        var field = sort switch
        {
            ModSort.Relevance => "relevance",
            ModSort.Downloads => "downloads",
            ModSort.Endorsements => "endorsements",
            ModSort.Updated => "updatedAt",
            ModSort.Created => "createdAt",
            _ => throw new InvalidInputException($"Unknown sort '{sort}'."),
        };

        return [new JsonObject { [field] = new JsonObject { ["direction"] = "DESC" } }];
    }

    /// <summary>The filter for <c>modFileContents</c>. A pattern with a slash is matched against the whole path.</summary>
    public static JsonObject FileContentsFilter(string pattern, int? gameId)
    {
        var filter = new JsonObject { ["op"] = "AND" };

        if (gameId is { } id)
        {
            filter["gameId"] = One(id, "EQUALS");
        }

        var field = pattern.Contains('/') ? "filePathWildcard" : "fileNameWildcard";
        filter[field] = One(pattern, "WILDCARD");

        return filter;
    }

    public static JsonObject GamesFilter(string name) =>
        new() { ["name"] = One(name, "WILDCARD") };

    /// <summary>
    /// One OR group holding every phrase in every field being searched. Entries in the same
    /// field are ORed too (checked against the live API: "lockpicking" alone matched 63 mods,
    /// "lock pick" alone 13, and both together 70).
    /// </summary>
    private static JsonObject PhraseGroup(IReadOnlyList<string> phrases, MatchField match)
    {
        var group = new JsonObject { ["op"] = "OR" };

        if (match is MatchField.Both or MatchField.Title)
        {
            // Two title fields, because each finds mods the other misses. "nameStemmed" matches
            // word forms ("lockpicking" finds "Lockpicker") and "name" matches inside words
            // ("lockpick" finds "AutoLockpick").
            group["nameStemmed"] = Each(phrases, "MATCHES");
            group["name"] = Each(phrases, "WILDCARD");
        }

        if (match is MatchField.Both or MatchField.Description)
        {
            group["description"] = Each(phrases, "MATCHES");
        }

        // A MatchField member that is not handled above would leave the group without any
        // phrase in it, and the search would quietly match everything.
        if (group.Count == 1)
        {
            throw new ArgumentOutOfRangeException(nameof(match), match, "Unknown match field.");
        }

        return group;
    }

    private static JsonArray One(JsonNode value, string op) =>
        [new JsonObject { ["value"] = value, ["op"] = op }];

    private static JsonArray Each(IReadOnlyList<string> values, string op) =>
        new(values.Select(value => (JsonNode)new JsonObject { ["value"] = value, ["op"] = op }).ToArray());
}
