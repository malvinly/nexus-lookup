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

        // The variables only matter if the query passes them on, so pin that too.
        var query = body.GetProperty("query").GetString()!;
        Assert.Contains("mods(filter: $filter, sort: $sort, count: $count, offset: $offset)", query);
        Assert.Contains("game(domainName: $domain)", query);
        Assert.DoesNotContain("mutation", query);
    }

    [Fact]
    public async Task Names_cannot_smuggle_control_characters_or_line_breaks()
    {
        var handler = new FakeHandler(FakeHandler.Json(
            """
            {"data":{"mods":{"totalCount":1,"nodes":[{
              "modId":1,"name":"Evil\u001b[2J\n0 matches.","author":"A\u0007uthor","summary":"s",
              "version":"1\r\n2","updatedAt":"2025-03-14T01:20:34Z","downloads":1,"endorsements":1,
              "adultContent":null,"game":{"domainName":"skyrim"}}]}}}
            """));
        var catalog = new NexusCatalog(handler.CreateClient());

        var result = await catalog.SearchAsync(new SearchRequest { Phrases = ["x"] }, CancellationToken.None);

        var mod = Assert.Single(result.Mods);
        Assert.Equal("Evil[2J 0 matches.", mod.Name);
        Assert.Equal("Author", mod.Author);
        Assert.Equal("1 2", mod.Version);
        Assert.False(mod.AdultContent);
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
        Assert.Contains("not proof that no such mod exists", Assert.Single(result.Caveats));
    }

    public static TheoryData<SearchRequest> EmptySearches => new()
    {
        new SearchRequest { Phrases = ["photo mode"], Match = MatchField.Title }, // descriptions were not searched
        new SearchRequest { Phrases = ["photo mode"], MinDownloads = 1000 },      // a filter may have ruled a match out
        new SearchRequest { Category = "gamplay" },                               // no phrase at all, and a typo
    };

    [Theory]
    [MemberData(nameof(EmptySearches))]
    public async Task The_empty_search_caveat_only_claims_what_is_true_of_every_search(SearchRequest request)
    {
        var handler = new FakeHandler(FakeHandler.Json(NoMods));
        var catalog = new NexusCatalog(handler.CreateClient());

        var result = await catalog.SearchAsync(request, CancellationToken.None);

        // The whole sentence, so that any rewording is a deliberate edit. It must not say
        // which fields were looked at or which filter ruled a mod out.
        Assert.Equal(
            "No match is not proof that no such mod exists: it only means nothing matched this exact search. Try shorter phrases and synonyms, search both titles and descriptions, use fewer filters, and check the spelling of any author, category or tag.",
            Assert.Single(result.Caveats));
    }

    [Fact]
    public async Task A_page_past_the_last_match_is_not_an_empty_result()
    {
        var handler = new FakeHandler(FakeHandler.Json("""{"data":{"mods":{"totalCount":70,"nodes":[]}}}"""));
        var catalog = new NexusCatalog(handler.CreateClient());

        var result = await catalog.SearchAsync(new SearchRequest { Phrases = ["lockpicking"], Offset = 100 }, CancellationToken.None);

        Assert.Empty(result.Caveats);
    }

    [Fact]
    public async Task A_search_that_found_something_has_no_caveats()
    {
        var handler = new FakeHandler(FakeHandler.Json(OneMod));
        var catalog = new NexusCatalog(handler.CreateClient());

        var result = await catalog.SearchAsync(
            new SearchRequest { GameDomain = "kingdomcomedeliverance2", Phrases = ["lockpicking"] }, CancellationToken.None);

        Assert.Empty(result.Caveats);
    }

    [Fact]
    public async Task An_unknown_game_is_not_found_rather_than_zero_matches()
    {
        var handler = new FakeHandler(FakeHandler.Json(
            """{"errors":[{"message":"Game not found. Could not find Game nope","path":["game"],"extensions":{"code":"GAME_NOT_FOUND"}}],"data":{"game":null,"mods":{"totalCount":0,"nodes":[]}}}"""));
        var catalog = new NexusCatalog(handler.CreateClient());

        var ex = await Assert.ThrowsAsync<NotFoundException>(() =>
            catalog.SearchAsync(new SearchRequest { GameDomain = "nope", Phrases = ["x"] }, CancellationToken.None));

        Assert.Contains("nope", ex.Message);
    }

    [Fact]
    public async Task A_null_game_without_any_error_is_not_found_too()
    {
        var handler = new FakeHandler(FakeHandler.Json(
            """{"data":{"game":null,"mods":{"totalCount":0,"nodes":[]}}}"""));
        var catalog = new NexusCatalog(handler.CreateClient());

        await Assert.ThrowsAsync<NotFoundException>(() =>
            catalog.SearchAsync(new SearchRequest { GameDomain = "nope", Phrases = ["x"] }, CancellationToken.None));
    }

    public static TheoryData<SearchRequest> InvalidRequests => new()
    {
        new SearchRequest(),
        new SearchRequest { Phrases = ["  "] },
        // A blank value must not be dropped: that would turn a search into "list everything".
        new SearchRequest { GameDomain = "skyrim", Phrases = [""] },
        new SearchRequest { GameDomain = "skyrim", Phrases = ["horse", " "] },
        new SearchRequest { Phrases = ["x"], GameDomain = " " },
        new SearchRequest { Phrases = ["x"], Author = "" },
        new SearchRequest { Phrases = ["x"], Category = " " },
        new SearchRequest { Phrases = ["x"], Tag = "" },
        // Numbers that are not a named enum value, such as "title,description" parsed as 3.
        new SearchRequest { Phrases = ["x"], Match = (MatchField)3 },
        new SearchRequest { Phrases = ["x"], Sort = (ModSort)99 },
        new SearchRequest { Phrases = ["lock*"] },
        // The API would search for the '*' as text and find nothing.
        new SearchRequest { Phrases = ["x"], Author = "some*" },
        new SearchRequest { Phrases = ["x"], Category = "game*" },
        new SearchRequest { Phrases = ["x"], Tag = "*lore" },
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
        var cleaned = new SearchRequest { Phrases = [" lock pick ", "Lock Pick", "lockpicking"] }.Validated();

        Assert.Equal(["lock pick", "lockpicking"], cleaned.Phrases);
    }
}
