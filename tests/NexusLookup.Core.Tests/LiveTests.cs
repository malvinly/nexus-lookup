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
            new HttpClient { Timeout = TimeSpan.FromSeconds(30) },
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

        Assert.True(two.TotalCount >= one.TotalCount, $"one {one.TotalCount}, two {two.TotalCount}");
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
    public async Task Find_file_returns_named_mods()
    {
        var result = await CreateCatalog().FindFileAsync(
            new FindFileRequest { Pattern = "rpg_param", GameDomain = Kcd2, Limit = 20 }, CancellationToken.None);

        Assert.True(result.TotalFiles > 0);
        Assert.Contains(result.Mods, m => m.Name is not null);
    }
}
