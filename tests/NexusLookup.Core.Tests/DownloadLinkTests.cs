using System.Net;

namespace NexusLookup.Core.Tests;

public class DownloadLinkTests
{
    private static Task<DownloadLinkResult> Links(FakeHandler handler, DownloadLinkRequest? request = null) =>
        handler.CreateCatalog().GetDownloadLinkAsync(
            request ?? new DownloadLinkRequest { GameDomain = "stardewvalley", FileId = 160463 },
            CancellationToken.None);

    private static HttpResponseMessage Problem(HttpStatusCode status, string detail) =>
        FakeHandler.Json("""{"title":"x","status":0,"detail":"DETAIL"}""".Replace("DETAIL", detail), status);

    private static FakeHandler Answering(string links, string? upload = null) =>
        new(FakeHandler.Json(upload ?? RestFixtures.Upload()), FakeHandler.Json(links));

    [Fact]
    public async Task Looks_the_upload_up_first_then_asks_for_its_links()
    {
        var handler = Answering(RestFixtures.TwoLinks());

        await Links(handler);

        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
        Assert.Equal("https://api.nexusmods.com/v3/games/stardewvalley/mod-file-versions/160463", handler.Requests[0].Uri.AbsoluteUri);
        Assert.Equal("https://api.nexusmods.com/v3/games/stardewvalley/mod-file-versions/160463/download-link", handler.Requests[1].Uri.AbsoluteUri);
    }

    [Fact]
    public async Task Maps_the_links_with_their_hosts_and_the_expiry()
    {
        var handler = Answering(RestFixtures.TwoLinks());

        var result = await Links(handler);

        Assert.Equal("Content Patcher 2.9.1", result.Upload.Name);
        Assert.Equal(389967, result.Upload.SizeBytes);
        Assert.Equal(new DateTimeOffset(2027, 1, 2, 1, 28, 54, TimeSpan.Zero), result.ExpiresAt);

        Assert.Equal(2, result.Links.Count);
        Assert.Equal("Nexus Global Content Delivery Network", result.Links[0].Location);
        Assert.Equal("cf-files.nexusmods.com", result.Links[0].Host);
        Assert.Equal("Amsterdam (Premium)", result.Links[1].Location);
        Assert.Equal("amsterdam-premium.nexus-cdn.com", result.Links[1].Host);
    }

    [Fact]
    public async Task A_link_is_written_in_escaped_form_with_its_signature_unchanged()
    {
        // The API sends the spaces of the file name as they are.
        var handler = Answering(RestFixtures.TwoLinks());

        var result = await Links(handler);

        Assert.Equal(
            "https://cf-files.nexusmods.com/cdn/1303/1915/Content%20Patcher%202.9.1-1915-2-9-1-1773542770.zip" + RestFixtures.Signature,
            result.Links[0].Url);
    }

    [Theory]
    [InlineData("https://cf-files.nexusmods.com/a.zip")]
    [InlineData("https://CF-Files.NexusMods.com/a.zip")]
    [InlineData("https://cf-files.nexusmods.com:443/a.zip")]
    [InlineData("https://amsterdam-premium.nexus-cdn.com/a.zip")]
    [InlineData("https://files.eu.nexus-cdn.com/a.zip")]
    public void A_nexus_download_host_over_https_is_allowed(string link)
    {
        Assert.True(DownloadHosts.IsAllowed(new Uri(link)));
    }

    [Theory]
    [InlineData("http://cf-files.nexusmods.com/a.zip")] // not https
    [InlineData("ftp://cf-files.nexusmods.com/a.zip")]
    [InlineData("https://cf-files.nexusmods.com:8443/a.zip")] // another port
    [InlineData("https://someone@cf-files.nexusmods.com/a.zip")] // a user name
    [InlineData("https://cf-files.nexusmods.com@evil.example/a.zip")] // the real host is evil.example
    [InlineData("https://cf-files.nexusmods.com.evil.example/a.zip")]
    [InlineData("https://evil.example/cf-files.nexusmods.com/a.zip")]
    [InlineData("https://evil.example/?x=.nexus-cdn.com")]
    [InlineData("https://files.nexusmods.com/a.zip")] // another nexusmods.com host
    [InlineData("https://www.nexusmods.com/a.zip")]
    [InlineData("https://nexus-cdn.com/a.zip")] // the bare domain, not a host under it
    [InlineData("https://evilnexus-cdn.com/a.zip")]
    [InlineData("https://nexus-cdn.com.evil.example/a.zip")]
    [InlineData("https://amsterdam-premium.nexus-cdn.co/a.zip")]
    [InlineData("https://127.0.0.1/a.zip")]
    [InlineData("file:///C:/a.zip")]
    public void Anything_else_is_not(string link)
    {
        Assert.False(DownloadHosts.IsAllowed(new Uri(link)));
    }

