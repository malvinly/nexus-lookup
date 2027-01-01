namespace NexusLookup.Core.Tests;

/// <summary>
/// A test that calls the real Nexus Mods API. It is skipped unless the environment
/// variable NEXUS_LOOKUP_LIVE is set to 1, so a plain "dotnet test" never touches the
/// network.
/// </summary>
public sealed class LiveFactAttribute : FactAttribute
{
    public LiveFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("NEXUS_LOOKUP_LIVE") != "1")
        {
            Skip = "Live API test. Set NEXUS_LOOKUP_LIVE=1 to run it.";
        }
    }
}

/// <summary>
/// A few smoke tests against the live API. Counts drift as mods are added, so the
/// assertions are loose: they check relationships, not exact numbers.
/// </summary>
public class LiveTests
{
    private const string Kcd2 = "kingdomcomedeliverance2";

    private static NexusCatalog CreateCatalog()
    {
        // Redirects off, as both clients ask of every host.
        var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };

        // The key is only needed by the test of deps, which fails with a clear message without it.
        var options = new NexusClientOptions
        {
            ApplicationVersion = "0.0.0-tests",
            ApiKey = Environment.GetEnvironmentVariable("NEXUSMODS_API_KEY"),
        };

        return new NexusCatalog(new NexusGraphQlClient(http, options), new NexusRestClient(http, options));
    }

    [LiveFact]
    public async Task Title_or_description_finds_far_more_than_title_alone()
    {
        var catalog = CreateCatalog();

        var title = await catalog.SearchAsync(
            new SearchRequest { GameDomain = Kcd2, Phrases = ["lockpicking"], Match = MatchField.Title, Limit = 1 },
            CancellationToken.None);
        var both = await catalog.SearchAsync(
            new SearchRequest { GameDomain = Kcd2, Phrases = ["lockpicking"], Limit = 1 },
            CancellationToken.None);

        // On 2027-01-01 these were 14 and 63.
        Assert.True(title.TotalCount > 0);
        Assert.True(both.TotalCount > title.TotalCount * 2, $"title {title.TotalCount}, both {both.TotalCount}");
    }

    [LiveFact]
    public async Task A_second_phrase_widens_the_search()
    {
        var catalog = CreateCatalog();

        var one = await catalog.SearchAsync(
            new SearchRequest { GameDomain = Kcd2, Phrases = ["lockpicking"], Limit = 1 }, CancellationToken.None);
        var two = await catalog.SearchAsync(
            new SearchRequest { GameDomain = Kcd2, Phrases = ["lockpicking", "lock pick"], Limit = 1 }, CancellationToken.None);

        // Strictly more: on 2027-01-01 these were 63 and 70. Equal counts would mean the
        // second phrase was ignored.
        Assert.True(two.TotalCount > one.TotalCount, $"one {one.TotalCount}, two {two.TotalCount}");
    }

    [LiveFact]
    public async Task A_well_known_mod_is_on_the_first_page_of_a_default_search()
    {
        var result = await CreateCatalog().SearchAsync(
            new SearchRequest { GameDomain = Kcd2, Phrases = ["lockpicking"] }, CancellationToken.None);

        // "The Master Lockpicker" (mod 157) was third on 2027-01-01. If relevance order ever
        // buried title matches under description matches, existence checks would miss mods.
        Assert.Contains(result.Mods, m => m.ModId == 157);
    }

    [LiveFact]
    public async Task A_full_page_of_real_mods_deserializes_and_paging_moves_on()
    {
        var catalog = CreateCatalog();

        // 80 real rows exercise the "the API must send this field" assumptions far better than one.
        var first = await catalog.SearchAsync(
            new SearchRequest { GameDomain = Kcd2, Limit = SearchRequest.MaxLimit }, CancellationToken.None);
        var second = await catalog.SearchAsync(
            new SearchRequest { GameDomain = Kcd2, Limit = SearchRequest.MaxLimit, Offset = SearchRequest.MaxLimit },
            CancellationToken.None);

        Assert.Equal(SearchRequest.MaxLimit, first.Mods.Count);
        Assert.Equal(SearchRequest.MaxLimit, second.Mods.Count);
        Assert.Empty(first.Mods.Select(m => m.ModId).Intersect(second.Mods.Select(m => m.ModId)));

        // The default sort without a phrase is downloads, highest first.
        Assert.True(first.Mods[0].Downloads >= first.Mods[^1].Downloads);
    }

    [LiveFact]
    public async Task An_unknown_game_is_not_found()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => CreateCatalog().SearchAsync(
            new SearchRequest { GameDomain = "no-such-game-zzz", Phrases = ["anything"] }, CancellationToken.None));
    }

    [LiveFact]
    public async Task Games_resolves_a_name_to_its_domain_and_id()
    {
        var result = await CreateCatalog().FindGamesAsync(
            new GamesRequest { Name = "kingdom come" }, CancellationToken.None);

        Assert.Contains(result.Games, g => g is { DomainName: Kcd2, Id: 7286 });
    }

    [LiveFact]
    public async Task Show_returns_a_mod_with_files()
    {
        var mod = await CreateCatalog().GetModAsync(
            new ShowRequest { GameDomain = Kcd2, ModId = 157 }, CancellationToken.None);

        Assert.Equal("The Master Lockpicker", mod.Name);
        Assert.NotEmpty(mod.Description);
        Assert.NotEmpty(mod.Files);
    }

    [LiveFact]
    public async Task Show_reads_mods_that_have_requirements()
    {
        // Mod 14 ("Unlimited Saving II") had mods requiring it on 2027-01-01.
        var mod = await CreateCatalog().GetModAsync(
            new ShowRequest { GameDomain = Kcd2, ModId = 14 }, CancellationToken.None);

        Assert.True(mod.RequiredByCount > 0);
        Assert.NotEmpty(mod.RequiredBy);
        Assert.All(mod.RequiredBy, r => Assert.StartsWith("https://www.nexusmods.com/", r.Url));
    }

    [LiveFact]
    public async Task Find_file_returns_named_mods()
    {
        var result = await CreateCatalog().FindFileAsync(
            new FindFileRequest { Pattern = "rpg_param", GameDomain = Kcd2, Limit = 80 }, CancellationToken.None);

        Assert.True(result.TotalFiles > 0);
        Assert.Contains(result.Mods, m => m.Name is not null);

        // The category lookup: more uploads than the API's default page of 20, nearly all of
        // them resolved, and at least one old one under a name this tool knows.
        var files = result.Mods.SelectMany(m => m.Files).ToList();
        Assert.True(files.Select(f => f.FileId).Distinct().Count() > 20);
        Assert.True(files.Count(f => f.Category is null) <= files.Count / 10);
        Assert.Contains(files, f => f.Category is "OLD_VERSION" or "ARCHIVED");
        Assert.Contains(files, f => f.Category is "MAIN");
    }

    private const string Fallout4 = "fallout4";

    /// <summary>A need in plain words, and the known mod that should come up for it.</summary>
    private sealed record RecallCase(int ModId, string Mod, params string[] Phrases);

    // A second game, so recall is not only measured with lockpicking terms in KCD2. To keep
    // the choice of mods neutral, these are the 13 most-downloaded Fallout 4 mods on
    // 2027-01-01, less one that is a patch bundle for a mod collection and one known miss:
    // Armorsmith Extended matched neither "armor over clothes" nor "wear armor over outfits".
    // The phrases say what each mod does and were written from its summary. None of them
    // matches its mod's title (a title-only search found no mod of the eleven), so a hit
    // shows that description matching works, not that title words find titles.
    private static readonly RecallCase[] MostDownloaded =
    [
        new(15, "Caliente's Beautiful Bodies Enhancer", "body replacer", "female body"),
        new(6091, "Armor and Weapon Keywords Community Resource", "standardized framework", "master file for armor"),
        new(4598, "Unofficial Fallout 4 Patch", "bug fixes", "bugfixing"),
        new(21497, "Mod Configuration Menu", "settings page", "mod settings"),
        new(65720, "Fallout 4 HD Overhaul 2k", "high resolution textures", "texture pack"),
        new(12631, "LooksMenu", "character creation", "face presets"),
        new(25, "BodySlide and Outfit Studio", "customizing bodies", "converting outfits"),
        new(42147, "Fallout 4 Script Extender", "scripting capabilities", "expands scripting"),
        new(4472, "True Storms", "weather overhaul", "dust storms"),
        new(20309, "HUDFramework", "UI elements", "custom widgets"),
        new(1235, "Full Dialogue Interface", "full lines", "what your character says"),
    ];

    /// <summary>Runs each case and returns the names of the mods that were not on the first page of 20.</summary>
    private static async Task<List<string>> MissedOnTheFirstPage(ModSort? sort, RecallCase[] cases)
    {
        var catalog = CreateCatalog();
        var missed = new List<string>();
        foreach (var c in cases)
        {
            var result = await catalog.SearchAsync(
                new SearchRequest { GameDomain = Fallout4, Phrases = c.Phrases, Sort = sort }, CancellationToken.None);

            if (result.Mods.All(m => m.ModId != c.ModId))
            {
                missed.Add($"{c.Mod} ({c.ModId}), {result.TotalCount} matches");
            }
        }

        return missed;
    }

    [LiveFact]
    public async Task Sorting_by_downloads_finds_the_well_known_mods_that_relevance_order_misses()
    {
        var byDownloads = await MissedOnTheFirstPage(ModSort.Downloads, MostDownloaded);
        var byRelevance = await MissedOnTheFirstPage(sort: null, MostDownloaded);

        // On 2027-01-01 downloads order had all eleven in the top three. The first page of 20
        // leaves room for drift.
        Assert.Empty(byDownloads);

        // Relevance order had five on the first page and six outside the first 80. This is why
        // search warns about relevance order and the skill says to repeat a broad search sorted
        // by downloads. If this fails, relevance order has improved and that advice can be
        // looked at again.
        Assert.NotEmpty(byRelevance);
    }

    [LiveFact]
    public async Task Oldest_first_puts_the_original_mod_ahead_of_its_repacks_and_translations()
    {
        // "LooksMenu.esp" had 134 matching files on 2027-01-01. Newest first, the list opened with
        // a repack and a translation; oldest first, with LooksMenu itself (mod 12631).
        var catalog = CreateCatalog();
        var newest = await catalog.FindFileAsync(
            new FindFileRequest { Pattern = "LooksMenu.esp", GameDomain = Fallout4, Limit = 20 }, CancellationToken.None);
        var oldest = await catalog.FindFileAsync(
            new FindFileRequest { Pattern = "LooksMenu.esp", GameDomain = Fallout4, Limit = 20, OldestFirst = true }, CancellationToken.None);

        Assert.NotEqual(12631, newest.Mods[0].ModId);
        Assert.Equal(12631, oldest.Mods[0].ModId);
        Assert.Equal("LooksMenu", oldest.Mods[0].Name);
        Assert.Equal("published", oldest.Mods[0].Status);
    }

    [LiveFact]
    public async Task Deps_reads_a_declared_dependency_and_says_so_when_an_upload_declares_none()
    {
        // The only live test that needs an API key, in NEXUSMODS_API_KEY. Without one it fails
        // with ApiKeyException. There is none for download-link on purpose: every call to it
        // records a download on a mod.
        var catalog = CreateCatalog();

        // On 2027-01-01, Content Patcher 2.9.1 declared SMAPI (mod 2400) from the upload "SMAPI 4.4.0".
        var declared = await catalog.GetFileDependenciesAsync(
            new FileDependenciesRequest { GameDomain = "stardewvalley", FileId = 160463 }, CancellationToken.None);

        Assert.Equal("Content Patcher 2.9.1", declared.Upload.Name);
        Assert.Contains(declared.Dependencies, d => d.AnyOf.Any(o => o.ModId == 2400 && o.GameDomain == "stardewvalley"));

        // Content Patcher 2.9.0 declared nothing, although its description names SMAPI.
        var none = await catalog.GetFileDependenciesAsync(
            new FileDependenciesRequest { GameDomain = "stardewvalley", FileId = 153187 }, CancellationToken.None);

        Assert.Equal("OLD_VERSION", none.Upload.Category);
        Assert.Empty(none.Dependencies);
        Assert.Contains(none.Caveats, c => c.StartsWith("Nothing is declared on this upload."));
    }
}
