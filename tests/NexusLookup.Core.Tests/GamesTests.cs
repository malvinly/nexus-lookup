using System.Text.Json;

namespace NexusLookup.Core.Tests;

public class GamesTests
{
    private const string TwoGames =
        """
        {"data":{"games":{"totalCount":2,"nodes":[
          {"id":7286,"name":"Kingdom Come: Deliverance II","domainName":"kingdomcomedeliverance2","modCount":3218},
          {"id":2298,"name":"Kingdom Come: Deliverance","domainName":"kingdomcomedeliverance","modCount":null}]}}}
        """;

    [Fact]
    public async Task Maps_games_to_their_domain_and_id()
    {
        var handler = new FakeHandler(FakeHandler.Json(TwoGames));
        var catalog = new NexusCatalog(handler.CreateClient());

        var result = await catalog.FindGamesAsync(new GamesRequest { Name = " kingdom come " }, CancellationToken.None);

        Assert.Equal(2, result.TotalCount);
        Assert.Equal(
            [
                new GameInfo(7286, "Kingdom Come: Deliverance II", "kingdomcomedeliverance2", 3218),
                new GameInfo(2298, "Kingdom Come: Deliverance", "kingdomcomedeliverance", null),
            ],
            result.Games);

        var variables = JsonDocument.Parse(Assert.Single(handler.Requests).Body).RootElement.GetProperty("variables");
        Assert.Equal("kingdom come", variables.GetProperty("filter").GetProperty("name")[0].GetProperty("value").GetString());
        Assert.Equal(10, variables.GetProperty("count").GetInt32());
        Assert.Contains(
            "games(filter: $filter, sort: $sort, count: $count)",
            JsonDocument.Parse(handler.Requests[0].Body).RootElement.GetProperty("query").GetString());
    }

    [Theory]
    [InlineData("", 10)]
    [InlineData("a", 10)]
    [InlineData("skyrim", 0)]
    [InlineData("skyrim", 81)]
    public async Task Invalid_input_is_rejected_before_anything_is_sent(string name, int limit)
    {
        var handler = new FakeHandler();
        var catalog = new NexusCatalog(handler.CreateClient());

        await Assert.ThrowsAsync<InvalidInputException>(() =>
            catalog.FindGamesAsync(new GamesRequest { Name = name, Limit = limit }, CancellationToken.None));

        Assert.Empty(handler.Requests);
    }
}
