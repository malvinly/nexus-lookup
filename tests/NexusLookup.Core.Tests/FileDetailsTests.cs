using System.Net;

namespace NexusLookup.Core.Tests;

public class FileDetailsTests
{
    private static Task<FileDetailsResult> Details(FakeHandler handler, FileDetailsRequest? request = null) =>
        handler.CreateCatalog().GetFileDetailsAsync(
            request ?? new FileDetailsRequest { GameDomain = "stardewvalley", FileId = 160463 },
            CancellationToken.None);

    [Fact]
    public async Task Sends_one_request_for_the_upload_and_nothing_else()
    {
        // The skill reads a file's details with this before it asks the user, so it must not
        // depend on any other request, and never on the one that records a download.
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()));

        await Details(handler, new FileDetailsRequest { GameDomain = " StardewValley ", FileId = 160463 });

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://api.nexusmods.com/v3/games/stardewvalley/mod-file-versions/160463", request.Uri.AbsoluteUri);
    }

    [Fact]
    public async Task Maps_the_upload_as_deps_and_download_link_do()
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()));

        var result = await Details(handler);

        Assert.Equal(
            new UploadInfo(
                "stardewvalley", 160463, "Content Patcher 2.9.1", "2.9.1", "MAIN",
                new DateTimeOffset(2026, 3, 15, 2, 46, 10, TimeSpan.Zero), 389967, "cleared"),
            result.Upload);
    }

    [Fact]
    public async Task A_current_cleared_upload_carries_only_the_note_about_its_owner()
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()));

        var result = await Details(handler);

        var caveat = Assert.Single(result.Caveats);
        Assert.StartsWith("The API does not say which mod this upload belongs to", caveat);
        Assert.Contains("file 160463", caveat);
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("unverified")]
    [InlineData("quarantined")]
    public async Task A_scan_status_other_than_cleared_is_pointed_out(string status)
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload(scan: status)));

        var result = await Details(handler);

        Assert.Contains($"Nexus's security scan status for this upload is \"{status}\", not \"cleared\".", result.Caveats);
    }

    [Theory]
    [InlineData("old_version", "OLD_VERSION")]
    [InlineData("archived", "ARCHIVED")]
    [InlineData("removed", "REMOVED")]
    public async Task An_upload_its_author_replaced_or_withdrew_is_pointed_out_as_that(string category, string shown)
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload(category: category)));

        var result = await Details(handler);

        Assert.Equal(shown, result.Upload.Category);
        Assert.Contains($"This upload's category is {shown}: its author has replaced or withdrawn it. The mod may offer a newer one.", result.Caveats);
    }

    [Theory]
    [InlineData("unknown", "UNKNOWN")]
    [InlineData("something_new", "SOMETHING_NEW")]
    public async Task A_category_the_tool_cannot_place_is_pointed_out_as_that(string category, string shown)
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload(category: category)));

        var result = await Details(handler);

        Assert.Contains($"This upload's category is {shown}, which does not say whether the mod still offers it.", result.Caveats);
    }

    [Theory]
    [InlineData("main")]
    [InlineData("update")]
    [InlineData("optional")]
    [InlineData("miscellaneous")]
    public async Task A_current_category_gets_no_note(string category)
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload(category: category)));

        var result = await Details(handler);

        Assert.DoesNotContain(result.Caveats, c => c.Contains("category"));
    }

    [Theory]
    [InlineData("main", "cleared", 1)]
    [InlineData("main", "pending", 2)]
    [InlineData("old_version", "cleared", 2)]
    [InlineData("old_version", "quarantined", 3)]
    [InlineData("removed", "unverified", 3)]
    [InlineData("something_new", "quarantined", 3)]
    public async Task Carries_every_note_that_download_link_does_except_the_two_about_the_links(string category, string scan, int notes)
    {
        // The user approves a download on what this command printed. A note about the upload
        // that first shows up in download-link would come after the download was recorded.
        var upload = RestFixtures.Upload(category: category, scan: scan);
        var handler = new FakeHandler(FakeHandler.Json(upload));
        var links = new FakeHandler(FakeHandler.Json(upload), FakeHandler.Json(RestFixtures.TwoLinks()));

        var details = await Details(handler);
        var download = await links.CreateCatalog().GetDownloadLinkAsync(
            new DownloadLinkRequest { GameDomain = "stardewvalley", FileId = 160463 }, CancellationToken.None);

        // Only these two are about the links themselves. Anything else that download-link
        // says, file-details must say too: a new note there fails this test until it does.
        Assert.StartsWith("These links are signed for the account", download.Caveats[0]);
        Assert.StartsWith("Nexus records a download of this file each time links are issued", download.Caveats[1]);
        Assert.Equal(download.Caveats.Skip(2), details.Caveats);
        Assert.Equal(notes, details.Caveats.Count);
    }

    [Fact]
    public async Task An_unknown_file_is_not_found()
    {
        var handler = new FakeHandler(FakeHandler.Json(
            """{"title":"Not Found","status":404,"detail":"File ID 999 not found for stardewvalley"}""", HttpStatusCode.NotFound));

        var ex = await Assert.ThrowsAsync<NotFoundException>(
            () => Details(handler, new FileDetailsRequest { GameDomain = "stardewvalley", FileId = 999 }));

        Assert.Equal("File ID 999 not found for stardewvalley", ex.Message);
    }

    [Fact]
    public async Task An_answer_about_another_file_is_an_api_error()
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()));

        var ex = await Assert.ThrowsAsync<ApiException>(
            () => Details(handler, new FileDetailsRequest { GameDomain = "stardewvalley", FileId = 7 }));

        Assert.Contains("answered with file 160463 when asked for file 7", ex.Message);
    }

    [Fact]
    public async Task Without_a_key_nothing_is_sent()
    {
        var handler = new FakeHandler { ApiKey = null };

        await Assert.ThrowsAsync<ApiKeyException>(() => Details(handler));

        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("../mods", 1)]
    [InlineData("stardewvalley", 0)]
    [InlineData("stardewvalley", -5)]
    public async Task Invalid_input_is_refused_before_anything_is_sent(string game, int fileId)
    {
        var handler = new FakeHandler();

        await Assert.ThrowsAsync<InvalidInputException>(
            () => Details(handler, new FileDetailsRequest { GameDomain = game, FileId = fileId }));

        Assert.Empty(handler.Requests);
    }
}