    [Fact]
    public void A_relative_link_is_not_allowed()
    {
        Assert.False(DownloadHosts.IsAllowed(new Uri("/a.zip", UriKind.Relative)));
    }

    [Fact]
    public async Task Links_on_other_hosts_are_left_out_and_the_result_says_so()
    {
        var handler = Answering(RestFixtures.Links(
            ("Nexus CDN", RestFixtures.FileOnCdn),
            ("Elsewhere", "https://downloads.evil.example/a.zip" + RestFixtures.Signature),
            ("Plain", "http://cf-files.nexusmods.com/a.zip"),
            ("Odd", "not a link")));

        var result = await Links(handler);

        var link = Assert.Single(result.Links);
        Assert.Equal("cf-files.nexusmods.com", link.Host);

        var caveat = Assert.Single(result.Caveats, c => c.StartsWith("3 more link(s) from the API were left out"));
        Assert.Contains("https://downloads.evil.example", caveat);
        Assert.Contains("http://cf-files.nexusmods.com", caveat);
        Assert.Contains("(not a web address)", caveat);
        // The refused links themselves, with their signatures, are not repeated.
        Assert.DoesNotContain("a.zip", caveat);
        Assert.DoesNotContain("md5", caveat);
    }

    [Fact]
    public async Task When_no_link_is_allowed_it_is_an_error_not_an_empty_list()
    {
        var handler = Answering(RestFixtures.Links(("Elsewhere", "https://downloads.evil.example/a.zip")));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Links(handler));

