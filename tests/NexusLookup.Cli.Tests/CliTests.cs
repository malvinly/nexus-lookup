using System.Net;
using System.Text.Json;
using NexusLookup.Core;
using NexusLookup.Core.Tests;

namespace NexusLookup.Cli.Tests;

/// <summary>
/// Runs whole command lines through <see cref="App"/> with a fake network, and checks the
/// contract a caller relies on: what goes to stdout, what goes to stderr, and the exit code.
///
/// These tests swap the process-wide console writers, so they must not run at the same
/// time as each other. xUnit runs the tests of one class one after another, which is why
/// they are all in this class.
/// </summary>
public class CliTests
{
    private sealed record CliRun(int ExitCode, string Out, string Err);

    private static Task<CliRun> Run(FakeHandler handler, params string[] args) =>
        Run(handler.CreateCatalog(), args);

    private static async Task<CliRun> Run(NexusCatalog catalog, params string[] args)
    {
        var originalOut = Console.Out;
        var originalError = Console.Error;
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        Console.SetOut(stdout);
        Console.SetError(stderr);

        try
        {
            var exitCode = await App.RunAsync(args, catalog);
            return new CliRun(exitCode, stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }

    private static string Mods(int total, string nodes = "") =>
        """{"data":{"game":{"id":7286},"mods":{"totalCount":TOTAL,"nodes":[NODES]}}}"""
            .Replace("TOTAL", total.ToString())
            .Replace("NODES", nodes);

    private const string AdultMod =
        """
        {"modId":157,"name":"The Master Lockpicker","author":"Someone","summary":"Easier lockpicking.",
         "version":"1.4","updatedAt":"2025-03-14T01:20:34Z","downloads":253881,"endorsements":3768,
         "adultContent":true,"game":{"domainName":"kingdomcomedeliverance2"}}
        """;

    private static JsonElement Variables(FakeHandler handler, int request = 0) =>
        JsonDocument.Parse(handler.Requests[request].Body).RootElement.GetProperty("variables");

    [Fact]
    public async Task No_matches_is_a_success_that_says_zero()
    {
        var handler = new FakeHandler(FakeHandler.Json(Mods(0)));

        var run = await Run(handler, "search", "--game", "kingdomcomedeliverance2", "--phrase", "nothing");

        Assert.Equal(0, run.ExitCode);
        var lines = run.Out.Trim().Split('\n', StringSplitOptions.TrimEntries);
        Assert.Equal("0 matches.", lines[0]);
        Assert.StartsWith("Note: No match is not proof that no such mod exists", lines[1]);
        Assert.Equal(2, lines.Length);
        Assert.Equal("", run.Err);
    }

    [Fact]
    public async Task Search_prints_the_total_first_then_each_mod()
    {
        var handler = new FakeHandler(FakeHandler.Json(Mods(70, AdultMod)));

        var run = await Run(handler, "search", "--phrase", "lockpicking");

        Assert.Equal(0, run.ExitCode);
        var lines = run.Out.Split('\n', StringSplitOptions.TrimEntries);
        Assert.Equal("70 matches, showing 1-1. Use --offset 1 for more.", lines[0]);
        Assert.Contains("[157] The Master Lockpicker  (v1.4, by Someone)  [ADULT]", lines);
        Assert.Contains("253,881 downloads, 3,768 endorsements, updated 2025-03-14", lines);
        Assert.Contains("https://www.nexusmods.com/kingdomcomedeliverance2/mods/157", lines);
        Assert.Equal("", run.Err);
    }

    [Fact]
    public async Task Json_output_is_the_typed_result()
    {
        var handler = new FakeHandler(FakeHandler.Json(Mods(70, AdultMod)));

        var run = await Run(handler, "search", "--phrase", "lockpicking", "--json");

        Assert.Equal(0, run.ExitCode);
        var json = JsonDocument.Parse(run.Out).RootElement;
        Assert.Equal(70, json.GetProperty("totalCount").GetInt32());
        var mod = json.GetProperty("mods")[0];
        Assert.Equal(157, mod.GetProperty("modId").GetInt32());
        Assert.True(mod.GetProperty("adultContent").GetBoolean());
        Assert.Equal("https://www.nexusmods.com/kingdomcomedeliverance2/mods/157", mod.GetProperty("url").GetString());
    }

    [Fact]
    public async Task Every_search_option_reaches_the_request_it_belongs_to()
    {
        var handler = new FakeHandler(FakeHandler.Json(Mods(0)));

        var run = await Run(
            handler,
            "search", "-g", "skyrim", "-p", "horse", "-p", "mount",
            "--match", "Title", "--author", "someone", "--category", "gameplay", "--tag", "lore",
            "--updated-since", "2026-01-01", "--created-since", "2025-01-01",
            "--min-downloads", "1000", "--min-endorsements", "50",
            "--sort", "ENDORSEMENTS", "--limit", "7", "--offset", "14", "--exclude-adult");

        Assert.Equal(0, run.ExitCode);
        var variables = Variables(handler);
        var filter = variables.GetProperty("filter");
        string Value(string field) => filter.GetProperty(field)[0].GetProperty("value").ToString();

        Assert.Equal("skyrim", variables.GetProperty("domain").GetString());
        Assert.Equal("skyrim", Value("gameDomainName"));
        Assert.Equal("gameplay", Value("categoryName"));
        Assert.Equal("lore", Value("tag"));
        Assert.Equal("1767225600", Value("updatedAt")); // 2026-01-01
        Assert.Equal("1735689600", Value("createdAt")); // 2025-01-01
        Assert.Equal("1000", Value("downloads"));
        Assert.Equal("50", Value("endorsements"));
        Assert.Equal("False", Value("adultContent"));

        var groups = filter.GetProperty("filter");
        var phrases = groups[0];
        Assert.Equal(2, phrases.GetProperty("nameStemmed").GetArrayLength());
        Assert.Equal("mount", phrases.GetProperty("name")[1].GetProperty("value").GetString());
        Assert.False(phrases.TryGetProperty("description", out _)); // --match title, in any letter case
        Assert.Equal("someone", groups[1].GetProperty("author")[0].GetProperty("value").GetString());

        Assert.True(variables.GetProperty("sort")[0].TryGetProperty("endorsements", out _));
        Assert.Equal(7, variables.GetProperty("count").GetInt32());
        Assert.Equal(14, variables.GetProperty("offset").GetInt32());
    }

    [Fact]
    public async Task A_missing_game_exits_3()
    {
        var handler = new FakeHandler(FakeHandler.Json(
            """{"errors":[{"message":"Game not found. Could not find Game nope","path":["game"],"extensions":{"code":"GAME_NOT_FOUND"}}],"data":{"game":null}}"""));

        var run = await Run(handler, "search", "--game", "nope", "--phrase", "x");

        Assert.Equal(3, run.ExitCode);
        Assert.Equal("", run.Out);
        Assert.StartsWith("error: Game not found", run.Err);
    }

    [Fact]
    public async Task A_rate_limit_exits_4_and_says_how_long_to_wait()
    {
        var limited = FakeHandler.Json("", HttpStatusCode.TooManyRequests);
        limited.Headers.Add("Retry-After", "120");
        var handler = new FakeHandler(limited);

        var run = await Run(handler, "search", "--phrase", "x");

        Assert.Equal(4, run.ExitCode);
        Assert.Equal("", run.Out);
        Assert.Contains("Retry after 120 seconds", run.Err);
        Assert.Single(handler.Requests);
    }

    // The three tests below run commands through the request gate. Each command is its own
    // process in real use. Here each gets its own gate and fake network, and all they share
    // is the gate's state file, as processes would. The clock is the real one.
    private static string NewStateFolder() =>
        Path.Combine(Path.GetTempPath(), "nexus-lookup-tests", Guid.NewGuid().ToString("N"));

    private static RequestGate Gate(
        HttpMessageHandler network,
        string stateFile,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        Func<DateTimeOffset>? clock = null) =>
        new(network, stateFile, clock ?? (() => DateTimeOffset.UtcNow), delay ?? Task.Delay);

    private static NexusCatalog Gated(RequestGate gate)
    {
        var http = new HttpClient(gate);
        var options = new NexusClientOptions { ApplicationVersion = "1.2.3", ApiKey = "test-key" };
        return new NexusCatalog(new NexusGraphQlClient(http, options), new NexusRestClient(http, options));
    }

    private static HttpResponseMessage RateLimitedFor120Seconds()
    {
        var limited = FakeHandler.Json("", HttpStatusCode.TooManyRequests);
        limited.Headers.Add("Retry-After", "120");
        return limited;
    }

    [Fact]
    public async Task After_a_rate_limit_the_next_command_exits_4_without_sending_anything()
    {
        var folder = NewStateFolder();
        var stateFile = Path.Combine(folder, "throttle.json");

        try
        {
            var first = await Run(
                Gated(Gate(new FakeHandler(RateLimitedFor120Seconds()), stateFile)), "search", "--phrase", "x");
            Assert.Equal(4, first.ExitCode);
            Assert.Contains("Retry after 120 seconds", first.Err);

            var network = new FakeHandler(FakeHandler.Json(Mods(0)));
            var second = await Run(Gated(Gate(network, stateFile)), "search", "--phrase", "x");

            Assert.Equal(4, second.ExitCode);
            Assert.Equal("", second.Out);
            Assert.StartsWith("error: The Nexus Mods API answered an earlier request with HTTP 429", second.Err);
            Assert.Contains("This request was not sent. Try again in ", second.Err);
            Assert.Empty(network.Requests);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task A_refusal_partway_through_find_file_exits_4_with_nothing_on_stdout()
    {
        var folder = NewStateFolder();
        var stateFile = Path.Combine(folder, "throttle.json");

        try
        {
            // find-file sends two requests here. The first is answered. While the second waits
            // for its turn, another process is rate limited, so the second is never sent.
            var network = new FakeHandler(
                FakeHandler.Json("""{"data":{"modFileContents":{"totalCount":1,"nodes":[{"gameId":7286,"modId":188,"fileId":13327,"filePath":"A/rpg_param.xml","fileSize":"2048"}]}}}"""),
                FakeHandler.Json("""{"data":{"legacyMods":{"totalCount":0,"nodes":[]},"modFilesByUid":{"totalCount":0,"nodes":[]}}}"""));
            // The clock stands still here, so the second request always has to wait for its
            // turn, however slowly the test runs. With the real clock it would not wait on a
            // machine that took more than a second between the two.
            var now = new DateTimeOffset(2027, 1, 1, 12, 30, 0, TimeSpan.Zero);
            var otherWasRateLimited = false;
            var gate = Gate(
                network,
                stateFile,
                async (_, _) =>
                {
                    var other = Gate(
                        new FakeHandler(RateLimitedFor120Seconds()), stateFile, (_, _) => Task.CompletedTask, () => now);
                    await new HttpMessageInvoker(other).SendAsync(
                        new HttpRequestMessage(HttpMethod.Post, "https://api.nexusmods.com/v2/graphql"), CancellationToken.None);
                    otherWasRateLimited = true;
                },
                () => now);

            var run = await Run(Gated(gate), "find-file", "rpg_param");

            Assert.True(otherWasRateLimited);
            Assert.Equal(4, run.ExitCode);
            Assert.Equal("", run.Out); // no half result from the one request that was answered
            Assert.Contains("This request was not sent. Try again in ", run.Err);
            Assert.Single(network.Requests);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task A_state_file_that_cannot_be_written_exits_1_without_sending_anything()
    {
        var folder = NewStateFolder();
        var stateFile = Path.Combine(folder, "throttle.json");
        Directory.CreateDirectory(folder);
        File.WriteAllText(stateFile, "{}");
        File.SetAttributes(stateFile, FileAttributes.ReadOnly);

        try
        {
            var network = new FakeHandler(FakeHandler.Json(Mods(0)));

            var run = await Run(Gated(Gate(network, stateFile)), "search", "--phrase", "x");

            Assert.Equal(1, run.ExitCode);
            Assert.Equal("", run.Out);
            Assert.StartsWith("error: Could not use the file this tool keeps to stay under the Nexus Mods API's rate limit", run.Err);
            Assert.Contains("This request was not sent.", run.Err);
            Assert.Empty(network.Requests);
        }
        finally
        {
            File.SetAttributes(stateFile, FileAttributes.Normal);
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task An_api_failure_exits_1()
    {
        var handler = new FakeHandler(FakeHandler.Json("upstream broke", HttpStatusCode.BadGateway));

        var run = await Run(handler, "games", "skyrim");

        Assert.Equal(1, run.ExitCode);
        Assert.Equal("", run.Out);
        Assert.StartsWith("error: The Nexus Mods API returned HTTP 502", run.Err);
    }

    [Theory]
    [InlineData("search")] // nothing to search for
    [InlineData("search", "--phrase", "x", "--limit", "500")]
    [InlineData("search", "--phrase", "x", "--updated-since", "yesterday")]
    [InlineData("search", "--game", "skyrim", "--phrase", "")] // must not become "list the whole game"
    [InlineData("search", "--game", "", "--phrase", "x")] // must not become "search all games"
    [InlineData("search", "--phrase", "x", "--match", "title,description")] // only the exact words are accepted
    [InlineData("search", "--phrase", "x", "--match", "both,title")] // would otherwise quietly mean "title"
    [InlineData("search", "--phrase", "x", "--match", "7")]
    [InlineData("search", "--phrase", "x", "--match", "nonsense")]
    [InlineData("search", "--phrase", "x", "--sort", "downloads,endorsements")] // would otherwise mean "updated"
    [InlineData("search", "--phrase", "x", "--sort", "3")]
    [InlineData("search", "--phrase", "x", "--author", "some*")] // the API would search for the '*' as text
    [InlineData("games", "skyrim*")]
    [InlineData("show", "157")] // --game is required
    [InlineData("show", "abc", "--game", "skyrim")]
    [InlineData("find-file", "ab")]
    [InlineData("find-file", "rpg_param", "--game", "")]
    [InlineData("file-details", "160463")] // --game is required
    [InlineData("file-details", "abc", "--game", "stardewvalley")]
    [InlineData("file-details", "0", "--game", "stardewvalley")]
    [InlineData("file-details", "160463", "--game", "../mods")]
    [InlineData("deps", "160463")] // --game is required
    [InlineData("deps", "abc", "--game", "stardewvalley")]
    [InlineData("deps", "0", "--game", "stardewvalley")]
    [InlineData("deps", "160463", "--game", "../mods")] // would otherwise change the request's path
    [InlineData("download-link", "160463")]
    [InlineData("download-link", "160463", "--game", "stardew valley")]
    [InlineData("nosuchcommand")]
    public async Task Invalid_input_exits_2_with_nothing_on_stdout_and_nothing_sent(params string[] args)
    {
        var handler = new FakeHandler();

        var run = await Run(handler, args);

        Assert.Equal(2, run.ExitCode);
        Assert.Equal("", run.Out);
        Assert.StartsWith("error: ", run.Err);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Games_has_no_offset_option_so_its_hint_does_not_mention_one()
    {
        var handler = new FakeHandler(FakeHandler.Json(
            """{"data":{"games":{"totalCount":4,"nodes":[{"id":1704,"name":"Skyrim Special Edition","domainName":"skyrimspecialedition","modCount":149957}]}}}"""));

        var run = await Run(handler, "games", "skyrim", "--limit", "1");

        Assert.Equal(0, run.ExitCode);
        Assert.StartsWith("4 games, showing 1-1. Not all are shown: use a more specific name, or raise --limit (at most 80).", run.Out);
        Assert.DoesNotContain("--offset", run.Out);
        Assert.Contains("domain: skyrimspecialedition    id: 1704    mods: 149,957", run.Out);
    }

    [Fact]
    public async Task Show_says_when_the_description_and_the_file_list_are_cut()
    {
        var handler = new FakeHandler(
            FakeHandler.Json("""{"data":{"game":{"id":7286,"name":"Kingdom Come: Deliverance II","domainName":"kingdomcomedeliverance2"}}}"""),
            FakeHandler.Json(
                """
                {"data":{
                  "mod":{"modId":157,"name":"The Master Lockpicker","summary":"Adjusts lockpicking.",
                    "description":"A fairly long description of the mod.","author":"Someone","uploader":{"name":"SomeAccount"},
                    "version":"1.4","status":"published","category":"Gameplay","adultContent":false,
                    "createdAt":"2025-02-07T01:12:30Z","updatedAt":"2025-03-14T01:20:34Z","downloads":10,"endorsements":2,
                    "tags":[],
                    "modRequirements":{
                      "dlcRequirements":[{"gameExpansion":{"name":"Legacy of the Forge"}}],
                      "nexusRequirements":{"totalCount":0,"nodes":[]},
                      "modsRequiringThisMod":{"totalCount":0,"nodes":[]}}},
                  "modFiles":[
                    {"fileId":1,"name":"Main","version":"1.4","category":"MAIN","date":1741915234,"sizeInBytes":"2048","uri":"Main.zip","description":null,"totalDownloads":5},
                    {"fileId":2,"name":"Old","version":"1.0","category":"OLD_VERSION","date":1741915000,"sizeInBytes":"1024","uri":"Old.zip","description":null,"totalDownloads":5}]}}
                """));

        var run = await Run(handler, "show", "157", "--game", "kingdomcomedeliverance2", "--max-chars", "8", "--max-files", "1");

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("[Description truncated: showing 8 of 37 characters. Use --max-chars to see more.]", run.Out);
        Assert.Contains("Files (2, showing 1):", run.Out);
        Assert.Contains("[File list truncated: showing 1 of 2. Use --max-files to see more.]", run.Out);
        Assert.Contains("Requires (0):", run.Out);
        Assert.Contains("Requires DLC (1):", run.Out);
        Assert.Contains("  - Legacy of the Forge", run.Out);
    }

    [Fact]
    public async Task Find_file_prints_its_caveats_and_marks_mods_it_could_not_name()
    {
        var handler = new FakeHandler(
            FakeHandler.Json("""{"data":{"modFileContents":{"totalCount":500,"nodes":[{"gameId":7286,"modId":188,"fileId":13327,"filePath":"A/rpg_param.xml","fileSize":"2048"}]}}}"""),
            FakeHandler.Json("""{"data":{"legacyMods":{"totalCount":0,"nodes":[]},"modFilesByUid":{"totalCount":0,"nodes":[]}}}"""));

        var run = await Run(handler, "find-file", "rpg_param");

        Assert.Equal(0, run.ExitCode);
        // Every note comes right under the total, before anything else.
        var lines = run.Out.Split('\n', StringSplitOptions.TrimEntries);
        Assert.Equal("500 matching files, showing 1-1. Use --offset 1 for more.", lines[0]);
        Assert.StartsWith("Note: All games were searched, so the order of these results means nothing.", lines[1]);
        Assert.StartsWith("Note: Unknown: 1 of the 1 uploads shown could not be looked up", lines[2]);
        Assert.StartsWith("Note: 1 of the 1 mods listed could not be looked up", lines[3]);
        Assert.Equal("The files shown are in 1 mod(s).", lines[4]);
        Assert.Contains("[188] (name unavailable: the mod could not be looked up)", run.Out);
        Assert.Contains("game ID 7286", run.Out);
        Assert.Contains("- A/rpg_param.xml  (file 13327, category unknown, 2 KB)", run.Out);
    }

    [Fact]
    public async Task Find_file_prints_a_named_mod_and_sends_its_paging_options()
    {
        const string files = """{"data":{"modFileContents":{"totalCount":2,"nodes":[{"gameId":7286,"modId":188,"fileId":1,"filePath":"a.xml","fileSize":"1"},{"gameId":7286,"modId":189,"fileId":2,"filePath":"a.xml","fileSize":"1"}]}}}""";
        const string mods = """{"data":{"legacyMods":{"totalCount":2,"nodes":[{"modId":188,"name":"Weightless Items","author":"Someone","downloads":1234,"adultContent":true,"status":"published","game":{"id":7286,"domainName":"kingdomcomedeliverance2"}},{"modId":189,"name":"No Author","author":null,"downloads":5,"adultContent":false,"status":"hidden","game":{"id":7286,"domainName":"kingdomcomedeliverance2"}}]},"modFilesByUid":{"totalCount":2,"nodes":[{"fileId":1,"category":"MAIN","game":{"id":7286}},{"fileId":2,"category":"OLD_VERSION","game":{"id":7286}}]}}}""";
        var handler = new FakeHandler(FakeHandler.Json(files), FakeHandler.Json(mods));

        var run = await Run(handler, "find-file", "a.xml", "--limit", "7", "--offset", "14");

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("[188] Weightless Items  (by Someone, 1,234 downloads)  [ADULT]", run.Out);
        // No stray comma when the author is unknown. The mod is hidden, so it is marked and counted.
        Assert.Contains("[189] No Author  (5 downloads)  [HIDDEN]", run.Out);
        Assert.Contains("Note: Not available: the status hidden, removed, not_published or wastebinned is shown for 1 of the 2 mods listed. Such a mod is not offered for download.", run.Out);
        Assert.DoesNotContain("[ADULT]  [", run.Out); // the published mod carries no status mark
        Assert.Contains("https://www.nexusmods.com/kingdomcomedeliverance2/mods/188", run.Out);
        // Each match shows its upload's category, and the note counts the ones that are not current.
        Assert.Contains("- a.xml  (file 1, MAIN, 1 B)", run.Out);
        Assert.Contains("- a.xml  (file 2, OLD_VERSION, 1 B)", run.Out);
        Assert.Contains("Note: Not current: 1 of the 2 uploads shown", run.Out);
        Assert.Equal(7, Variables(handler).GetProperty("count").GetInt32());
        Assert.Equal(14, Variables(handler).GetProperty("offset").GetInt32());
    }

    [Theory]
    [InlineData("hidden", "  [HIDDEN]", "Not available:")]
    [InlineData("under_review", "  [UNDER_REVIEW]", "Unknown status:")] // a status the tool does not know
    [InlineData("", "  [STATUS UNKNOWN]", "Unknown status:")]
    public async Task Find_file_marks_a_mod_that_is_not_published_in_text_and_json(string status, string mark, string note)
    {
        const string files = """{"data":{"modFileContents":{"totalCount":1,"nodes":[{"gameId":7286,"modId":188,"fileId":1,"filePath":"a.xml","fileSize":"1"}]}}}""";
        var lookup = """{"data":{"legacyMods":{"totalCount":1,"nodes":[{"modId":188,"name":"Weightless Items","author":"Someone","downloads":1234,"adultContent":false,"status":"STATUS","game":{"id":7286,"domainName":"kingdomcomedeliverance2"}}]},"modFilesByUid":{"totalCount":1,"nodes":[{"fileId":1,"category":"MAIN","game":{"id":7286}}]}}}""".Replace("STATUS", status);

        var text = await Run(new FakeHandler(FakeHandler.Json(files), FakeHandler.Json(lookup)), "find-file", "a.xml");
        var json = await Run(new FakeHandler(FakeHandler.Json(files), FakeHandler.Json(lookup)), "find-file", "a.xml", "--json");

        Assert.Contains("[188] Weightless Items  (by Someone, 1,234 downloads)" + mark, text.Out);
        Assert.Contains("Note: " + note, text.Out);
        // JSON readers get the status itself: the note only gives a count.
        var root = JsonDocument.Parse(json.Out).RootElement;
        Assert.Equal(status, root.GetProperty("mods")[0].GetProperty("status").GetString());
        Assert.Contains(root.GetProperty("caveats").EnumerateArray(), c => c.GetString()!.StartsWith(note));
    }

    [Fact]
    public async Task Find_file_json_carries_each_uploads_category_and_null_when_unknown()
    {
        const string files = """{"data":{"modFileContents":{"totalCount":2,"nodes":[{"gameId":7286,"modId":188,"fileId":1,"filePath":"a.xml","fileSize":"1"},{"gameId":7286,"modId":188,"fileId":2,"filePath":"a.xml","fileSize":"1"}]}}}""";
        const string lookup = """{"data":{"legacyMods":{"totalCount":0,"nodes":[]},"modFilesByUid":{"totalCount":1,"nodes":[{"fileId":1,"category":"MAIN","game":{"id":7286}}]}}}""";
        var handler = new FakeHandler(FakeHandler.Json(files), FakeHandler.Json(lookup));

        var run = await Run(handler, "find-file", "a.xml", "--json");

        Assert.Equal(0, run.ExitCode);
        var matches = JsonDocument.Parse(run.Out).RootElement.GetProperty("mods")[0].GetProperty("files");
        Assert.Equal("MAIN", matches[0].GetProperty("category").GetString());
        Assert.Equal(JsonValueKind.Null, matches[1].GetProperty("category").ValueKind);
    }

    [Theory]
    [InlineData(false, "DESC")] // the default: newest mods first
    [InlineData(true, "ASC")]
    public async Task Find_file_oldest_first_reaches_the_request(bool oldestFirst, string direction)
    {
        var handler = new FakeHandler(FakeHandler.Json("""{"data":{"modFileContents":{"totalCount":0,"nodes":[]}}}"""));
        string[] args = oldestFirst ? ["find-file", "a.xml", "--oldest-first"] : ["find-file", "a.xml"];

        var run = await Run(handler, args);

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(direction, Variables(handler).GetProperty("sort")[0].GetProperty("modId").GetProperty("direction").GetString());
    }

    [Fact]
    public async Task A_value_starting_with_an_at_sign_is_searched_for_not_read_as_a_file()
    {
        var handler = new FakeHandler(FakeHandler.Json(Mods(0)));

        var run = await Run(handler, "search", "--author", "@ace");

        Assert.Equal(0, run.ExitCode);
        var authors = Variables(handler).GetProperty("filter").GetProperty("filter")[0];
        Assert.Equal("@ace", authors.GetProperty("author")[0].GetProperty("value").GetString());
    }

    [Fact]
    public async Task No_games_found_prints_its_note_and_the_limit_reaches_the_request()
    {
        var handler = new FakeHandler(FakeHandler.Json("""{"data":{"games":{"totalCount":0,"nodes":[]}}}"""));

        var run = await Run(handler, "games", "kingdom cmoe", "--limit", "3");

        Assert.Equal(0, run.ExitCode);
        var lines = run.Out.Trim().Split('\n', StringSplitOptions.TrimEntries);
        Assert.Equal("0 games.", lines[0]);
        Assert.StartsWith("Note: No match does not mean Nexus Mods lacks the game", lines[1]);
        Assert.Equal(3, Variables(handler).GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task An_empty_find_file_result_says_why_it_proves_little()
    {
        var handler = new FakeHandler(FakeHandler.Json("""{"data":{"modFileContents":{"totalCount":0,"nodes":[]}}}"""));

        var run = await Run(handler, "find-file", "nothing.xyz");

        Assert.Equal(0, run.ExitCode);
        Assert.StartsWith("0 matching files.", run.Out);
        Assert.Contains("Note: No match does not prove that no mod changes this file", run.Out);
    }

    [Fact]
    public async Task Json_output_carries_the_caveats_too()
    {
        var handler = new FakeHandler(FakeHandler.Json("""{"data":{"modFileContents":{"totalCount":0,"nodes":[]}}}"""));

        var run = await Run(handler, "find-file", "nothing.xyz", "--json");

        Assert.Equal(0, run.ExitCode);
        var caveats = JsonDocument.Parse(run.Out).RootElement.GetProperty("caveats");
        Assert.Contains(".pak", caveats[0].GetString());
    }

    [Theory]
    [InlineData(null, true, true)] // --match left out: the default must search both
    [InlineData("both", true, true)]
    [InlineData("title", true, false)]
    [InlineData("description", false, true)]
    public async Task Each_match_word_searches_the_fields_it_names(string? word, bool title, bool description)
    {
        var handler = new FakeHandler(FakeHandler.Json(Mods(0)));
        string[] args = word is null ? ["search", "--phrase", "x"] : ["search", "--phrase", "x", "--match", word];

        await Run(handler, args);

        var phrases = Variables(handler).GetProperty("filter").GetProperty("filter")[0];
        Assert.Equal(title, phrases.TryGetProperty("nameStemmed", out _));
        Assert.Equal(description, phrases.TryGetProperty("description", out _));
    }

    [Theory]
    [InlineData("relevance", "relevance")]
    [InlineData("downloads", "downloads")]
    [InlineData("endorsements", "endorsements")]
    [InlineData("updated", "updatedAt")]
    [InlineData("created", "createdAt")]
    public async Task Each_sort_word_sorts_by_the_field_it_names(string word, string field)
    {
        var handler = new FakeHandler(FakeHandler.Json(Mods(0)));

        // Each word is tried where it is not already the default: relevance is the default
        // with a phrase, downloads without one.
        string[] filter = word == "relevance" ? ["--author", "someone"] : ["--phrase", "x"];
        await Run(handler, ["search", .. filter, "--sort", word]);

        Assert.True(Variables(handler).GetProperty("sort")[0].TryGetProperty(field, out _));
    }

    [Fact]
    public async Task A_failed_mod_lookup_in_find_file_exits_1_with_nothing_on_stdout()
    {
        var handler = new FakeHandler(
            FakeHandler.Json("""{"data":{"modFileContents":{"totalCount":1,"nodes":[{"gameId":7286,"modId":188,"fileId":13327,"filePath":"A/rpg_param.xml","fileSize":"2048"}]}}}"""),
            FakeHandler.Json("<html>\nBad Gateway\n</html>", HttpStatusCode.BadGateway));

        var run = await Run(handler, "find-file", "rpg_param");

        Assert.Equal(1, run.ExitCode);
        Assert.Equal("", run.Out);
        Assert.StartsWith("error: ", run.Err);
    }

    [Theory]
    [InlineData(999, 1, "Use --offset 1000 for more.")] // the cap itself is still a valid offset
    [InlineData(999, 2, "Use --offset 1000 for the last page that can be reached.")]
    [InlineData(1000, 1, "More remain, but paging stops at offset 1000. Narrow the search instead.")]
    public async Task The_paging_hint_only_suggests_offsets_the_command_accepts(int offset, int rows, string hint)
    {
        var nodes = string.Join(",", Enumerable.Repeat(AdultMod, rows));
        var handler = new FakeHandler(FakeHandler.Json(Mods(5000, nodes)));

        var run = await Run(handler, "search", "--phrase", "x", "--offset", offset.ToString());

        Assert.Equal(0, run.ExitCode);
        Assert.EndsWith(hint, run.Out.Split('\n')[0].Trim());
    }

    [Fact]
    public async Task Deps_prints_the_total_first_then_each_dependency_with_its_range()
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json(RestFixtures.Dependencies()));

        var run = await Run(handler, "deps", "160463", "--game", "stardewvalley");

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("", run.Err);
        var lines = run.Out.Split('\n', StringSplitOptions.TrimEntries);
        Assert.Equal("2 dependencies and 1 DLC requirement declared on this upload.", lines[0]);
        Assert.StartsWith("Note: Only what is declared on this upload is listed.", lines[1]);
        Assert.Contains("Upload: Content Patcher 2.9.1  (file 160463 in stardewvalley, v2.9.1, MAIN, 2026-03-15, 380.8 KB = 389,967 bytes, security scan: cleared)", lines);

        Assert.Contains("Requires:", lines);
        Assert.Contains("- [2400] SMAPI - Stardew Modding API", lines);
        Assert.Contains("https://www.nexusmods.com/stardewvalley/mods/2400", lines);
        Assert.Contains("file \"SMAPI\": \"SMAPI 4.4.0\" (file 153074, v4.4.0) or any later upload", lines);

        Assert.Contains("Requires one of these 2:", lines);
        Assert.Contains("- [500] Library A  [ADULT]  [HIDDEN]", lines);
        Assert.Contains("file \"Lib A\": from \"Lib A 1.0\" (file 9001, v1.0) through \"Lib A 1.4\" (file 9005, v1.4)", lines);
        // The API sent neither a status nor an adult flag for this mod.
        Assert.Contains("- [501] Library B  [ADULT UNKNOWN]  [STATUS UNKNOWN]", lines);
        Assert.Contains(lines, l => l.StartsWith("Note: For 1 of the mods listed the API gave no status"));
        Assert.Contains("file \"Lib B\": only \"Lib B 2.0\" (file 9100, v2.0)", lines);

        Assert.Contains("Requires one of these DLCs: Expansion One, Expansion Two", lines);
    }

    [Fact]
    public async Task Deps_with_nothing_declared_is_a_success_that_says_why_it_proves_little()
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json(RestFixtures.NoDependencies));

        var run = await Run(handler, "deps", "160463", "-g", "stardewvalley");

        Assert.Equal(0, run.ExitCode);
        var lines = run.Out.Trim().Split('\n', StringSplitOptions.TrimEntries);
        Assert.Equal("0 dependencies and 0 DLC requirements declared on this upload.", lines[0]);
        Assert.StartsWith("Note: Nothing is declared on this upload. That is not proof that it needs nothing", lines[1]);
        Assert.StartsWith("Note: The API does not say which mod this upload belongs to", lines[2]);
        Assert.StartsWith("Upload: Content Patcher 2.9.1", lines[3]);
        Assert.Equal(4, lines.Length);
    }

    [Fact]
    public async Task Deps_json_is_the_typed_result()
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json(RestFixtures.Dependencies()));

        var run = await Run(handler, "deps", "160463", "--game", "stardewvalley", "--json");

        Assert.Equal(0, run.ExitCode);
        var json = JsonDocument.Parse(run.Out).RootElement;
        Assert.Equal(160463, json.GetProperty("upload").GetProperty("fileId").GetInt32());
        var option = json.GetProperty("dependencies")[0].GetProperty("anyOf")[0];
        Assert.Equal(2400, option.GetProperty("modId").GetInt32());
        Assert.Equal(153074, option.GetProperty("from").GetProperty("fileId").GetInt32());
        Assert.Equal(JsonValueKind.Null, option.GetProperty("through").ValueKind);
        Assert.Equal("Expansion One", json.GetProperty("dlcDependencies")[0].GetProperty("anyOf")[0].GetString());
        Assert.True(json.GetProperty("caveats").GetArrayLength() > 0);
    }

    [Fact]
    public async Task Download_link_prints_the_count_first_then_the_notes_the_upload_and_each_link()
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json(RestFixtures.TwoLinks()));

        var run = await Run(handler, "download-link", "160463", "--game", "stardewvalley");

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("", run.Err);
        var lines = run.Out.Split('\n', StringSplitOptions.TrimEntries);
        Assert.Equal("2 download links, valid until 2027-01-02 01:28 UTC.", lines[0]);
        Assert.StartsWith("Note: These links are signed for the account the API key belongs to", lines[1]);
        Assert.StartsWith("Note: Nexus records a download of this file each time links are issued", lines[2]);
        Assert.StartsWith("Note: The API does not say which mod this upload belongs to", lines[3]);
        Assert.StartsWith("Upload: Content Patcher 2.9.1  (file 160463 in stardewvalley", lines[4]);
        Assert.Contains("Nexus Global Content Delivery Network  (cf-files.nexusmods.com)", lines);
        Assert.Contains("https://cf-files.nexusmods.com/cdn/1303/1915/Content%20Patcher%202.9.1-1915-2-9-1-1773542770.zip" + RestFixtures.Signature, lines);
        Assert.Contains("Amsterdam (Premium)  (amsterdam-premium.nexus-cdn.com)", lines);
    }

    [Fact]
    public async Task Download_link_json_carries_each_links_host_and_the_caveats()
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json(RestFixtures.TwoLinks()));

        var run = await Run(handler, "download-link", "160463", "--game", "stardewvalley", "--json");

        Assert.Equal(0, run.ExitCode);
        var json = JsonDocument.Parse(run.Out).RootElement;
        var link = json.GetProperty("links")[1];
        Assert.Equal("Amsterdam (Premium)", link.GetProperty("location").GetString());
        Assert.Equal("amsterdam-premium.nexus-cdn.com", link.GetProperty("host").GetString());
        Assert.StartsWith("https://amsterdam-premium.nexus-cdn.com/", link.GetProperty("url").GetString());
        Assert.Equal(389967, json.GetProperty("upload").GetProperty("sizeBytes").GetInt64());
        Assert.Equal("2027-01-02T01:28:54+00:00", json.GetProperty("expiresAt").GetString());
        Assert.Equal(3, json.GetProperty("caveats").GetArrayLength());
    }

    [Fact]
    public async Task Download_link_with_no_allowed_link_exits_1_and_prints_no_link()
    {
        var handler = new FakeHandler(
            FakeHandler.Json(RestFixtures.Upload()),
            FakeHandler.Json(RestFixtures.Links(("Elsewhere", "https://downloads.evil.example/a.zip" + RestFixtures.Signature))));

        var run = await Run(handler, "download-link", "160463", "--game", "stardewvalley");

        Assert.Equal(1, run.ExitCode);
        Assert.Equal("", run.Out);
        Assert.Contains("https://downloads.evil.example", run.Err);
        Assert.DoesNotContain("a.zip", run.Err);
    }

    [Theory]
    [InlineData("file-details")]
    [InlineData("deps")]
    [InlineData("download-link")]
    public async Task A_command_that_needs_the_key_exits_5_without_one_and_says_how_to_set_it(string command)
    {
        var handler = new FakeHandler { ApiKey = null };

        var run = await Run(handler, command, "160463", "--game", "stardewvalley");

        Assert.Equal(5, run.ExitCode);
        Assert.Equal("", run.Out);
        var lines = run.Err.Trim().Split('\n', StringSplitOptions.TrimEntries);
        Assert.Equal("error: This command needs a personal Nexus Mods API key, and none is set.", lines[0]);
        Assert.StartsWith("Set the NEXUSMODS_API_KEY environment variable", lines[1]);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task A_key_the_api_does_not_accept_exits_5_and_is_not_printed()
    {
        var handler = new FakeHandler(FakeHandler.Json(
            """{"title":"Unauthorized","status":401,"detail":"The key test-key is not valid"}""",
            HttpStatusCode.Unauthorized));

        var run = await Run(handler, "deps", "160463", "--game", "stardewvalley");

        Assert.Equal(5, run.ExitCode);
        Assert.Equal("", run.Out);
        Assert.Contains("did not accept the API key", run.Err);
        // The API repeated the key in its answer, and the tool must not pass that on.
        Assert.Contains("The key [API key] is not valid", run.Err);
        Assert.DoesNotContain("test-key", run.Err);
    }

    [Fact]
    public async Task The_commands_that_need_no_key_work_without_one()
    {
        var handler = new FakeHandler(FakeHandler.Json(Mods(0))) { ApiKey = null };

        var run = await Run(handler, "search", "--phrase", "x");

        Assert.Equal(0, run.ExitCode);
    }

    [Theory]
    [InlineData("file-details")]
    [InlineData("deps")]
    [InlineData("download-link")]
    public async Task An_unknown_file_exits_3(string command)
    {
        var handler = new FakeHandler(FakeHandler.Json(
            """{"title":"Not Found","status":404,"detail":"File ID 999 not found for stardewvalley"}""",
            HttpStatusCode.NotFound));

        var run = await Run(handler, command, "999", "--game", "stardewvalley");

        Assert.Equal(3, run.ExitCode);
        Assert.Equal("", run.Out);
        Assert.Equal("error: File ID 999 not found for stardewvalley", run.Err.Trim());
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("deps")]
    [InlineData("download-link")]
    public async Task A_rate_limit_partway_through_a_command_that_needs_the_key_exits_4_with_nothing_on_stdout(string command)
    {
        var folder = NewStateFolder();
        var stateFile = Path.Combine(folder, "throttle.json");

        try
        {
            // The upload is found, then the second request is rate limited. Through the gate,
            // as in real use, so the wait between the two requests is the gate's own.
            var network = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), RateLimitedFor120Seconds());

            var run = await Run(Gated(Gate(network, stateFile)), command, "160463", "--game", "stardewvalley");

            Assert.Equal(4, run.ExitCode);
            Assert.Equal("", run.Out); // no half result from the one request that was answered
            Assert.Contains("Retry after 120 seconds", run.Err);
            Assert.Equal(2, network.Requests.Count);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task A_failed_links_request_exits_1_and_warns_against_simply_running_it_again()
    {
        var handler = new FakeHandler(
            FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json("<html>Bad Gateway</html>", HttpStatusCode.BadGateway));

        var run = await Run(handler, "download-link", "160463", "--game", "stardewvalley");

        Assert.Equal(1, run.ExitCode);
        Assert.Equal("", run.Out);
        Assert.Contains("Nexus may have recorded a download for this attempt", run.Err);
    }

    [Fact]
    public async Task Json_may_also_be_written_before_the_command()
    {
        // The README's permission rules have to allow for this word order.
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()), FakeHandler.Json(RestFixtures.TwoLinks()));

        var run = await Run(handler, "--json", "download-link", "160463", "--game", "stardewvalley");

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(2, JsonDocument.Parse(run.Out).RootElement.GetProperty("links").GetArrayLength());
    }

