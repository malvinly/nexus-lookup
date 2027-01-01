# nexus-lookup

A small C# command-line tool that searches the [Nexus Mods](https://www.nexusmods.com) catalog. It exists mainly to answer "does a mod that does X already exist?" when you don't know the mod's name or author, and it is built so that Claude Code can run it.

> **This is a personal, unofficial tool.** It is not affiliated with or endorsed by Nexus Mods. If you run it, you are responsible for following the [Nexus Mods API Acceptable Use Policy](https://help.nexusmods.com/article/114-api-acceptable-use-policy) and for using your own API key where one is needed. There are no packages or release binaries; build it from source.

## Setup

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
git clone https://github.com/malvinly/nexus-lookup.git
cd nexus-lookup
dotnet build
dotnet test
```

To run it without installing:

```powershell
dotnet run --project src/NexusLookup.Cli -- games "kingdom come"
```

### Install as a global tool (Windows)

This packs the CLI into a local folder and installs it from there, so `nexus-lookup` works from any directory. Nothing is downloaded from or published to NuGet.

```powershell
dotnet pack src/NexusLookup.Cli -c Release -o artifacts
dotnet tool install --global NexusLookup.Cli --source artifacts
```

To update after pulling or changing the code, uninstall first. `dotnet tool update` does nothing when the version number is unchanged.

```powershell
dotnet tool uninstall --global NexusLookup.Cli
dotnet pack src/NexusLookup.Cli -c Release -o artifacts
dotnet tool install --global NexusLookup.Cli --source artifacts
```

If `nexus-lookup` is not found afterwards, open a new terminal so it picks up `%USERPROFILE%\.dotnet\tools` on your `PATH`.

### Or copy a single `.exe` (Windows)

This builds one file that you can copy to any folder on your `PATH`. It still needs the .NET 10 runtime, which the SDK includes.

```powershell
dotnet publish src/NexusLookup.Cli -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o artifacts/publish
```

Copy `artifacts\publish\nexus-lookup.exe`. The `.pdb` files next to it are debug symbols and are not needed. To update, publish again and overwrite the copy.

## Commands

Every command prints compact text by default and JSON with `--json`. Results go to stdout; errors go to stderr. Run any command with `--help` for all of its options.

### `games`

Finds a game's domain name and numeric ID from part of its name. The domain name is what the other commands take as `--game`.

```
nexus-lookup games "kingdom come"
```

### `search`

Searches mods by phrase and filters, and always prints the total number of matches.

```
nexus-lookup search --game kingdomcomedeliverance2 --phrase lockpicking --phrase "lock pick" --min-downloads 1000 --sort relevance
```

- `--phrase` can be repeated. A mod matches if any phrase matches, so synonyms fit in one call. Within one phrase every word must be present, in any order.
- `--game` is optional. Without it, all games are searched.
- `--match title|description|both` chooses where phrases are looked for. The default is both.
- `--author`, `--category` and `--tag` match part of the name and ignore case.
- `--updated-since` and `--created-since` take a date as `yyyy-MM-dd`, read as UTC.
- `--min-downloads` and `--min-endorsements` set lower bounds.
- `--sort relevance|downloads|endorsements|updated|created`. The default is relevance when a phrase is given and downloads otherwise.
- `--limit` (1 to 80, default 20) and `--offset` (0 to 1000) page through results.
- Adult mods are included and marked `[ADULT]`, so an existence check doesn't miss anything. `--exclude-adult` leaves them out.

### `show`

Shows one mod in full: its description converted from BBCode and HTML to plain text, tags, category, requirements, the mods that require it, and its files.

```
nexus-lookup show 157 --game kingdomcomedeliverance2
```

Long output is cut off and says so. `--max-chars` (default 4000) sets the description length and `--max-files` (default 20) the number of files listed.

### `find-file`

Finds mods whose archives contain a given file name or path, grouped by mod.

```
nexus-lookup find-file rpg_param --game kingdomcomedeliverance2
nexus-lookup find-file Libs/Tables/rpg/rpg_param.xml
```

A value with a slash is matched against the whole path; anything else against the file name. Matching is partial and ignores case. The total counts matching files, not mods. With `--game`, the newest mods come first. Add `--oldest-first` to reverse that: when a file belongs to one particular mod, such as a plugin named after it, that mod is usually among the oldest, and its patches and translations would otherwise come first. Without `--game`, all games are searched and the order means nothing, because mod IDs are numbered per game.

### Exit codes

| Code | Meaning |
| --- | --- |
| 0 | Success, including when nothing matched |
| 1 | API or network error |
| 2 | Invalid input |
| 3 | Game or mod not found |
| 4 | Rate limited, by the API or by the tool's own request limit (the message says how long to wait) |
| 130 | Cancelled (Ctrl+C) |

## Known limits

- It uses the Nexus Mods GraphQL v2 API, which Nexus describes as a work in progress that can change without warning. If a field is renamed or removed, commands will fail with an error that quotes the API's own message; if a field changes type, the error says the response did not have the expected shape.
- The API returns at most 80 results per call. Paging is capped at an offset of 1000 on purpose: this is a lookup tool, not a crawler.
- Search depends on what authors wrote. A mod whose name and description never mention your words will not be found, so try several short synonyms before concluding that nothing exists. The one-line summary shown with each result is not searched: the API has no filter for it.
- A search hit is a candidate, not a confirmation. Every word of a phrase must be present, but they can be anywhere in a long description, so read the summary or run `show` before concluding that a mod does what you are looking for.
- When many mods match, the default relevance order can leave the best-known mod far down the list. Sorting by downloads usually brings it back: in Fallout 4, "character creation" and "face presets" together matched 2,314 mods, and LooksMenu was not in the first 80 by relevance but second with `--sort downloads`. Sorting by downloads has the opposite blind spot: it pushes small and new mods down. `search` prints a note naming the blind spot of the order used whenever a phrase search has more matches than it shows.
- `find-file` lists the files inside an uploaded archive, but not what is inside a packed file such as a `.pak`. Some mods are missing from the file index altogether. The file index also covers old and archived uploads, so each match is labeled with its upload's category: `MAIN`, `UPDATE`, `OPTIONAL` and `MISCELLANEOUS` are current, `OLD_VERSION`, `ARCHIVED` and `REMOVED` are not. A match in a current upload shows that the mod ships the file, while no match proves little. A mod's matches can be split across pages, so its current upload may be on a different page from its old ones.
- `find-file` cannot sort by relevance, because the API offers no such order for files. With `--game` it lists the newest mods first, or the oldest with `--oldest-first`; without `--game` the order means nothing, and for a common file name only the first 1,080 files can be reached.
- `find-file` can list a mod that is hidden, removed or was never published, because the file index still holds its files. Such a mod is marked with its status (for example `[HIDDEN]`, `status` in JSON) and a note counts them. A status the tool does not know is marked too, and the note then says that it is not known whether the mod can be downloaded. A mod the API returns nothing for is listed by ID only.
- `search` and `find-file` print `Note:` lines (a `caveats` list in JSON) when a result is easy to over-read: when nothing matched, when a phrase search has more matches than it shows, when file matches are in old uploads, when only part of the file matches is shown, when all games were searched for a file, when a listed mod is not published, and when some mods or uploads could not be looked up. `games` does the same when nothing matched.
- An empty value such as `--phrase ""` or `--game ""` is an error rather than "not given", so a script with an empty variable cannot silently widen a search.
- `show` builds links for required mods only when they belong to the same game.
- A `*` in a phrase, file name, game name, author, category or tag is an error: partial matching is built in, and the API would search for the `*` as text.
- The tool keeps itself well under the API's rate limit. The documented limits are 20,000 requests in 24 hours, then 500 an hour, and responses to requests without a key do not say how much is left. So the tool counts its own requests in a small file, `.nexus-lookup/throttle.json` in your user profile folder, which every running copy shares. Requests start at least one second apart: commands started together take turns, and `show` and `find-file`, which send two or three requests, take a second or two longer. After 300 requests in an hour, or when a request would have to wait more than ten seconds for its turn, the command stops with exit code 4 and says when to try again. When the hourly count is used up, that is the moment a whole command fits again (three requests), not just one request. There are no options to change these numbers.
- On HTTP 429 the tool reports the API's `Retry-After` value and stops. It never retries on its own, and until that wait is over every later command stops with exit code 4 without sending anything. When the API gives no `Retry-After`, the wait lasts until the next full hour GMT, which is when the documented hourly quota starts again, and the error says so. A wait of more than 24 hours is cut to 24 hours, so a wrong header or a wrong clock cannot stop the tool for days.
- A refusal can come partway through `show` or `find-file`, after an earlier request of the same command was answered. The command then fails as a whole and prints no partial result.
- If the throttle file cannot be opened or written, the command fails with exit code 1 and sends nothing. Deleting the file resets the count and any wait in progress.
- Only `api.nexusmods.com` is called, and redirects are not followed. The tool never reads nexusmods.com pages and performs no write operations.

## Use with Claude Code

`skills/nexus-lookup/SKILL.md` teaches Claude Code when and how to use the CLI. To make it available in every project, copy it into your personal skills directory. Run the same command again to update it.

```powershell
New-Item -ItemType Directory -Force "$env:USERPROFILE\.claude\skills\nexus-lookup" | Out-Null; Copy-Item -Force skills\nexus-lookup\SKILL.md "$env:USERPROFILE\.claude\skills\nexus-lookup\"
```

To let Claude Code run the tool without asking each time, add these rules to `permissions.allow` in `%USERPROFILE%\.claude\settings.json`. There are two because Claude Code on Windows has separate Bash and PowerShell tools, and a rule for one does not cover the other.

```json
{
  "permissions": {
    "allow": [
      "Bash(nexus-lookup *)",
      "PowerShell(nexus-lookup *)"
    ]
  }
}
```

## How the code is organized

- `src/NexusLookup.Core` holds everything that is not specific to a command line: the API client, filter building, text cleanup, typed request and result models, and error types.
- `src/NexusLookup.Cli` parses arguments, calls Core and prints the result. It contains no search logic. It also holds the request gate (`RequestGate.cs`), which every request passes through on its way out.
- `tests/NexusLookup.Cli.Tests` runs whole command lines against a fake network and checks what is printed and which exit code comes back.
- `tests/NexusLookup.Core.Tests` tests Core with a fake `HttpMessageHandler`. A few live smoke tests call the real API and only run when you opt in:

```powershell
$env:NEXUS_LOOKUP_LIVE = "1"; dotnet test --filter "FullyQualifiedName~LiveTests"; Remove-Item Env:NEXUS_LOOKUP_LIVE
```

### How an MCP server would plug in

Core was written so that another host can use it unchanged. A future `NexusLookup.Mcp` project would reference `NexusLookup.Core` and do what the CLI's `Program.cs` does:

1. Create one `HttpClient` with automatic redirects turned off and a `NexusClientOptions` with the application version, and build `new NexusCatalog(new NexusGraphQlClient(http, options))`.
2. Expose each `NexusCatalog` method as one tool: `SearchAsync`, `GetModAsync`, `FindFileAsync` and `FindGamesAsync`. Each takes a typed request and a `CancellationToken` and returns a typed result that serializes straight to JSON.
3. Catch `NexusException` and map its subtypes (`InvalidInputException`, `NotFoundException`, `RateLimitedException`, `ApiException`) to MCP tool errors.

Validation and limits live in Core, so the MCP server would enforce the same rules as the CLI without repeating them. The request gate is the exception: it is part of the CLI project today, and an MCP server would have to put the same gate, with the same state file, into its `HttpClient` so that both hosts share one budget. Core never reads the console, arguments, environment variables or exit codes.

## License

[MIT](LICENSE)