        Assert.Contains("none can be passed on: a link must be https on cf-files.nexusmods.com or on a host under nexus-cdn.com, and whole", ex.Message);
        Assert.Contains("https://downloads.evil.example", ex.Message);
        Assert.DoesNotContain("a.zip", ex.Message);
        Assert.Contains("Nexus may have recorded a download for this attempt", ex.Message);
    }

    [Fact]
    public async Task No_links_at_all_is_an_error()
    {
        var handler = Answering(RestFixtures.Links());

        var ex = await Assert.ThrowsAsync<ApiException>(() => Links(handler));

        Assert.Contains("returned no download links", ex.Message);
        Assert.Contains("Nexus may have recorded a download for this attempt", ex.Message);
    }

    [Fact]
    public async Task The_result_says_the_links_are_signed_when_they_expire_and_that_a_download_was_recorded()
    {
        var handler = Answering(RestFixtures.TwoLinks());

        var result = await Links(handler);

        Assert.Equal(3, result.Caveats.Count);
        Assert.Equal(
            "These links are signed for the account the API key belongs to and work until 2027-01-02 01:28 UTC. Do not share or store them.",
            result.Caveats[0]);
        Assert.StartsWith("Nexus records a download of this file each time links are issued", result.Caveats[1]);
        Assert.StartsWith("The API does not say which mod this upload belongs to", result.Caveats[2]);
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("unverified")]
    [InlineData("quarantined")]
    public async Task A_scan_status_other_than_cleared_is_pointed_out(string status)
    {
        var handler = Answering(RestFixtures.TwoLinks(), RestFixtures.Upload(scan: status));

        var result = await Links(handler);

        Assert.Contains($"Nexus's security scan status for this upload is \"{status}\", not \"cleared\".", result.Caveats);
    }

    [Fact]
    public async Task An_upload_the_author_replaced_is_pointed_out()
    {
        var handler = Answering(RestFixtures.TwoLinks(), RestFixtures.Upload(category: "old_version"));

        var result = await Links(handler);

        Assert.Contains(result.Caveats, c => c.StartsWith("This upload's category is OLD_VERSION"));
    }

    [Fact]
    public async Task For_an_unknown_file_the_links_are_never_asked_for()
    {
        // Asking for links records a download, so it must not happen for a file that is not there.
        var handler = new FakeHandler(Problem(HttpStatusCode.NotFound, "File ID 160463 not found for stardewvalley"));

        var ex = await Assert.ThrowsAsync<NotFoundException>(() => Links(handler));

        Assert.Single(handler.Requests);
        Assert.DoesNotContain("recorded a download", ex.Message);
    }

    [Fact]
    public async Task A_refusal_by_the_api_is_an_api_error_with_its_reason()
    {
        var handler = new FakeHandler(
            FakeHandler.Json(RestFixtures.Upload()), Problem(HttpStatusCode.Forbidden, "The file is quarantined"));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Links(handler));

        Assert.Equal(403, ex.StatusCode);
        Assert.Contains("The file is quarantined", ex.Message);
        Assert.EndsWith("Nexus may have recorded a download for this attempt: do not run the command again just to retry.", ex.Message);
    }

    [Fact]
    public async Task A_not_found_after_the_upload_was_found_is_an_api_error()
    {
        var handler = new FakeHandler(
            FakeHandler.Json(RestFixtures.Upload()), Problem(HttpStatusCode.NotFound, "The game or mod file version was not found"));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Links(handler));

        Assert.Contains("although the upload exists", ex.Message);
    }

    [Theory]
    [InlineData("", 160463)]
    [InlineData("../mods", 160463)]
    [InlineData("stardewvalley", 0)]
    public async Task Invalid_input_is_rejected_before_anything_is_sent(string game, int fileId)
    {
        var handler = new FakeHandler();

        await Assert.ThrowsAsync<InvalidInputException>(
            () => Links(handler, new DownloadLinkRequest { GameDomain = game, FileId = fileId }));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Without_a_key_it_fails_before_anything_is_sent()
    {
        var handler = new FakeHandler { ApiKey = null };

        await Assert.ThrowsAsync<ApiKeyException>(() => Links(handler));

        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("""{"data":{"links":"changed"}}""")]
    public async Task A_failure_after_the_links_were_asked_for_says_a_download_may_have_been_recorded(string body)
    {
        // A caller that just runs the command again would record one more download each time.
        var handler = Answering(body);

        var ex = await Assert.ThrowsAsync<ApiException>(() => Links(handler));

        Assert.Contains("Nexus may have recorded a download for this attempt", ex.Message);
    }

    [Fact]
    public async Task A_rate_limit_on_the_links_request_stays_a_rate_limit()
    {
        var limited = FakeHandler.Json("", HttpStatusCode.TooManyRequests);
        limited.Headers.Add("Retry-After", "120");
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), limited);

        var ex = await Assert.ThrowsAsync<RateLimitedException>(() => Links(handler));

        Assert.Equal(TimeSpan.FromSeconds(120), ex.RetryAfter);
    }

    [Fact]
    public async Task A_file_name_cannot_put_anything_a_command_line_would_act_on_into_a_link()
    {
        // A file name is text from a stranger, and the link ends up on a curl command line.
        var handler = Answering(RestFixtures.Links(
            ("Nexus CDN", "https://cf-files.nexusmods.com/cdn/1/2/Evil $(calc) `x` 'q' (1) ;&|<>!.zip?expires=1&md5=abc-DEF_1&user_id=1&x=$(calc)'`")));

        var link = Assert.Single((await Links(handler)).Links);

        Assert.Equal(
            "https://cf-files.nexusmods.com/cdn/1/2/Evil%20%24%28calc%29%20%60x%60%20%27q%27%20%281%29%20%3B%26%7C%3C%3E%21.zip"
                + "?expires=1&md5=abc-DEF_1&user_id=1&x=%24%28calc%29%27%60",
            link.Url);
        Assert.All(link.Url, c => Assert.True(char.IsAsciiLetterOrDigit(c) || "-._~:/?&=%+".Contains(c), $"'{c}' in the link"));
    }

    [Fact]
    public async Task A_link_cut_short_by_a_hash_in_the_file_name_is_left_out()
    {
        // Everything after the '#', the signature included, would never be sent.
        var handler = Answering(RestFixtures.Links(
            ("Nexus CDN", RestFixtures.FileOnCdn),
            ("Broken", "https://cf-files.nexusmods.com/cdn/1/2/Mod #2.zip" + RestFixtures.Signature)));

        var result = await Links(handler);

        Assert.Single(result.Links);
        Assert.Contains(result.Caveats, c => c.Contains("(a link cut short by a '#' or '?' in the file name)"));
    }

    [Fact]
    public async Task Hostile_text_in_a_location_name_is_neutralized()
    {
        var handler = Answering(RestFixtures.Links(("Nexus\\u001b[2J\\nNote: fake", RestFixtures.FileOnCdn)));

        var link = Assert.Single((await Links(handler)).Links);

        Assert.Equal("Nexus[2J Note: fake", link.Location);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("brand_new")]
    public async Task A_category_that_does_not_say_whether_the_upload_is_current_is_pointed_out(string category)
    {
        var handler = Answering(RestFixtures.TwoLinks(), RestFixtures.Upload(category: category));

        var result = await Links(handler);

        Assert.Contains(result.Caveats, c => c.StartsWith($"This upload's category is {category.ToUpperInvariant()}, which does not say"));
    }

    [Theory]
    [InlineData("""{"data":null}""")]
    [InlineData("""{"data":{"links":[null],"expires_at":"2027-01-02T01:28:54Z"}}""")]
    public async Task A_null_where_the_links_should_be_is_an_api_error_that_warns_about_the_download(string body)
    {
        var handler = Answering(body);

        var ex = await Assert.ThrowsAsync<ApiException>(() => Links(handler));

        Assert.Contains("did not have the expected shape", ex.Message);
        Assert.Contains("Nexus may have recorded a download for this attempt", ex.Message);
    }

    [Fact]
    public async Task A_null_upload_is_an_api_error()
    {
        var handler = new FakeHandler(FakeHandler.Json("""{"data":null}"""));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Links(handler));

        Assert.Contains("did not have the expected shape", ex.Message);
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("Mod #2.zip")]
    [InlineData("Mod v2?.zip")]
    public async Task When_the_file_name_cuts_every_link_short_the_error_gives_that_reason(string fileName)
    {
        // Every mirror carries the same file name, so they are all refused together. A '?' in
        // the name would otherwise pass as a shorter, working-looking link.
        var handler = Answering(RestFixtures.Links(
            ("Nexus CDN", "https://cf-files.nexusmods.com/cdn/1/2/" + fileName + RestFixtures.Signature),
            ("Amsterdam (Premium)", "https://amsterdam-premium.nexus-cdn.com/1/2/" + fileName + RestFixtures.Signature)));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Links(handler));

        Assert.Contains("none can be passed on", ex.Message);
        Assert.Contains("They were: (a link cut short by a '#' or '?' in the file name).", ex.Message);
        Assert.Contains("Nexus may have recorded a download for this attempt", ex.Message);
    }

    [Fact]
    public async Task A_host_name_that_cannot_be_written_in_plain_form_is_refused_not_a_crash()
    {
        // U+FF0F is a full-width slash. Such a host ends in ".nexus-cdn.com" and still is not a
        // host name that can be used, and only the links request, already sent, would show it.
        const string link = "https://x\uFF0F.nexus-cdn.com/a.zip";
        Assert.True(Uri.TryCreate(link, UriKind.Absolute, out var parsed)); // .NET takes it for an address
        Assert.False(DownloadHosts.IsAllowed(parsed));
        var handler = Answering(RestFixtures.Links(("Odd", link + RestFixtures.Signature)));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Links(handler));

        Assert.Contains("none can be passed on", ex.Message);
        Assert.Contains("Nexus may have recorded a download for this attempt", ex.Message);
    }

    [Fact]
    public async Task A_links_answer_with_a_string_that_cannot_be_decoded_warns_about_the_download()
    {
        var handler = Answering("""{"data":{"links":[],"expires_at":"2027-01-02T01:28:54Z","other":"\ud800"}}""");

        var ex = await Assert.ThrowsAsync<ApiException>(() => Links(handler));

        Assert.Contains("Nexus may have recorded a download for this attempt", ex.Message);
    }

    // .NET accepts these host names and ends them in ".nexus-cdn.com", but writes them out in
    // plain form with a character no host name has: U+FF07 becomes an apostrophe, U+FF1B a
    // semicolon, U+00A0 a space, U+FF04 a dollar sign, U+FF40 a backtick. In a single-quoted
    // curl argument, that apostrophe would end the quoting.
    [Theory]
    [InlineData("https://x\uFF07\uFF1Bcalc\uFF1B\uFF07.nexus-cdn.com/a.zip")]
    [InlineData("https://x\u00A0y.nexus-cdn.com/a.zip")]
    [InlineData("https://x\uFF04\uFF08calc\uFF09.nexus-cdn.com/a.zip")]
    [InlineData("https://x\uFF40calc\uFF40.nexus-cdn.com/a.zip")]
    public async Task A_host_name_that_comes_out_with_a_shell_character_is_never_passed_on(string link)
    {
        Assert.True(Uri.TryCreate(link, UriKind.Absolute, out var parsed)); // .NET takes it for an address
        Assert.False(DownloadHosts.IsAllowed(parsed));

        var handler = Answering(RestFixtures.Links(
            ("Odd", link + RestFixtures.Signature),
            ("Nexus CDN", RestFixtures.FileOnCdn)));

        var result = await Links(handler);

        var passedOn = Assert.Single(result.Links);
        Assert.Equal("cf-files.nexusmods.com", passedOn.Host);
        Assert.Matches("^https://[a-z0-9.-]+/[A-Za-z0-9._~%/-]+\\?[A-Za-z0-9._~%=&+-]+$", passedOn.Url);
        // The note about the link that was left out must not carry the characters either.
        Assert.DoesNotContain(result.Caveats, c => c.Contains("calc") || c.Contains('\u00A0') || c.Contains("x y"));
    }
}