    [Fact]
    public async Task File_details_prints_the_upload_line_then_its_notes()
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload(category: "old_version", scan: "pending")));

        var run = await Run(handler, "file-details", "160463", "--game", "stardewvalley");

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("", run.Err);
        var lines = run.Out.Trim().Split('\n', StringSplitOptions.TrimEntries);
        Assert.Equal("Upload: Content Patcher 2.9.1  (file 160463 in stardewvalley, v2.9.1, OLD_VERSION, 2026-03-15, 380.8 KB = 389,967 bytes, security scan: pending)", lines[0]);
        Assert.Equal(4, lines.Length);
        Assert.All(lines.Skip(1), l => Assert.StartsWith("Note: ", l));
        Assert.Contains(lines, l => l.StartsWith("Note: The API does not say which mod this upload belongs to"));
        Assert.Contains("Note: Nexus's security scan status for this upload is \"pending\", not \"cleared\".", lines);
        Assert.Contains(lines, l => l.StartsWith("Note: This upload's category is OLD_VERSION"));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task File_details_json_is_the_typed_result_with_the_exact_size()
    {
        var handler = new FakeHandler(FakeHandler.Json(RestFixtures.Upload()));

        var run = await Run(handler, "file-details", "160463", "-g", "stardewvalley", "--json");

        Assert.Equal(0, run.ExitCode);
        var json = JsonDocument.Parse(run.Out).RootElement;
        var upload = json.GetProperty("upload");
        Assert.Equal(160463, upload.GetProperty("fileId").GetInt32());
        Assert.Equal(389967, upload.GetProperty("sizeBytes").GetInt64());
        Assert.Equal("cleared", upload.GetProperty("securityScanStatus").GetString());
        Assert.Equal(1, json.GetProperty("caveats").GetArrayLength());
    }
}
