using System.Text.Json;

namespace NexusLookup.Core.Tests;

public class ShowTests
{
    private const string Game =
        """{"data":{"game":{"id":7286,"name":"Kingdom Come: Deliverance II","domainName":"kingdomcomedeliverance2"}}}""";

    private const string Mod =
        """
        {"data":{
          "mod":{
            "modId":157,"name":"The Master Lockpicker","summary":"Adjusts lockpicking.",
            "description":"[b]Five versions[/b]\n<br />\n<br />[list]\n<br />[*]Main\n<br />[*]Lite\n<br />[/list]",
            "author":"Someone","uploader":{"name":"SomeAccount"},"version":"1.4","status":"published",
            "category":"Gameplay","adultContent":false,
            "createdAt":"2025-02-07T01:12:30Z","updatedAt":"2025-03-14T01:20:34Z",
            "downloads":253881,"endorsements":3769,
            "tags":[{"name":"Gameplay"},{"name":"Patched Table Files (PTF)"}],
            "modRequirements":{
              "dlcRequirements":[{"gameExpansion":{"name":"Legacy of the Forge"}}],
              "nexusRequirements":{"totalCount":3,"nodes":[
                {"modId":"143","gameId":"7286","modName":"Sectorial Lockpicking","url":"","notes":"Needed\n<br />always","externalRequirement":false},
                {"modId":"9","gameId":"1704","modName":"Other Game Mod","url":"","notes":"","externalRequirement":false},
                {"modId":"0","gameId":"7286","modName":"Some Tool","url":"https://example.com/tool","notes":null,"externalRequirement":true}]},
              "modsRequiringThisMod":{"totalCount":41,"nodes":[
                {"modId":"200","gameId":"7286","modName":"Lockpicker Translation","url":"","notes":"","externalRequirement":false}]}}},
          "modFiles":[
            {"fileId":555,"name":"Old","version":"1.0","category":"OLD_VERSION","date":1800000000,"sizeInBytes":"1522","uri":"Old-157-1-0.zip","description":"Old one","totalDownloads":15414},
            {"fileId":600,"name":"Main","version":"1.4","category":"MAIN","date":1741915234,"sizeInBytes":"1479","uri":"Main-157-1-4.zip","description":"Updated:\n<br />1.2 compatible.","totalDownloads":106922},
            {"fileId":601,"name":"Optional","version":"1.4","category":"OPTIONAL","date":1741915300,"sizeInBytes":null,"uri":"Opt-157-1-4.zip","description":null,"totalDownloads":7}]}}
        """;

    private static Task<ModDetails> Show(FakeHandler handler, ShowRequest? request = null) =>
        new NexusCatalog(handler.CreateClient()).GetModAsync(
            request ?? new ShowRequest { GameDomain = "kingdomcomedeliverance2", ModId = 157 },
            CancellationToken.None);

    [Fact]
    public async Task Maps_the_mod_to_a_typed_result()
    {
        var handler = new FakeHandler(FakeHandler.Json(Game), FakeHandler.Json(Mod));

        var mod = await Show(handler);

        Assert.Equal("kingdomcomedeliverance2", mod.GameDomain);
        Assert.Equal("Kingdom Come: Deliverance II", mod.GameName);
        Assert.Equal(7286, mod.GameId);
        Assert.Equal(157, mod.ModId);
        Assert.Equal("The Master Lockpicker", mod.Name);
        Assert.Equal("Adjusts lockpicking.", mod.Summary);
        Assert.Equal("Someone", mod.Author);
        Assert.Equal("SomeAccount", mod.Uploader);
        Assert.Equal("1.4", mod.Version);
        Assert.Equal("published", mod.Status);
        Assert.Equal("Gameplay", mod.Category);
        Assert.False(mod.AdultContent);
        Assert.Equal(new DateTimeOffset(2025, 2, 7, 1, 12, 30, TimeSpan.Zero), mod.CreatedAt);
        Assert.Equal(new DateTimeOffset(2025, 3, 14, 1, 20, 34, TimeSpan.Zero), mod.UpdatedAt);
        Assert.Equal(253881, mod.Downloads);
        Assert.Equal(3769, mod.Endorsements);
        Assert.Equal("https://www.nexusmods.com/kingdomcomedeliverance2/mods/157", mod.Url);
        Assert.Equal(["Gameplay", "Patched Table Files (PTF)"], mod.Tags);
        Assert.Equal(["Legacy of the Forge"], mod.DlcRequirements);
    }

