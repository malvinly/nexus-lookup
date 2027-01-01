using System.Text.Json;

namespace NexusLookup.Core.Tests;

public class SearchTests
{
    private const string OneMod =
        """
        {"data":{"game":{"id":7286},"mods":{"totalCount":70,"nodes":[{
          "modId":157,"name":"The Master Lockpicker","author":"Someone","summary":"Easier\n<br />lockpicking &amp; more",
          "version":"1.4","updatedAt":"2025-03-14T01:20:34Z","downloads":253881,"endorsements":3768,
          "adultContent":true,"game":{"domainName":"kingdomcomedeliverance2"}}]}}}
        """;

    private const string NoMods = """{"data":{"mods":{"totalCount":0,"nodes":[]}}}""";

    [Fact]
    public async Task Maps_the_response_to_a_typed_result()
    {
        var handler = new FakeHandler(FakeHandler.Json(OneMod));
        var catalog = new NexusCatalog(handler.CreateClient());

        var result = await catalog.SearchAsync(
            new SearchRequest { GameDomain = "kingdomcomedeliverance2", Phrases = ["lockpicking"], Offset = 20 },
            CancellationToken.None);

        Assert.Equal(70, result.TotalCount);
        Assert.Equal(20, result.Offset);
        var mod = Assert.Single(result.Mods);
        Assert.Equal(157, mod.ModId);
        Assert.Equal("The Master Lockpicker", mod.Name);
        Assert.Equal("Someone", mod.Author);
        Assert.Equal("Easier lockpicking & more", mod.Summary);
        Assert.Equal("1.4", mod.Version);
        Assert.Equal(new DateTimeOffset(2025, 3, 14, 1, 20, 34, TimeSpan.Zero), mod.UpdatedAt);
        Assert.Equal(253881, mod.Downloads);
        Assert.Equal(3768, mod.Endorsements);
        Assert.True(mod.AdultContent);
        Assert.Equal("https://www.nexusmods.com/kingdomcomedeliverance2/mods/157", mod.Url);
    }

    [Fact]
    public async Task Sends_filter_sort_paging_and_a_game_check()
    {
        var handler = new FakeHandler(FakeHandler.Json(OneMod));
        var catalog = new NexusCatalog(handler.CreateClient());

        await catalog.SearchAsync(
            new SearchRequest { GameDomain = " KingdomComeDeliverance2 ", Phrases = ["lockpicking"], Limit = 5, Offset = 10 },
            CancellationToken.None);

        var body = JsonDocument.Parse(Assert.Single(handler.Requests).Body).RootElement;
        var variables = body.GetProperty("variables");
        Assert.Equal(5, variables.GetProperty("count").GetInt32());
        Assert.Equal(10, variables.GetProperty("offset").GetInt32());
        Assert.Equal("kingdomcomedeliverance2", variables.GetProperty("domain").GetString());
        Assert.Equal("AND", variables.GetProperty("filter").GetProperty("op").GetString());
        Assert.True(variables.GetProperty("sort")[0].TryGetProperty("relevance", out _));

        var query = body.GetProperty("query").GetString()!;
        Assert.Contains("game(domainName: $domain)", query);
        Assert.DoesNotContain("mutation", query);
    }

    [Fact]
    public async Task Searching_all_games_sends_no_game_check()
    {
        var handler = new FakeHandler(FakeHandler.Json(NoMods));
        var catalog = new NexusCatalog(handler.CreateClient());

        await catalog.SearchAsync(new SearchRequest { Phrases = ["lockpicking"] }, CancellationToken.None);

        var body = JsonDocument.Parse(Assert.Single(handler.Requests).Body).RootElement;
        Assert.DoesNotContain("$domain", body.GetProperty("query").GetString());
        Assert.False(body.GetProperty("variables").TryGetProperty("domain", out _));
    }

    [Fact]
    public async Task Zero_matches_is_a_result_not_an_error()
    {
        var handler = new FakeHandler(FakeHandler.Json(NoMods));
        var catalog = new NexusCatalog(handler.CreateClient());

        var result = await catalog.SearchAsync(new SearchRequest { Phrases = ["nothing"] }, CancellationToken.None);

        Assert.Equal(0, result.TotalCount);
        Assert.Empty(result.Mods);
    }

    [Fact]
    public async Task An_unknown_game_is_not_found_rather_than_zero_matches()
    {
        var handler = new FakeHandler(FakeHandler.Json(
            """{"errors":[{"message":"Game not found. Could not find Game nope","extensions":{"code":"GAME_NOT_FOUND"}}],"data":{"game":null,"mods":{"totalCount":0,"nodes":[]}}}"""));
        var catalog = new NexusCatalog(handler.CreateClient());

        var ex = await Assert.ThrowsAsync<NotFoundException>(() =>
            catalog.SearchAsync(new SearchRequest { GameDomain = "nope", Phrases = ["x"] }, CancellationToken.None));

        Assert.Contains("nope", ex.Message);
    }

    public static TheoryData<SearchRequest> InvalidRequests => new()
    {
        new SearchRequest(),
        new SearchRequest { Phrases = ["  "] },
        new SearchRequest { Phrases = ["lock*"] },
        new SearchRequest { Phrases = ["a", "b", "c", "d", "e", "f", "g", "h", "i", "j", "k"] },
        new SearchRequest { Phrases = ["x"], Limit = 0 },
        new SearchRequest { Phrases = ["x"], Limit = SearchRequest.MaxLimit + 1 },
        new SearchRequest { Phrases = ["x"], Offset = -1 },
        new SearchRequest { Phrases = ["x"], Offset = SearchRequest.MaxOffset + 1 },
        new SearchRequest { Phrases = ["x"], MinDownloads = -1 },
        new SearchRequest { Phrases = ["x"], MinEndorsements = -1 },
    };

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public async Task Invalid_input_is_rejected_before_anything_is_sent(SearchRequest request)
    {
        var handler = new FakeHandler();
        var catalog = new NexusCatalog(handler.CreateClient());

        await Assert.ThrowsAsync<InvalidInputException>(() => catalog.SearchAsync(request, CancellationToken.None));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public void Validation_trims_and_drops_duplicate_phrases()
    {
        var cleaned = new SearchRequest { Phrases = [" lock pick ", "Lock Pick", "", "lockpicking"] }.Validated();

        Assert.Equal(["lock pick", "lockpicking"], cleaned.Phrases);
    }
}
