using System.Net;

namespace NexusLookup.Core.Tests;

public class DepsTests
{
    private static Task<FileDependenciesResult> Deps(FakeHandler handler, FileDependenciesRequest? request = null) =>
        handler.CreateCatalog().GetFileDependenciesAsync(
            request ?? new FileDependenciesRequest { GameDomain = "stardewvalley", FileId = 160463 },
            CancellationToken.None);

    private static HttpResponseMessage NotFound(string detail) =>
        FakeHandler.Json("""{"title":"Not Found","status":404,"detail":"DETAIL"}""".Replace("DETAIL", detail), HttpStatusCode.NotFound);

    [Fact]
    public async Task Looks_the_upload_up_by_file_id_then_reads_its_dependencies()
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json(RestFixtures.NoDependencies));

        await Deps(handler, new FileDependenciesRequest { GameDomain = " StardewValley ", FileId = 160463 });

        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
        Assert.Equal("https://api.nexusmods.com/v3/games/stardewvalley/mod-file-versions/160463", handler.Requests[0].Uri.AbsoluteUri);
        // The ID the first answer gave: (1303 << 32) | 160463.
        Assert.Equal("https://api.nexusmods.com/v3/mod-file-versions/5596342547151/dependencies", handler.Requests[1].Uri.AbsoluteUri);
    }

    [Fact]
    public async Task Maps_the_upload_with_its_category_in_the_words_the_other_commands_use()
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json(RestFixtures.NoDependencies));

        var upload = (await Deps(handler)).Upload;

        Assert.Equal(
            new UploadInfo(
                "stardewvalley", 160463, "Content Patcher 2.9.1", "2.9.1", "MAIN",
                new DateTimeOffset(2026, 3, 15, 2, 46, 10, TimeSpan.Zero), 389967, "cleared"),
            upload);
    }

    [Fact]
    public async Task Maps_each_dependency_with_its_options_and_ranges()
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json(RestFixtures.Dependencies()));

        var result = await Deps(handler);

        Assert.Equal(2, result.Dependencies.Count);

        var smapi = Assert.Single(result.Dependencies[0].AnyOf);
        Assert.Equal(
            new DependencyOption(
                ModName: "SMAPI - Stardew Modding API",
                ModId: 2400,
                GameDomain: "stardewvalley",
                ModUrl: "https://www.nexusmods.com/stardewvalley/mods/2400",
                Status: "published",
                AdultContent: false,
                FileName: "SMAPI",
                From: new UploadRef(153074, "SMAPI 4.4.0", "4.4.0"),
                Through: null),
            smapi);

        var either = result.Dependencies[1].AnyOf;
        Assert.Equal(2, either.Count);
        Assert.Equal("Library A", either[0].ModName);
        Assert.Equal("hidden", either[0].Status);
        Assert.True(either[0].AdultContent);
        Assert.Equal(new UploadRef(9001, "Lib A 1.0", "1.0"), either[0].From);
        Assert.Equal(new UploadRef(9005, "Lib A 1.4", "1.4"), either[0].Through);

        // The API does not promise a status or an adult flag, and sent neither for this mod.
        Assert.Equal("Library B", either[1].ModName);
        Assert.Null(either[1].Status);
        Assert.Null(either[1].AdultContent);

        Assert.Equal(["Expansion One", "Expansion Two"], Assert.Single(result.DlcDependencies).AnyOf);
    }

    [Fact]
    public async Task An_empty_result_says_that_it_is_not_proof_of_needing_nothing()
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json(RestFixtures.NoDependencies));

        var result = await Deps(handler);

        Assert.Empty(result.Dependencies);
        Assert.Empty(result.DlcDependencies);
        Assert.StartsWith("Nothing is declared on this upload. That is not proof that it needs nothing", result.Caveats[0]);
        Assert.Contains("show", result.Caveats[0]);
    }

    [Fact]
    public async Task A_result_with_dependencies_says_that_the_mod_page_can_name_more()
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json(RestFixtures.Dependencies()));

        var result = await Deps(handler);

        Assert.StartsWith("Only what is declared on this upload is listed.", result.Caveats[0]);
        Assert.DoesNotContain(result.Caveats, c => c.StartsWith("Nothing is declared"));
    }

    [Fact]
    public async Task A_mod_that_cannot_be_downloaded_is_counted_in_a_caveat()
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json(RestFixtures.Dependencies()));

        var result = await Deps(handler);

        Assert.Contains(result.Caveats, c => c.StartsWith("1 of the mods listed cannot be downloaded from Nexus"));
    }

    [Theory]
    [InlineData("old_version", true)]
    [InlineData("archived", true)]
    [InlineData("removed", true)]
    [InlineData("main", false)]
    [InlineData("optional", false)]
    public async Task An_upload_the_author_replaced_is_pointed_out(string category, bool expected)
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload(category)), FakeHandler.Json(RestFixtures.NoDependencies));

        var result = await Deps(handler);

        Assert.Equal(category.ToUpperInvariant(), result.Upload.Category);
        Assert.Equal(expected, result.Caveats.Any(c => c.StartsWith($"This upload's category is {category.ToUpperInvariant()}")));
    }

    [Fact]
    public async Task Hostile_text_in_names_is_neutralized()
    {
        // In the JSON, \u001b is the escape character and \n a line break.
        var upload = RestFixtures.Upload(name: "Evil\\u001b[2J\\nname");
        var dependencies = RestFixtures.Dependencies()
            .Replace("SMAPI - Stardew Modding API", "Mod\\nname")
            .Replace("\"name\":\"SMAPI\"", "\"name\":\"File\\u0007name\"")
            .Replace("SMAPI 4.4.0", "Upload\\nname")
            .Replace("Expansion One", "Dlc\\nname");
        var handler = new FakeHandler(FakeHandler.Json(upload), FakeHandler.Json(dependencies));

        var result = await Deps(handler);

        Assert.Equal("Evil[2J name", result.Upload.Name);
        var option = result.Dependencies[0].AnyOf[0];
        Assert.Equal("Mod name", option.ModName);
        Assert.Equal("Filename", option.FileName);
        Assert.Equal("Upload name", option.From.Name);
        Assert.Equal("Dlc name", result.DlcDependencies[0].AnyOf[0]);
    }

    [Fact]
    public async Task An_unknown_file_is_not_found_and_nothing_more_is_asked()
    {
        var handler = new FakeHandler(NotFound("File ID 160463 not found for stardewvalley"));

        var ex = await Assert.ThrowsAsync<NotFoundException>(() => Deps(handler));

        Assert.Equal("File ID 160463 not found for stardewvalley", ex.Message);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task A_not_found_after_the_upload_was_found_is_an_api_error()
    {
        // It would otherwise read as "this file does not exist", which the first answer disproves.
        var handler = new FakeHandler(
            FakeHandler.Json(RestFixtures.Upload()), NotFound("Mod file version not found: 5596342547151"));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Deps(handler));

        Assert.Contains("although the upload exists", ex.Message);
        Assert.Contains("Mod file version not found", ex.Message);
    }

    [Fact]
    public async Task An_answer_about_a_different_file_is_an_api_error()
    {
        var other = "{\"data\":" + RestFixtures.UploadJson(7, "Another file", "1.0") + "}";
        var handler = new FakeHandler(FakeHandler.Json(other));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Deps(handler));

        Assert.Contains("file 7 when asked for file 160463", ex.Message);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task A_dependency_without_a_required_field_is_an_api_error_not_a_shorter_list()
    {
        var broken = RestFixtures.Dependencies().Replace("\"target_mod_file\"", "\"renamed_field\"");
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json(broken));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Deps(handler));

        Assert.Contains("did not have the expected shape", ex.Message);
    }

    [Theory]
    [InlineData("", 160463)]
    [InlineData("   ", 160463)]
    [InlineData("../mods", 160463)]
    [InlineData("stardew valley", 160463)]
    [InlineData("stardewvalley/x", 160463)]
    [InlineData("stardewvalley?x=1", 160463)]
    [InlineData("stardewvalley", 0)]
    [InlineData("stardewvalley", -5)]
    public async Task Invalid_input_is_rejected_before_anything_is_sent(string game, int fileId)
    {
        var handler = new FakeHandler();

        await Assert.ThrowsAsync<InvalidInputException>(
            () => Deps(handler, new FileDependenciesRequest { GameDomain = game, FileId = fileId }));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Without_a_key_it_fails_before_anything_is_sent()
    {
        var handler = new FakeHandler { ApiKey = null };

        await Assert.ThrowsAsync<ApiKeyException>(() => Deps(handler));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task The_result_says_that_the_file_id_alone_chose_the_upload()
    {
        // A mod ID typed where a file ID belongs can name a real upload of another mod.
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json(RestFixtures.NoDependencies));

        var result = await Deps(handler);

        Assert.Contains(
            "The API does not say which mod this upload belongs to: the file ID alone chose it. Make sure show lists file 160463 for the mod you mean.",
            result.Caveats);
    }

    [Fact]
    public async Task A_mod_without_a_status_is_not_passed_off_as_available()
    {
        // "Library B" comes without a status in the fixture.
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json(RestFixtures.Dependencies()));

        var result = await Deps(handler);

        Assert.Contains(result.Caveats, c => c.StartsWith("For 1 of the mods listed the API gave no status, or one this tool does not know"));
    }

    [Fact]
    public async Task A_status_this_tool_does_not_know_is_unknown_not_unavailable()
    {
        var dependencies = RestFixtures.Dependencies().Replace("\"status\":\"hidden\"", "\"status\":\"under_review\"");
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json(dependencies));

        var result = await Deps(handler);

        Assert.Equal("under_review", result.Dependencies[1].AnyOf[0].Status);
        Assert.Contains(result.Caveats, c => c.StartsWith("For 2 of the mods listed the API gave no status, or one this tool does not know"));
        Assert.DoesNotContain(result.Caveats, c => c.Contains("cannot be downloaded from Nexus"));
    }

    [Fact]
    public async Task A_mod_named_by_two_options_is_counted_once()
    {
        // Both options of the second dependency now point at the hidden mod 500.
        var dependencies = RestFixtures.Dependencies()
            .Replace("\"game_scoped_id\":\"501\",\"name\":\"Library B\"", "\"game_scoped_id\":\"500\",\"name\":\"Library A\",\"status\":\"hidden\"");
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json(dependencies));

        var result = await Deps(handler);

        Assert.Equal([500, 500], result.Dependencies[1].AnyOf.Select(o => o.ModId));
        Assert.Contains(result.Caveats, c => c.StartsWith("1 of the mods listed cannot be downloaded from Nexus"));
        Assert.DoesNotContain(result.Caveats, c => c.Contains("gave no status"));
    }

    [Theory]
    [InlineData("\"ranges\":[", "\"ranges\":[], \"was\":[")]
    [InlineData("\"dlc_targets\":[", "\"dlc_targets\":[], \"was\":[")]
    public async Task A_dependency_with_nothing_that_satisfies_it_is_an_api_error(string find, string replace)
    {
        // Empties the first list of that kind. It would otherwise print as "Requires one of these 0:".
        var json = RestFixtures.Dependencies();
        var at = json.IndexOf(find, StringComparison.Ordinal);
        var broken = json[..at] + replace + json[(at + find.Length)..];
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json(broken));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Deps(handler));

        Assert.Contains("a dependency with nothing that satisfies it", ex.Message);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("brand_new")]
    public async Task A_category_that_does_not_say_whether_the_upload_is_current_is_pointed_out(string category)
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload(category)), FakeHandler.Json(RestFixtures.NoDependencies));

        var result = await Deps(handler);

        Assert.Contains(
            $"This upload's category is {category.ToUpperInvariant()}, which does not say whether the mod still offers it.",
            result.Caveats);
    }

    [Fact]
    public async Task Hostile_text_in_versions_statuses_and_the_category_is_neutralized()
    {
        // Versions are written by mod authors and sit in the line a caller reads before a download.
        var upload = RestFixtures.Upload(category: "ma\\nin", scan: "clea\\u001bred")
            .Replace("\"version\":\"2.9.1\"", "\"version\":\"2.9\\nNote: fake\"");
        var dependencies = RestFixtures.Dependencies()
            .Replace("\"version\":\"4.4.0\"", "\"version\":\"4.4\\n0\"")
            .Replace("\"status\":\"hidden\"", "\"status\":\"hid\\nden\"")
            .Replace("\"domain_name\":\"stardewvalley\"", "\"domain_name\":\"stardew\\nvalley\"");
        var handler = new FakeHandler(FakeHandler.Json(upload), FakeHandler.Json(dependencies));

        var result = await Deps(handler);

        Assert.Equal("2.9 Note: fake", result.Upload.Version);
        Assert.Equal("MA IN", result.Upload.Category);
        Assert.Equal("cleared", result.Upload.SecurityScanStatus);
        var first = result.Dependencies[0].AnyOf[0];
        Assert.Equal("4.4 0", first.From.Version);
        Assert.Equal("stardew valley", first.GameDomain);
        Assert.Equal("hid den", result.Dependencies[1].AnyOf[0].Status);
        Assert.DoesNotContain(result.Caveats, c => c.Contains('\n') || c.Contains('\u001b'));
    }

    [Theory]
    [InlineData("""{"dependency_definitions":[null],"dlc_dependency_definitions":[]}""")]
    [InlineData("""{"dependency_definitions":[{"id":"1","ranges":[null]}],"dlc_dependency_definitions":[]}""")]
    [InlineData("""{"dependency_definitions":[],"dlc_dependency_definitions":[null]}""")]
    [InlineData("""{"dependency_definitions":[],"dlc_dependency_definitions":[{"id":"1","dlc_targets":[null]}]}""")]
    public async Task A_null_entry_in_a_list_is_an_api_error(string body)
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json(body));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Deps(handler));

        Assert.Contains("did not have the expected shape", ex.Message);
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("unverified")]
    [InlineData("quarantined")]
    public async Task A_scan_status_other_than_cleared_is_pointed_out_here_too(string status)
    {
        // The skill asks the user for approval on what deps printed, before download-link runs.
        var handler = new FakeHandler(
            FakeHandler.Json(RestFixtures.Upload(scan: status)), FakeHandler.Json(RestFixtures.NoDependencies));

        var result = await Deps(handler);

        Assert.Contains($"Nexus's security scan status for this upload is \"{status}\", not \"cleared\".", result.Caveats);
    }

    [Fact]
    public async Task A_cleared_upload_gets_no_scan_note()
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json(RestFixtures.NoDependencies));

        var result = await Deps(handler);

        Assert.DoesNotContain(result.Caveats, c => c.Contains("security scan"));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("")]
    [InlineData("12/34")]
    [InlineData("abc")]
    public async Task An_upload_id_that_is_not_a_number_never_goes_into_the_next_request(string id)
    {
        // The ID becomes part of the path of the request that follows, with the API key attached.
        var upload = RestFixtures.Upload().Replace("\"id\":\"5596342547151\"", "\"id\":\"" + id + "\"");
        var handler = new FakeHandler(FakeHandler.Json(upload), FakeHandler.Json(RestFixtures.NoDependencies));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Deps(handler));

        Assert.Contains("did not have the expected shape", ex.Message);
        Assert.Single(handler.Requests);
    }
}
