using System.Globalization;
using System.Text.Json.Nodes;

namespace NexusLookup.Core;

/// <summary>
/// The operations a host can run against the Nexus Mods catalog. Each one validates its
/// request, sends one or more GraphQL queries and returns a typed result. Failures are
/// thrown as <see cref="NexusException"/> subtypes.
/// </summary>
public sealed class NexusCatalog(NexusGraphQlClient graphQl)
{
    // How many requirements "show" asks for. The result carries the real totals, so a cap is visible.
    private const int MaxRequirements = 50;
    private const int MaxRequiredBy = 20;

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

        // The API answers an unknown domain with a "not found" error, which the client has
        // already thrown. This covers a plain null too, so it can never pass as "0 matches".
        if (search.GameDomain is not null && data.Game is null)
        {
            throw new NotFoundException($"Game not found: {search.GameDomain}");
        }

        var mods = data.Mods.Nodes
            .Select(mod => new ModSummary(
                GameDomain: mod.Game.DomainName,
                ModId: mod.ModId,
                Name: TextCleaner.Label(mod.Name),
                Author: NullIfEmpty(TextCleaner.Label(mod.Author)),
                Summary: TextCleaner.ToSingleLine(mod.Summary),
                Version: TextCleaner.Label(mod.Version),
                UpdatedAt: mod.UpdatedAt,
                Downloads: mod.Downloads,
                Endorsements: mod.Endorsements,
                AdultContent: mod.AdultContent ?? false,
                Url: ModUrl(mod.Game.DomainName, mod.ModId)))
            .ToList();

        // An empty result is where a reader is most likely to conclude too much. The sentence
        // is the same for every search, so it must only claim what is true of all of them: it
        // cannot say which fields were searched or which filter ruled a mod out.
        var caveats = new List<string>();
        if (data.Mods.TotalCount == 0)
        {
            caveats.Add("No match is not proof that no such mod exists: it only means nothing matched this exact search. Try shorter phrases and synonyms, search both titles and descriptions, use fewer filters, and check the spelling of any author, category or tag.");
        }

