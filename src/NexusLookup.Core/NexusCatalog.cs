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
        else if (search.Phrases.Count > 0 && mods.Count > 0 && mods.Count < data.Mods.TotalCount)
        {
            // Every order hides something when only part of the matches is shown, and the
            // reader is about to name a mod or say that none exists. Only with phrases: without
            // them nothing is being matched, so no order can bury a match. A page past the last
            // match shows nothing, so there is nothing to over-read there either.
            // Measured live for relevance: with phrases that matched only descriptions, six of
            // the eleven most-downloaded Fallout 4 mods tested were outside the first 80. That
            // sample cannot show what downloads order hides, since it favours those very mods.
            var blindSpot = search.EffectiveSort switch
            {
                ModSort.Relevance => "relevance order puts title matches first, so a well-known mod can be far down the list. Sort by downloads as well",
                ModSort.Downloads or ModSort.Endorsements => "this order puts popular mods first, so a small or new mod can be far down the list. Look at relevance order as well",
                _ => "this order goes by date, not by how well a mod matches. Look at relevance and downloads order as well",
            };
            caveats.Add($"More mods match than are shown, and {blindSpot} before naming a mod or concluding that none exists.");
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
            .OrderBy(f => IsOldUpload(f.Category))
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
            // newest mod first within one game, and lowest first means oldest first, which the
            // caller can ask for. Mod IDs are numbered per game, so across games the
            // order says nothing useful. The other two keys keep a mod's archives together and in a
            // fixed order. The file ID stays highest first in both orders on purpose: a mod's newest
            // upload, usually its current one, then comes before its old ones and is less likely to
            // fall on a later page. Paths inside one archive still tie, so their order between pages is the API's.
            ["sort"] = new JsonArray(
                new JsonObject { ["modId"] = new JsonObject { ["direction"] = find.OldestFirst ? "ASC" : "DESC" } },
                new JsonObject { ["gameId"] = new JsonObject { ["direction"] = "ASC" } },
                new JsonObject { ["fileId"] = new JsonObject { ["direction"] = "DESC" } }),
            ["count"] = find.Limit,
            ["offset"] = find.Offset,
        };

        var files = (await graphQl.QueryAsync<FileContentsData>(filesQuery, filesVariables, cancellationToken))
            .ModFileContents;

        // The file search returns IDs only. One more call fetches the mods involved (their names,
        // the adult flag, the status that says whether a mod is published and, when no game was
        // given, the domain needed to build a link) and the category of each upload, which says
        // whether a match is in a current file or an old one.
        // If that call fails the whole command fails. A result without those would be easy to misread.
        // Several paths can be inside one upload, so uploads are counted once each.
        var groups = files.Nodes.GroupBy(f => (f.GameId, f.ModId)).ToList();
        var uploads = files.Nodes.Select(f => (f.GameId, f.FileId)).Distinct().ToList();
        var (mods, categories) = await LookUpAsync(groups.Select(g => g.Key).ToList(), uploads, cancellationToken);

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
                    // The schema declares status as free text, not an enum like the upload
                    // category, so it is cleaned like any other short text. "show" does the same.
                    Status: mod is null ? null : TextCleaner.Label(mod.Status),
                    Url: domain is null ? null : ModUrl(domain, modId),
                    Files: group
                        .Select(f => new FileMatch(
                            f.FileId,
                            TextCleaner.Label(f.FilePath),
                            f.FileSize,
                            categories.GetValueOrDefault((f.GameId, f.FileId))))
                        .ToList());
            })
            .ToList();

        var caveats = new List<string>();
        if (files.TotalCount == 0)
        {
            // The second reason was seen live: some recently uploaded mods had no rows in the
            // file index at all, while other mods of the same age did. The cause is not known.
            caveats.Add("No match does not prove that no mod changes this file: files packed inside archives such as .pak are not listed, and some mods are not in the file index at all.");
        }
        else
        {
            if (game is null)
            {
                caveats.Add($"All games were searched, so the order of these results means nothing. Give a game to get its {(find.OldestFirst ? "oldest" : "newest")} mods first.");
            }

            // The order decides which mods a partial result holds, and the same offset means
            // other files in the other order. So a partial result says which order it is in.
            // A page past the last match lists nothing, so it has no order to describe.
            var isPartial = files.Nodes.Count > 0 && files.Nodes.Count < files.TotalCount;
            if (isPartial && find.OldestFirst)
            {
                // Said with or without a game: a paging hint followed without the order would
                // jump to the other end of the list.
                caveats.Add("Not all matches are shown, and they are in oldest-first order: keep that order when paging, because the same offset means other files in the default order.");
            }
            else if (isPartial && game is not null)
            {
                // "Usually among the oldest" is only claimed for a file that belongs to one mod.
                // A base-game file has no original mod, and the oldest mods may be abandoned ones.
                caveats.Add("Not all matches are shown. They are listed newest mod first. If the file belongs to one particular mod, such as a plugin named after it, that mod is usually among the oldest: list the oldest first to reach it.");
            }

            // Checked against the live API: the file index also covers uploads a mod has since
            // replaced. In one sample, 45 of the 65 matching uploads were old or archived.
            var old = uploads.Count(u => categories.TryGetValue(u, out var category) && IsOldUpload(category));
            if (old > 0)
            {
                // A mod's matches can be split across pages: its current upload may be on the
                // page before or after. So the conclusion about a whole mod is only offered
                // with that warning when this page is not everything.
                var partial = files.Nodes.Count < files.TotalCount
                    ? " Not all matches are shown here, so a mod's current upload may be on another page."
                    : "";
                caveats.Add($"Not current: {old} of the {uploads.Count} uploads shown (marked OLD_VERSION, ARCHIVED or REMOVED). A mod with no match in a current upload may no longer ship the file.{partial}");
            }

            // "Unknown" also covers a category this code has never seen. The API can change
            // without warning, and counting a new category as current would be a guess.
            var unknown = uploads.Count(u =>
                !categories.TryGetValue(u, out var category) || (!IsOldUpload(category) && !IsCurrentUpload(category)));
            if (unknown > 0)
            {
                caveats.Add($"Unknown: {unknown} of the {uploads.Count} uploads shown could not be looked up or have an unfamiliar category, so it is not known whether they are current.");
            }
        }

        // Checked live: the lookup also returns mods that are hidden, removed or were never
        // published, and the file index still lists their files. Such a mod cannot be opened
        // or found by search, so it must not pass for one a user can get.
        var unavailable = matches.Count(m => m.Status is not null && ModStatus.IsUnavailable(m.Status));
        if (unavailable > 0)
        {
            caveats.Add($"Not available: the status hidden, removed, not_published or wastebinned is shown for {unavailable} of the {groups.Count} mods listed. Such a mod is not offered for download.");
        }

        // A status this code has never seen is not called unavailable. As with an unfamiliar
        // upload category, that would be a guess, and a wrong one would hide a mod that exists.
        var unknownStatus = matches.Count(m => m.Status is not (null or ModStatus.Published) && !ModStatus.IsUnavailable(m.Status));
        if (unknownStatus > 0)
        {
            caveats.Add($"Unknown status: a status this tool does not know is shown for {unknownStatus} of the {groups.Count} mods listed, so it is not known whether they can be downloaded.");
        }

        // The lookup leaves out IDs it has no mod for. Those are still listed, by ID, so say
        // what is unknown about them.
        var notLookedUp = groups.Count(group => !mods.ContainsKey(group.Key));
        if (notLookedUp > 0)
        {
            caveats.Add($"{notLookedUp} of the {groups.Count} mods listed could not be looked up (the API returned nothing for them), so their names, status and adult flag are unknown.");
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
    /// The second half of find-file, in one request: the mods for a set of (game ID, mod ID)
    /// pairs (name, author, downloads, adult flag, status and game domain) and the category of
    /// each upload. Mods and uploads the API does not return are left out of the dictionaries.
    /// </summary>
    private async Task<(Dictionary<(int GameId, int ModId), LegacyMod> Mods, Dictionary<(int GameId, int FileId), string> Categories)> LookUpAsync(
        IReadOnlyList<(int GameId, int ModId)> modIds,
        IReadOnlyList<(int GameId, int FileId)> uploads,
        CancellationToken cancellationToken)
    {
        if (modIds.Count == 0)
        {
            return ([], []);
        }

        const string query = """
            query($ids: [CompositeIdInput!]!, $modCount: Int, $uids: [ID!]!, $fileCount: Int) {
              legacyMods(ids: $ids, count: $modCount) {
                totalCount
                nodes { modId name author downloads adultContent status game { id domainName } }
              }
              modFilesByUid(uids: $uids, count: $fileCount) {
                totalCount
                nodes { fileId category game { id } }
              }
            }
            """;

        var variables = new JsonObject
        {
            ["ids"] = new JsonArray(modIds
                .Select(id => (JsonNode)new JsonObject { ["gameId"] = id.GameId, ["modId"] = id.ModId })
                .ToArray()),
            // Without an explicit count the API returns only its default page of 20. Every ID
            // must come back in this one call: a mod or upload cut off by paging would be
            // reported as one that could not be looked up. The caller's limit of 80 files keeps
            // both lists at 80 or fewer, and 80 uploads did come back in one call when checked.
            // The check after the call catches a cut-off page if the API ever changes.
            ["modCount"] = modIds.Count,
            // An upload's uid is built like a mod's: (gameId << 32) | fileId. Checked live.
            ["uids"] = new JsonArray(uploads
                .Select(u => (JsonNode)(((long)u.GameId << 32) | (uint)u.FileId).ToString(CultureInfo.InvariantCulture))
                .ToArray()),
            ["fileCount"] = uploads.Count,
        };

        FileLookupData data;
        try
        {
            data = await graphQl.QueryAsync<FileLookupData>(query, variables, cancellationToken);
        }
        catch (NotFoundException ex)
        {
            // The API normally just leaves unknown mods and uploads out. If it ever answers
            // "not found" here, that must not reach the caller as such: the file search itself
            // found matches, and "not found" would read as "no such game or mod".
            throw new ApiException($"Looking up the matching mods and uploads failed: {ex.Message}", innerException: ex);
        }

        // "totalCount" is how many of the IDs the API found. Checked live for both lists: 61
        // mod IDs, 15 of them unknown, gave a total of 46 and 46 rows. Fewer rows than the
        // total means it cut the page short, and the missing ones must not pass for unknown mods.
        if (data.LegacyMods.Nodes.Count < data.LegacyMods.TotalCount
            || data.ModFilesByUid.Nodes.Count < data.ModFilesByUid.TotalCount)
        {
            throw new ApiException("Looking up the matching mods and uploads returned only part of its results. The Nexus Mods API may have changed.");
        }

        // Filled with the indexer rather than ToDictionary, which would throw if the API ever
        // returned the same mod or upload twice.
        var mods = new Dictionary<(int GameId, int ModId), LegacyMod>();
        foreach (var mod in data.LegacyMods.Nodes)
        {
            mods[(mod.Game.Id, mod.ModId)] = mod;
        }

        var categories = new Dictionary<(int GameId, int FileId), string>();
        foreach (var file in data.ModFilesByUid.Nodes)
        {
            categories[(file.Game.Id, file.FileId)] = file.Category;
        }

        return (mods, categories);
    }

    /// <summary>
    /// True for the categories Nexus gives an upload that the author has replaced or withdrawn.
    /// The category names are also written out in the find-file caveat above, the FileMatch
    /// documentation, the find-file help text, the README and the skill: change them together.
    /// "show" only uses this to sort, so there an unfamiliar category sorts with the current files.
    /// </summary>
    private static bool IsOldUpload(string category) => category is "OLD_VERSION" or "ARCHIVED" or "REMOVED";

    /// <summary>
    /// True for the categories of uploads a mod offers today. A category in neither list is
    /// one this code does not know, and find-file reports it as unknown rather than guess.
    /// </summary>
    private static bool IsCurrentUpload(string category) => category is "MAIN" or "UPDATE" or "OPTIONAL" or "MISCELLANEOUS";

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
