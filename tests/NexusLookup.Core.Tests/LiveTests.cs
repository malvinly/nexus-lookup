namespace NexusLookup.Core.Tests;

/// <summary>
/// A test that calls the real Nexus Mods API. It is skipped unless the environment
/// variable NEXUS_LOOKUP_LIVE is set to 1, so a plain "dotnet test" and CI never touch
/// the network.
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

    private static NexusCatalog CreateCatalog() =>
        new(new NexusGraphQlClient(
            // Redirects off, as NexusGraphQlClient asks of every host.
            new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) },
            new NexusClientOptions { ApplicationVersion = "0.0.0-tests" }));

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
}
