using System.Net;
using System.Text.Json;

namespace NexusLookup.Core.Tests;

public class FindFileTests
{
    private const string Game =
        """{"data":{"game":{"id":7286,"name":"Kingdom Come: Deliverance II","domainName":"kingdomcomedeliverance2"}}}""";

    private const string Files =
        """
        {"data":{"modFileContents":{"totalCount":203,"nodes":[
          {"gameId":7286,"modId":188,"fileId":13327,"filePath":"Weightless/Libs/Tables/rpg/rpg_param.xml","fileSize":"26295"},
          {"gameId":7286,"modId":96,"fileId":369,"filePath":"A/Data/rpg_param__a.xml","fileSize":"558"},
          {"gameId":7286,"modId":96,"fileId":1447,"filePath":"B/Data/rpg_param__b.xml","fileSize":"506"}]}}}
        """;

    private const string OneMod =
        """
        {"modId":188,"name":"Weightless Items","author":"Someone","downloads":1234,"adultContent":false,
         "game":{"id":7286,"domainName":"kingdomcomedeliverance2"}}
        """;

    // Mod 96 is deliberately missing, as happens for hidden mods.
    private const string Mods =
        """{"data":{"legacyMods":{"totalCount":1,"nodes":[""" + OneMod + """]}}}""";

    private const string NoFiles = """{"data":{"modFileContents":{"totalCount":0,"nodes":[]}}}""";

    private static Task<FindFileResult> Find(FakeHandler handler, FindFileRequest request) =>
        new NexusCatalog(handler.CreateClient()).FindFileAsync(request, CancellationToken.None);

    private static JsonElement Variables(FakeHandler handler, int request) =>
        JsonDocument.Parse(handler.Requests[request].Body).RootElement.GetProperty("variables");

    private static string Query(FakeHandler handler, int request) =>
        JsonDocument.Parse(handler.Requests[request].Body).RootElement.GetProperty("query").GetString()!;

    [Fact]
    public async Task Groups_matching_files_by_mod_and_adds_mod_names()
    {
        var handler = new FakeHandler(FakeHandler.Json(Game), FakeHandler.Json(Files), FakeHandler.Json(Mods));

        var result = await Find(handler, new FindFileRequest { Pattern = "rpg_param", GameDomain = "kingdomcomedeliverance2" });

        Assert.Equal(203, result.TotalFiles);
        Assert.Equal(3, result.FilesReturned);
        Assert.Equal(2, result.Mods.Count);
        Assert.Null(result.NameLookupError);

        var named = result.Mods[0];
        Assert.Equal(188, named.ModId);
        Assert.Equal("Weightless Items", named.Name);
        Assert.Equal("Someone", named.Author);
        Assert.Equal(1234, named.Downloads);
        Assert.Equal("https://www.nexusmods.com/kingdomcomedeliverance2/mods/188", named.Url);
        Assert.Equal(
            new FileMatch(13327, "Weightless/Libs/Tables/rpg/rpg_param.xml", 26295),
            Assert.Single(named.Files));

        // The mod that could not be looked up keeps its IDs, files and URL, but has no name.
        var unnamed = result.Mods[1];
        Assert.Equal(96, unnamed.ModId);
        Assert.Null(unnamed.Name);
        Assert.Equal("https://www.nexusmods.com/kingdomcomedeliverance2/mods/96", unnamed.Url);
        Assert.Equal([369, 1447], unnamed.Files.Select(f => f.FileId));
    }

    [Fact]
    public async Task Sends_the_game_id_the_file_filter_and_one_lookup_per_distinct_mod()
    {
        var handler = new FakeHandler(FakeHandler.Json(Game), FakeHandler.Json(Files), FakeHandler.Json(Mods));

        await Find(handler, new FindFileRequest { Pattern = "rpg_param", GameDomain = "kingdomcomedeliverance2", Limit = 50, Offset = 80 });

        Assert.Equal(3, handler.Requests.Count);

        var files = Variables(handler, 1);
        Assert.Equal(7286, files.GetProperty("filter").GetProperty("gameId")[0].GetProperty("value").GetInt32());
        Assert.Equal("rpg_param", files.GetProperty("filter").GetProperty("fileNameWildcard")[0].GetProperty("value").GetString());
        Assert.Equal(50, files.GetProperty("count").GetInt32());
        Assert.Equal(80, files.GetProperty("offset").GetInt32());

        // Highest mod ID first, then two more keys so paging is stable.
        var sort = files.GetProperty("sort");
        Assert.Equal("DESC", sort[0].GetProperty("modId").GetProperty("direction").GetString());
        Assert.Equal("ASC", sort[1].GetProperty("gameId").GetProperty("direction").GetString());
        Assert.Equal("DESC", sort[2].GetProperty("fileId").GetProperty("direction").GetString());
        Assert.Contains(
            "modFileContents(filter: $filter, sort: $sort, count: $count, offset: $offset)",
            Query(handler, 1));

        var ids = Variables(handler, 2).GetProperty("ids");
        Assert.Equal(2, ids.GetArrayLength());
        Assert.Equal(188, ids[0].GetProperty("modId").GetInt32());
        Assert.Equal(7286, ids[0].GetProperty("gameId").GetInt32());
        Assert.Equal(96, ids[1].GetProperty("modId").GetInt32());

        // Without an explicit count the API would return only its default page of mods.
        Assert.Equal(2, Variables(handler, 2).GetProperty("count").GetInt32());
        Assert.Contains("legacyMods(ids: $ids, count: $count)", Query(handler, 2));
    }

