using System.Text.Json.Nodes;

namespace NexusLookup.Core.Tests;

public class FilterBuilderTests
{
    private static void AssertJson(string expected, JsonNode actual) =>
        Assert.True(
            JsonNode.DeepEquals(JsonNode.Parse(expected), actual),
            $"Expected:\n{JsonNode.Parse(expected)}\n\nActual:\n{actual}");

    private static JsonObject Filter(SearchRequest request) => FilterBuilder.ModsFilter(request.Validated());

    [Fact]
    public void Several_phrases_go_into_one_or_group_across_title_and_description()
    {
        var filter = Filter(new SearchRequest
        {
            GameDomain = "kingdomcomedeliverance2",
            Phrases = ["lockpicking", "lock pick"],
        });

        AssertJson(
            """
            {
              "op": "AND",
              "gameDomainName": [{ "value": "kingdomcomedeliverance2", "op": "EQUALS" }],
              "filter": [{
                "op": "OR",
                "nameStemmed": [
                  { "value": "lockpicking", "op": "MATCHES" },
                  { "value": "lock pick", "op": "MATCHES" }
                ],
                "name": [
                  { "value": "lockpicking", "op": "WILDCARD" },
                  { "value": "lock pick", "op": "WILDCARD" }
                ],
                "description": [
                  { "value": "lockpicking", "op": "MATCHES" },
                  { "value": "lock pick", "op": "MATCHES" }
                ]
              }]
            }
            """,
            filter);
    }

    [Fact]
    public void An_unhandled_match_value_is_refused_rather_than_searching_without_phrases()
    {
        // Validated() rejects such a value first. This is the second guard, for a new enum
        // member that someone forgot to handle in the filter.
        var request = new SearchRequest { Phrases = ["x"], Match = (MatchField)7 };

        Assert.Throws<ArgumentOutOfRangeException>(() => FilterBuilder.ModsFilter(request));
    }

    [Fact]
    public void Match_title_leaves_the_description_out()
    {
        var filter = Filter(new SearchRequest { Phrases = ["horse"], Match = MatchField.Title });

        AssertJson(
            """
            {
              "op": "AND",
              "filter": [{
                "op": "OR",
                "nameStemmed": [{ "value": "horse", "op": "MATCHES" }],
                "name": [{ "value": "horse", "op": "WILDCARD" }]
              }]
            }
            """,
            filter);
    }

    [Fact]
    public void Match_description_leaves_the_title_out()
    {
        var filter = Filter(new SearchRequest { Phrases = ["horse"], Match = MatchField.Description });

        AssertJson(
            """
            {
              "op": "AND",
              "filter": [{ "op": "OR", "description": [{ "value": "horse", "op": "MATCHES" }] }]
            }
            """,
            filter);
    }

    [Fact]
    public void Every_other_option_becomes_its_own_field()
    {
        var filter = Filter(new SearchRequest
        {
            GameDomain = "skyrimspecialedition",
            Author = "someone",
            Category = "gameplay",
            Tag = "lore friendly",
            UpdatedSince = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            CreatedSince = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero),
            MinDownloads = 10000,
            MinEndorsements = 50,
            ExcludeAdult = true,
        });

        // Dates are Unix seconds as strings; downloads and endorsements are numbers.
        AssertJson(
            """
            {
              "op": "AND",
              "gameDomainName": [{ "value": "skyrimspecialedition", "op": "EQUALS" }],
              "categoryName": [{ "value": "gameplay", "op": "WILDCARD" }],
              "tag": [{ "value": "lore friendly", "op": "WILDCARD" }],
              "updatedAt": [{ "value": "1767225600", "op": "GTE" }],
              "createdAt": [{ "value": "1735689600", "op": "GTE" }],
              "downloads": [{ "value": 10000, "op": "GTE" }],
              "endorsements": [{ "value": 50, "op": "GTE" }],
              "adultContent": [{ "value": false, "op": "EQUALS" }],
              "filter": [{
                "op": "OR",
                "author": [{ "value": "someone", "op": "WILDCARD" }],
                "uploader": [{ "value": "someone", "op": "WILDCARD" }]
              }]
            }
            """,
            filter);
    }

    [Fact]
    public void Adult_mods_are_not_filtered_out_by_default()
    {
        var filter = Filter(new SearchRequest { Phrases = ["horse"] });

        Assert.False(filter.ContainsKey("adultContent"));
    }

    [Theory]
    [InlineData(ModSort.Relevance, "relevance")]
    [InlineData(ModSort.Downloads, "downloads")]
    [InlineData(ModSort.Endorsements, "endorsements")]
    [InlineData(ModSort.Updated, "updatedAt")]
    [InlineData(ModSort.Created, "createdAt")]
    public void Sort_maps_to_the_api_field_descending(ModSort sort, string field)
    {
        var json = FilterBuilder.ModsSort(new SearchRequest { Phrases = ["horse"], Sort = sort });

        AssertJson($$"""[{ "{{field}}": { "direction": "DESC" } }]""", json);
    }

    [Fact]
    public void Default_sort_is_relevance_with_phrases_and_downloads_without()
    {
        var withPhrase = FilterBuilder.ModsSort(new SearchRequest { Phrases = ["horse"] });
        var withoutPhrase = FilterBuilder.ModsSort(new SearchRequest { GameDomain = "skyrim" });

        AssertJson("""[{ "relevance": { "direction": "DESC" } }]""", withPhrase);
        AssertJson("""[{ "downloads": { "direction": "DESC" } }]""", withoutPhrase);
    }

    [Fact]
    public void A_file_name_is_matched_against_the_name_and_a_path_against_the_path()
    {
        AssertJson(
            """{ "op": "AND", "gameId": [{ "value": 7286, "op": "EQUALS" }], "fileNameWildcard": [{ "value": "rpg_param", "op": "WILDCARD" }] }""",
            FilterBuilder.FileContentsFilter("rpg_param", 7286));

        AssertJson(
            """{ "op": "AND", "filePathWildcard": [{ "value": "Libs/Tables/rpg", "op": "WILDCARD" }] }""",
            FilterBuilder.FileContentsFilter("Libs/Tables/rpg", gameId: null));
    }

    [Fact]
    public void Games_are_matched_by_partial_name()
    {
        AssertJson(
            """{ "name": [{ "value": "kingdom come", "op": "WILDCARD" }] }""",
            FilterBuilder.GamesFilter("kingdom come"));
    }
}