    [Fact]
    public async Task The_description_is_converted_to_plain_text()
    {
        var handler = new FakeHandler(FakeHandler.Json(Game), FakeHandler.Json(Mod));

        var mod = await Show(handler);

        Assert.Equal("Five versions\n\n- Main\n- Lite", mod.Description);
        Assert.False(mod.DescriptionTruncated);
        Assert.Equal(mod.Description.Length, mod.DescriptionLength);
    }

    [Fact]
    public async Task A_long_description_is_cut_and_flagged()
    {
        var handler = new FakeHandler(FakeHandler.Json(Game), FakeHandler.Json(Mod));

        var mod = await Show(handler, new ShowRequest
        {
            GameDomain = "kingdomcomedeliverance2", ModId = 157, MaxDescriptionChars = 4,
        });

        Assert.Equal("Five", mod.Description);
        Assert.True(mod.DescriptionTruncated);
        Assert.Equal("Five versions\n\n- Main\n- Lite".Length, mod.DescriptionLength);
    }

    [Fact]
    public async Task Hostile_text_in_names_tags_requirements_and_file_names_is_neutralized()
    {
        // In the JSON below, \u001b is the escape character and \n a line break.
        var hostile = Mod
            .Replace("The Master Lockpicker", "Evil\\u001b[2J\\nname")
            .Replace("SomeAccount", "Up\\u0007loader")
            .Replace("\"name\":\"Gameplay\"", "\"name\":\"Tag\\nline\"")
            .Replace("Sectorial Lockpicking", "Req\\nname")
            .Replace("Legacy of the Forge", "Dlc\\nname")
            .Replace("Main-157-1-4.zip", "Main\\nfile.zip")
            .Replace("\"name\":\"Main\"", "\"name\":\"Main\\u001b[0m\"");
        var handler = new FakeHandler(FakeHandler.Json(Game), FakeHandler.Json(hostile));

        var mod = await Show(handler);

        Assert.Equal("Evil[2J name", mod.Name);
        Assert.Equal("Uploader", mod.Uploader);
        Assert.Equal("Tag line", mod.Tags[0]);
        Assert.Equal("Req name", mod.Requirements[0].Name);
        Assert.Equal("Dlc name", mod.DlcRequirements[0]);
        Assert.Equal("Main file.zip", mod.Files[1].FileName);
        Assert.Equal("Main[0m", mod.Files[1].Name);
    }

    [Theory]
    // From outside Nexus, with a mod ID that looks real: still no Nexus link.
    [InlineData("\"modId\":\"77\"", "\"externalRequirement\":true", true)]
    // Marked as hosted on Nexus but with mod ID 0: there is no such page.
    [InlineData("\"modId\":\"0\"", "\"externalRequirement\":false", false)]
    public async Task A_requirement_without_a_url_never_gets_a_made_up_nexus_link(string modId, string external, bool isExternal)
    {
        // The third requirement carries this game's ID. Without its own URL it must have no
        // link at all, not a link to "mods/0" or to an unrelated mod.
        var row = """{"modId":"0","gameId":"7286","modName":"Some Tool","url":"https://example.com/tool","notes":null,"externalRequirement":true}""";
        Assert.Contains(row, Mod);
        var changed = row
            .Replace("https://example.com/tool", "")
            .Replace("\"modId\":\"0\"", modId)
            .Replace("\"externalRequirement\":true", external);
        var handler = new FakeHandler(FakeHandler.Json(Game), FakeHandler.Json(Mod.Replace(row, changed)));

        var mod = await Show(handler);

        Assert.Equal(new ModRequirement("Some Tool", null, null, isExternal), mod.Requirements[2]);
    }

    [Fact]
    public async Task Requirements_get_urls_where_they_can_be_built()
    {
        var handler = new FakeHandler(FakeHandler.Json(Game), FakeHandler.Json(Mod));

        var mod = await Show(handler);

        Assert.Equal(3, mod.RequirementCount);
        Assert.Equal(
            [
                // Same game: the URL is built from the IDs.
                new ModRequirement("Sectorial Lockpicking", "https://www.nexusmods.com/kingdomcomedeliverance2/mods/143", "Needed always", false),
                // Another game: its domain is unknown, so there is no URL.
                new ModRequirement("Other Game Mod", null, null, false),
                // External: the API's own URL is kept.
                new ModRequirement("Some Tool", "https://example.com/tool", null, true),
            ],
            mod.Requirements);

        Assert.Equal(41, mod.RequiredByCount);
        Assert.Equal(
            new ModRequirement("Lockpicker Translation", "https://www.nexusmods.com/kingdomcomedeliverance2/mods/200", null, false),
            Assert.Single(mod.RequiredBy));
    }