    [Fact]
    public async Task A_failed_name_lookup_keeps_the_matches_and_says_what_happened()
    {
        var handler = new FakeHandler(
            FakeHandler.Json(Game),
            FakeHandler.Json(Files),
            FakeHandler.Json("upstream broke", HttpStatusCode.BadGateway));

        var result = await Find(handler, new FindFileRequest { Pattern = "rpg_param", GameDomain = "kingdomcomedeliverance2" });

        Assert.Contains("502", result.NameLookupError);
        Assert.Equal(203, result.TotalFiles);
        Assert.Equal([188, 96], result.Mods.Select(m => m.ModId));
        Assert.All(result.Mods, m => Assert.Null(m.Name));
        Assert.Equal("https://www.nexusmods.com/kingdomcomedeliverance2/mods/188", result.Mods[0].Url);
        Assert.Equal(3, result.Mods.Sum(m => m.Files.Count));
    }

    [Fact]
    public async Task A_rate_limit_during_the_name_lookup_is_still_an_error()
    {
        var limited = FakeHandler.Json("", HttpStatusCode.TooManyRequests);
        limited.Headers.Add("Retry-After", "60");
        var handler = new FakeHandler(FakeHandler.Json(Game), FakeHandler.Json(Files), limited);

        var ex = await Assert.ThrowsAsync<RateLimitedException>(() =>
            Find(handler, new FindFileRequest { Pattern = "rpg_param", GameDomain = "kingdomcomedeliverance2" }));

        Assert.Equal(TimeSpan.FromSeconds(60), ex.RetryAfter);
    }

    [Fact]
    public async Task The_same_mod_returned_twice_by_the_name_lookup_is_harmless()
    {
        var twice = Mods.Replace("\"nodes\":[", "\"nodes\":[" + OneMod + ",");
        var handler = new FakeHandler(FakeHandler.Json(Files), FakeHandler.Json(twice));

        var result = await Find(handler, new FindFileRequest { Pattern = "rpg_param" });

        Assert.Equal("Weightless Items", result.Mods[0].Name);
    }

    [Fact]
    public async Task A_blank_game_is_invalid_rather_than_meaning_all_games()
    {
        var handler = new FakeHandler();

        await Assert.ThrowsAsync<InvalidInputException>(() =>
            Find(handler, new FindFileRequest { Pattern = "rpg_param", GameDomain = "" }));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Without_a_game_nothing_is_resolved_and_every_game_is_searched()
    {
        var handler = new FakeHandler(FakeHandler.Json(Files), FakeHandler.Json(Mods));

        var result = await Find(handler, new FindFileRequest { Pattern = "rpg_param" });

        Assert.Equal(2, handler.Requests.Count);
        Assert.False(Variables(handler, 0).GetProperty("filter").TryGetProperty("gameId", out _));

        // With no game given, a mod that cannot be looked up has no known domain, so no URL.
        Assert.Null(result.Mods[1].GameDomain);
        Assert.Null(result.Mods[1].Url);
    }

    [Fact]
    public async Task A_windows_style_path_is_matched_against_the_path_with_forward_slashes()
    {
        var handler = new FakeHandler(FakeHandler.Json(NoFiles));

        await Find(handler, new FindFileRequest { Pattern = @"Libs\Tables\rpg" });

        var value = Variables(handler, 0).GetProperty("filter").GetProperty("filePathWildcard")[0].GetProperty("value");
        Assert.Equal("Libs/Tables/rpg", value.GetString());
    }

    [Fact]
    public async Task No_matches_is_a_result_and_skips_the_name_lookup()
    {
        var handler = new FakeHandler(FakeHandler.Json(NoFiles));

        var result = await Find(handler, new FindFileRequest { Pattern = "nothing.xyz" });

        Assert.Equal(0, result.TotalFiles);
        Assert.Empty(result.Mods);
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("", 80, 0)]
    [InlineData("ab", 80, 0)]
    [InlineData("*.pak", 80, 0)]
    [InlineData("rpg_param", 0, 0)]
    [InlineData("rpg_param", 81, 0)]
    [InlineData("rpg_param", 80, 1001)]
    public async Task Invalid_input_is_rejected_before_anything_is_sent(string pattern, int limit, int offset)
    {
        var handler = new FakeHandler();

        await Assert.ThrowsAsync<InvalidInputException>(() =>
            Find(handler, new FindFileRequest { Pattern = pattern, Limit = limit, Offset = offset }));

        Assert.Empty(handler.Requests);
    }
}
