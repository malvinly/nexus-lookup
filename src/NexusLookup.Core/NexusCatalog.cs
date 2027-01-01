using System.Text.Json.Nodes;

namespace NexusLookup.Core;

/// <summary>
/// The operations a host can run against the Nexus Mods catalog. Each one validates its
/// request, sends one or more GraphQL queries and returns a typed result. Failures are
/// thrown as <see cref="NexusException"/> subtypes.
/// </summary>
public sealed class NexusCatalog(NexusGraphQlClient graphQl)
{
    /// <summary>Searches mods by phrase and filters.</summary>
    public async Task<SearchResult> SearchAsync(SearchRequest request, CancellationToken cancellationToken)
    {
        var search = request.Validated();

        var variables = new JsonObject
        {
            ["filter"] = FilterBuilder.ModsFilter(search),
            ["sort"] = FilterBuilder.ModsSort(search),
            ["count"] = search.Limit,
            ["offset"] = search.Offset,
        };

        // Filtering by a game domain that does not exist returns zero matches, which would
        // read as "no such mod". So when a game is given, the same request also looks the
        // game up: an unknown domain then fails with "game not found" instead.
        var gameVariable = "";
        var gameCheck = "";
        if (search.GameDomain is not null)
        {
            variables["domain"] = search.GameDomain;
            gameVariable = ", $domain: String!";
            gameCheck = "game(domainName: $domain) { id }";
        }

        var query = $$"""
            query($filter: ModsFilter, $sort: [ModsSort!], $count: Int, $offset: Int{{gameVariable}}) {
              {{gameCheck}}
              mods(filter: $filter, sort: $sort, count: $count, offset: $offset) {
                totalCount
                nodes {
                  modId name author summary version updatedAt downloads endorsements adultContent
                  game { domainName }
                }
              }
            }
            """;

        var data = await graphQl.QueryAsync<SearchData>(query, variables, cancellationToken);

        var mods = data.Mods.Nodes
            .Select(mod => new ModSummary(
                GameDomain: mod.Game.DomainName,
                ModId: mod.ModId,
                Name: mod.Name,
                Author: mod.Author,
                Summary: TextCleaner.ToSingleLine(mod.Summary),
                Version: mod.Version,
                UpdatedAt: mod.UpdatedAt,
                Downloads: mod.Downloads,
                Endorsements: mod.Endorsements,
                AdultContent: mod.AdultContent ?? false,
                Url: ModUrl(mod.Game.DomainName, mod.ModId)))
            .ToList();

        return new SearchResult(data.Mods.TotalCount, search.Offset, mods);
    }

    private static string ModUrl(string gameDomain, int modId) =>
        $"https://www.nexusmods.com/{gameDomain}/mods/{modId}";
}