        return new SearchResult(data.Mods.TotalCount, search.Offset, mods, caveats);
    }

    /// <summary>Finds games by name, to learn a game's domain name and numeric ID.</summary>
    public async Task<GamesResult> FindGamesAsync(GamesRequest request, CancellationToken cancellationToken)
    {
        var games = request.Validated();

        const string query = """
            query($filter: GamesSearchFilter, $sort: [GamesSearchSort!], $count: Int) {
              games(filter: $filter, sort: $sort, count: $count) {
                totalCount
                nodes { id name domainName modCount }
              }
            }
            """;

        var variables = new JsonObject
        {
            ["filter"] = FilterBuilder.GamesFilter(games.Name),
            // Most downloaded first, so "skyrim" lists Special Edition ahead of the console ports.
            ["sort"] = new JsonArray(new JsonObject { ["downloads"] = new JsonObject { ["direction"] = "DESC" } }),
            ["count"] = games.Limit,
        };

        var data = await graphQl.QueryAsync<GamesData>(query, variables, cancellationToken);

        // This is usually the first command run. A bare "0 games" invites the conclusion that
        // Nexus Mods does not host the game, when the name was only typed differently. The
        // sentence does not say how names are matched: the API also finds some abbreviations
        // ("KCD2" works), and which ones is not documented.
        var caveats = new List<string>();
        if (data.Games.TotalCount == 0)
        {
            caveats.Add("No match does not mean Nexus Mods lacks the game. Try one distinctive word of its official name.");
        }

        return new GamesResult(
            data.Games.TotalCount,
            data.Games.Nodes
                .Select(g => new GameInfo(g.Id, TextCleaner.Label(g.Name), g.DomainName, g.ModCount))
                .ToList(),
            caveats);
    }

    /// <summary>Gets one mod's details: description, tags, requirements and files.</summary>
    public async Task<ModDetails> GetModAsync(ShowRequest request, CancellationToken cancellationToken)
    {
        var show = request.Validated();

        // The mod queries want the game's numeric ID, so the domain is resolved first.
        var game = await GetGameAsync(show.GameDomain, cancellationToken);

        var query = $$"""
            query($game: ID!, $mod: ID!) {
              mod(gameId: $game, modId: $mod) {
                modId name summary description author uploader { name } version status category
                adultContent createdAt updatedAt downloads endorsements
                tags { name }
                modRequirements {
                  dlcRequirements { gameExpansion { name } }
                  nexusRequirements(count: {{MaxRequirements}}) {
                    totalCount
                    nodes { modId gameId modName url notes externalRequirement }
                  }
                  modsRequiringThisMod(count: {{MaxRequiredBy}}) {
                    totalCount
                    nodes { modId gameId modName url notes externalRequirement }
                  }
                }
              }
              modFiles(gameId: $game, modId: $mod) {
                fileId name version category date sizeInBytes uri description totalDownloads
              }
            }
            """;

        var variables = new JsonObject
        {
            ["game"] = game.Id.ToString(CultureInfo.InvariantCulture),
            ["mod"] = show.ModId.ToString(CultureInfo.InvariantCulture),
        };

        var data = await graphQl.QueryAsync<ShowData>(query, variables, cancellationToken);
        var mod = data.Mod;

        var fullDescription = TextCleaner.ToPlainText(mod.Description);
        var (description, truncated) = TextCleaner.Truncate(fullDescription, show.MaxDescriptionChars);

        // Current files before old versions, newest first within each, so the cap keeps what matters.
        var files = data.ModFiles
            .OrderBy(f => f.Category is "OLD_VERSION" or "ARCHIVED" or "REMOVED")
            .ThenByDescending(f => f.Date)
            .Take(show.MaxFiles)
            .Select(f => new ModFileInfo(
                FileId: f.FileId,
                Name: TextCleaner.Label(f.Name),
                Version: TextCleaner.Label(f.Version),
                Category: f.Category,
                UploadedAt: DateTimeOffset.FromUnixTimeSeconds(f.Date),
                SizeBytes: f.SizeInBytes,
                FileName: TextCleaner.Label(f.Uri),
                Description: NullIfEmpty(TextCleaner.ToSingleLine(f.Description)),
                Downloads: f.TotalDownloads))
            .ToList();

        return new ModDetails
        {
            GameDomain = game.DomainName,
            GameName = TextCleaner.Label(game.Name),
            GameId = game.Id,
            ModId = mod.ModId,
            Name = TextCleaner.Label(mod.Name),
            Summary = TextCleaner.ToSingleLine(mod.Summary),
            Author = NullIfEmpty(TextCleaner.Label(mod.Author)),
            Uploader = TextCleaner.Label(mod.Uploader.Name),
            Version = TextCleaner.Label(mod.Version),
            Status = TextCleaner.Label(mod.Status),
            Category = TextCleaner.Label(mod.Category),
            AdultContent = mod.AdultContent ?? false,
            CreatedAt = mod.CreatedAt,
            UpdatedAt = mod.UpdatedAt,
            Downloads = mod.Downloads,
            Endorsements = mod.Endorsements,
            Url = ModUrl(game.DomainName, mod.ModId),
            Tags = mod.Tags.Select(t => TextCleaner.Label(t.Name)).ToList(),
            Description = description,
            DescriptionLength = fullDescription.Length,
            DescriptionTruncated = truncated,
            Requirements = mod.ModRequirements.NexusRequirements.Nodes.Select(r => ToRequirement(r, game)).ToList(),
            RequirementCount = mod.ModRequirements.NexusRequirements.TotalCount,
            DlcRequirements = mod.ModRequirements.DlcRequirements.Select(d => TextCleaner.Label(d.GameExpansion.Name)).ToList(),
            RequiredBy = mod.ModRequirements.ModsRequiringThisMod.Nodes.Select(r => ToRequirement(r, game)).ToList(),
            RequiredByCount = mod.ModRequirements.ModsRequiringThisMod.TotalCount,
            Files = files,
            FileCount = data.ModFiles.Count,
        };
    }

    /// <summary>Finds mods whose archives contain a file name or path, grouped by mod.</summary>
    public async Task<FindFileResult> FindFileAsync(FindFileRequest request, CancellationToken cancellationToken)
    {
        var find = request.Validated();

        // The file search filters by numeric game ID, so a given domain is resolved first.
        var game = find.GameDomain is null ? null : await GetGameAsync(find.GameDomain, cancellationToken);

        const string filesQuery = """
            query($filter: ModFileContentSearchFilter, $sort: [ModFileContentSearchSort!], $count: Int, $offset: Int) {
              modFileContents(filter: $filter, sort: $sort, count: $count, offset: $offset) {
                totalCount
                nodes { gameId modId fileId filePath fileSize }
              }
            }
            """;

        var filesVariables = new JsonObject
        {
            ["filter"] = FilterBuilder.FileContentsFilter(find.Pattern, game?.Id),
            // The API cannot sort files by relevance, only by these IDs. Highest mod ID first means
            // newest mod first within one game. Mod IDs are numbered per game, so across games the
            // order says nothing useful. The other two keys keep a mod's archives together and in a
            // fixed order. Paths inside one archive still tie, so their order between pages is the API's.
            ["sort"] = new JsonArray(
                new JsonObject { ["modId"] = new JsonObject { ["direction"] = "DESC" } },
                new JsonObject { ["gameId"] = new JsonObject { ["direction"] = "ASC" } },
                new JsonObject { ["fileId"] = new JsonObject { ["direction"] = "DESC" } }),
            ["count"] = find.Limit,
            ["offset"] = find.Offset,
        };

        var files = (await graphQl.QueryAsync<FileContentsData>(filesQuery, filesVariables, cancellationToken))
            .ModFileContents;

        // The file search returns IDs only. One more call fetches the mods involved: their names,
        // and also the adult flag and, when no game was given, the domain needed to build a link.
        // If that call fails the whole command fails. A result without those would be easy to misread.
        var groups = files.Nodes.GroupBy(f => (f.GameId, f.ModId)).ToList();
        var mods = await GetModsByIdAsync(groups.Select(g => g.Key).ToList(), cancellationToken);

        var matches = groups
            .Select(group =>
            {
                var (gameId, modId) = group.Key;
                mods.TryGetValue(group.Key, out var mod);
                var domain = mod?.Game.DomainName ?? game?.DomainName;

                return new ModFileMatches(
                    GameId: gameId,
                    GameDomain: domain,
                    ModId: modId,
                    Name: mod is null ? null : TextCleaner.Label(mod.Name),
                    Author: NullIfEmpty(TextCleaner.Label(mod?.Author)),
                    Downloads: mod?.Downloads,
                    AdultContent: mod?.AdultContent,
                    Url: domain is null ? null : ModUrl(domain, modId),
                    Files: group.Select(f => new FileMatch(f.FileId, TextCleaner.Label(f.FilePath), f.FileSize)).ToList());
            })
            .ToList();

        var caveats = new List<string>();
        if (files.TotalCount == 0)
        {
            caveats.Add("No match does not prove that no mod changes this file: files packed inside archives such as .pak are not listed.");
        }
        else
        {
            if (game is null)
            {
                caveats.Add("All games were searched, so the order of these results means nothing. Give a game to get its newest mods first.");
            }

            // Checked against the live API: the file index also covers uploads a mod has since
            // replaced (for one mod, 20 of its 27 indexed uploads were old or archived), and a
            // match does not say which kind it is.
            caveats.Add("A match can come from an old or archived upload, so it does not prove the mod's current files still contain it. The mod's own file list shows which uploads are current.");
        }

        // The lookup leaves out mods it cannot return, which is normal for hidden or removed
        // mods. Those are still listed, by ID, so say what is unknown about them.
        var notLookedUp = groups.Count(group => !mods.ContainsKey(group.Key));
        if (notLookedUp > 0)
        {
            caveats.Add($"{notLookedUp} of the {groups.Count} mods listed could not be looked up (hidden or removed mods cannot be), so their names and adult status are unknown.");
        }

        return new FindFileResult(files.TotalCount, find.Offset, files.Nodes.Count, matches, caveats);
    }

    /// <summary>Resolves a game domain to the game, or throws <see cref="NotFoundException"/>.</summary>
    private async Task<GameNode> GetGameAsync(string domain, CancellationToken cancellationToken)
    {
        const string query = "query($domain: String!) { game(domainName: $domain) { id name domainName } }";

        var data = await graphQl.QueryAsync<GameData>(
            query, new JsonObject { ["domain"] = domain }, cancellationToken);

        // The API normally answers an unknown domain with a "not found" error, which the client
        // has already turned into NotFoundException. This covers a plain null as well.
        return data.Game ?? throw new NotFoundException($"Game not found: {domain}");
    }

    /// <summary>
    /// Looks up the mods for a set of (game ID, mod ID) pairs: name, author, downloads, adult
    /// flag and game domain. Mods the API does not return are left out.
    /// </summary>
    private async Task<Dictionary<(int GameId, int ModId), LegacyMod>> GetModsByIdAsync(
        IReadOnlyList<(int GameId, int ModId)> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        const string query = """
            query($ids: [CompositeIdInput!]!, $count: Int) {
              legacyMods(ids: $ids, count: $count) {
                totalCount
                nodes { modId name author downloads adultContent game { id domainName } }
              }
            }
            """;

        var variables = new JsonObject
        {
            ["ids"] = new JsonArray(ids
                .Select(id => (JsonNode)new JsonObject { ["gameId"] = id.GameId, ["modId"] = id.ModId })
                .ToArray()),
            // Without an explicit count the API returns only its default page. Every ID must
            // come back in this one call: a mod cut off by paging would be reported as hidden.
            // The caller's limit of 80 files keeps the list within the API's cap of 80.
            ["count"] = ids.Count,
        };

        LegacyModsData data;
        try
        {
            data = await graphQl.QueryAsync<LegacyModsData>(query, variables, cancellationToken);
        }
        catch (NotFoundException ex)
        {
            // The API normally just leaves unknown mods out. If it ever answers "not found" here,
            // that must not reach the caller as such: the file search itself found matches, and
            // "not found" would read as "no such game or mod".
            throw new ApiException($"Looking up the matching mods failed: {ex.Message}", innerException: ex);
        }

        // Filled with the indexer rather than ToDictionary, which would throw if the API ever
        // returned the same mod twice.
        var mods = new Dictionary<(int GameId, int ModId), LegacyMod>();
        foreach (var mod in data.LegacyMods.Nodes)
        {
            mods[(mod.Game.Id, mod.ModId)] = mod;
        }

        return mods;
    }

    private static ModRequirement ToRequirement(RequirementNode requirement, GameNode game)
    {
        // The API leaves "url" empty for mods hosted on Nexus, so build it from the IDs.
        // That only works for mods of the same game, because only this game's domain is known here.
        // A requirement from outside Nexus has no mod page (its mod ID is 0), so it never gets one.
        var url = NullIfEmpty(TextCleaner.Label(requirement.Url));
        if (url is null
            && !requirement.ExternalRequirement
            && requirement.GameId == game.Id.ToString(CultureInfo.InvariantCulture)
            && int.TryParse(requirement.ModId, NumberStyles.None, CultureInfo.InvariantCulture, out var modId)
            && modId > 0)
        {
            url = ModUrl(game.DomainName, modId);
        }

        return new ModRequirement(
            Name: TextCleaner.Label(requirement.ModName),
            Url: url,
            Notes: NullIfEmpty(TextCleaner.ToSingleLine(requirement.Notes)),
            External: requirement.ExternalRequirement);
    }

    private static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    private static string ModUrl(string gameDomain, int modId) =>
        $"https://www.nexusmods.com/{gameDomain}/mods/{modId}";
}