    [Fact]
    public async Task Files_list_current_ones_first_then_newest()
    {
        var handler = new FakeHandler(FakeHandler.Json(Game), FakeHandler.Json(Mod));

        var mod = await Show(handler);

        Assert.Equal(3, mod.FileCount);
        Assert.Equal([601, 600, 555], mod.Files.Select(f => f.FileId));

        var main = mod.Files[1];
        Assert.Equal("Main", main.Name);
        Assert.Equal("1.4", main.Version);
        Assert.Equal(106922, main.Downloads);
        Assert.Equal("MAIN", main.Category);
        Assert.Equal(1479, main.SizeBytes);
        Assert.Equal("Main-157-1-4.zip", main.FileName);
        Assert.Equal("Updated: 1.2 compatible.", main.Description);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1741915234), main.UploadedAt);
        Assert.Null(mod.Files[0].SizeBytes);
        Assert.Null(mod.Files[0].Description);
    }

    [Fact]
    public async Task The_file_list_is_capped_but_the_total_is_kept()
    {
        var handler = new FakeHandler(FakeHandler.Json(Game), FakeHandler.Json(Mod));

        var mod = await Show(handler, new ShowRequest
        {
            GameDomain = "kingdomcomedeliverance2", ModId = 157, MaxFiles = 1,
        });

        Assert.Equal(601, Assert.Single(mod.Files).FileId);
        Assert.Equal(3, mod.FileCount);
    }

    [Fact]
    public async Task Resolves_the_game_first_then_asks_for_the_mod_by_numeric_ids()
    {
        var handler = new FakeHandler(FakeHandler.Json(Game), FakeHandler.Json(Mod));

        await Show(handler);

        Assert.Equal(2, handler.Requests.Count);
        var gameVariables = JsonDocument.Parse(handler.Requests[0].Body).RootElement.GetProperty("variables");
        Assert.Equal("kingdomcomedeliverance2", gameVariables.GetProperty("domain").GetString());
        var modVariables = JsonDocument.Parse(handler.Requests[1].Body).RootElement.GetProperty("variables");
        Assert.Equal("7286", modVariables.GetProperty("game").GetString());
        Assert.Equal("157", modVariables.GetProperty("mod").GetString());
    }

    [Fact]
    public async Task A_missing_mod_is_not_found()
    {
        var handler = new FakeHandler(
            FakeHandler.Json(Game),
            FakeHandler.Json("""{"errors":[{"message":"Mod not found","path":["mod"],"extensions":{"code":"NOT_FOUND"}}],"data":null}"""));

        await Assert.ThrowsAsync<NotFoundException>(() => Show(handler));
    }

    [Fact]
    public async Task A_missing_game_is_not_found_and_the_mod_is_never_asked_for()
    {
        var handler = new FakeHandler(FakeHandler.Json(
            """{"errors":[{"message":"Game not found. Could not find Game nope","path":["game"],"extensions":{"code":"GAME_NOT_FOUND"}}],"data":{"game":null}}"""));

        await Assert.ThrowsAsync<NotFoundException>(() =>
            Show(handler, new ShowRequest { GameDomain = "nope", ModId = 1 }));

        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("", 157, 4000, 20)]
    [InlineData("skyrim", 0, 4000, 20)]
    [InlineData("skyrim", 157, 0, 20)]
    [InlineData("skyrim", 157, 4000, -1)]
    public async Task Invalid_input_is_rejected_before_anything_is_sent(string game, int modId, int maxChars, int maxFiles)
    {
        var handler = new FakeHandler();

        await Assert.ThrowsAsync<InvalidInputException>(() => Show(handler, new ShowRequest
        {
            GameDomain = game, ModId = modId, MaxDescriptionChars = maxChars, MaxFiles = maxFiles,
        }));

        Assert.Empty(handler.Requests);
    }
}
