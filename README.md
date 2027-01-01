# nexus-lookup

A small C# command-line tool that searches the [Nexus Mods](https://www.nexusmods.com) catalog. It exists mainly to answer "does a mod that does X already exist?" when you don't know the mod's name or author, and it is built so that Claude Code can run it. Three more commands work on one uploaded file, with your own API key: `file-details` shows its name, version, size and security scan status, `deps` lists the dependencies it declares, and `download-link` prints download links for it. The tool itself never downloads a file.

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

### API key (only for `file-details`, `deps` and `download-link`)

`games`, `search`, `show` and `find-file` need no key. `file-details`, `deps` and `download-link` use the REST v3 API, which wants your personal API key (nexusmods.com, Settings, API keys). The tool reads it from the `NEXUSMODS_API_KEY` environment variable and from nowhere else: there is no option and no config file for it, so it does not end up in a shell history or in a repository. This sets it for your Windows user and asks for the key with hidden input:

```powershell
[Environment]::SetEnvironmentVariable('NEXUSMODS_API_KEY', (Read-Host 'Nexus API key' -MaskInput), 'User')
```

Programs that were already running, terminals and Claude Code included, do not see the variable until they are restarted. The key is sent only to `api.nexusmods.com/v3`, never to the GraphQL API or a download host, and the tool never prints it.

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

### `file-details`

Shows one upload's details: name, version, category, upload date, exact size in bytes and Nexus's security scan status. It takes the file ID that `show` and `find-file` print, sends one request and has no side effect. Needs the API key.

```
nexus-lookup file-details 160463 --game stardewvalley
```

It prints a note when the scan status is not `cleared` or the category is not a current one. These are the same notes `download-link` prints about the upload, so they can be read before a download is recorded.

### `deps`

Lists the dependencies one upload declares: which other mods' files it needs, and which of their uploads it accepts. It takes the file ID that `show` and `find-file` print. Needs the API key.

```
nexus-lookup deps 160463 --game stardewvalley
```

This is different from the requirements `show` lists, which belong to the mod as a whole. A dependency here is declared on one upload and points at a range of uploads of another mod's file, not at version text. Each dependency lists one or more options, any one of which satisfies it. A required mod that is not published is marked with its status, and one the API gave no status or adult flag for is marked `[STATUS UNKNOWN]` or `[ADULT UNKNOWN]`.

`file-details`, `deps` and `download-link` take a file ID and nothing else, and the API does not say which mod an upload belongs to. A number that is really a mod ID can name a real upload of another mod, so take the file ID from that mod's `show` output. All three commands print a note saying so.

### `download-link`

Prints download links for one upload, with the upload's name, version, category, exact size and security scan status. `file-details` and `deps` print the same line about the upload, and the same notes when the scan status is not `cleared` or the category is not a current one, without any side effect. Needs the API key, and works without a visit to the website only for Premium accounts.

```
nexus-lookup download-link 160463 --game stardewvalley
```

It does not download anything. Nexus records a download each time links are issued, so run it only when the file is going to be downloaded. The links are signed for your account and expire after a few hours: do not share or store them. Only https links on `cf-files.nexusmods.com` or on a host under `nexus-cdn.com` are printed; a link anywhere else is left out and a note says so, and if none is left the command fails. A link is written so that it is safe inside single quotes on a command line: every character of the file name that is not a letter, a digit or one of `-._~` is percent-encoded. A link that a `#` or `?` in the file name cut short is left out like one on another host. When the command fails with an API error after the links were asked for, the error says that Nexus may have recorded a download, so that it is not simply run again. A command that was cancelled at that point gives no such warning.

### Exit codes

| Code | Meaning |
| --- | --- |
| 0 | Success, including when nothing matched |
| 1 | API or network error |
| 2 | Invalid input |
| 3 | Game, mod or file not found |
| 4 | Rate limited, by the API or by the tool's own request limit (the message says how long to wait) |
| 5 | API key missing or not accepted (`file-details`, `deps` and `download-link` only) |
| 130 | Cancelled (Ctrl+C) |

## Known limits

- It uses the Nexus Mods GraphQL v2 API, which Nexus describes as a work in progress that can change without warning. If a field is renamed or removed, commands will fail with an error that quotes the API's own message; if a field changes type, the error says the response did not have the expected shape.
- `file-details`, `deps` and `download-link` use REST v3 endpoints that Nexus marks as Experimental: they may change or be removed. A response with an unexpected shape is an error, never a shorter result. That includes a dependency with nothing that satisfies it.
- `deps` shows what is declared on one upload, and that data exists only where someone filled it in. On 2027-01-01 an upload whose own description said "Needs SMAPI 4.4.0 or later" declared nothing. So an empty result comes with a note that it is not proof of needing nothing, and `show` is still the place to read a mod's requirements. A tool that is not hosted on Nexus cannot be declared there at all.
- `download-link` keeps a list of the hosts a link may point at, because Nexus publishes none: `cf-files.nexusmods.com` and any host under `nexus-cdn.com`, over https. That list is made from what the API returned on 2027-01-01. If Nexus moves its downloads to another host, the command will fail and name the host, and the list has to be updated in the code.
- `download-link` looks the upload up before it asks for links, so a file ID that does not exist never records a download.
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
- The tool keeps itself well under the API's rate limit. The documented limits are 20,000 requests in 24 hours, then 500 an hour, and responses to requests without a key do not say how much is left. So the tool counts its own requests in a small file, `.nexus-lookup/throttle.json` in your user profile folder, which every running copy shares. Requests start at least one second apart: commands started together take turns, and `show`, `deps`, `download-link` and `find-file`, which send two or three requests, take a second or two longer. After 300 requests in an hour, or when a request would have to wait more than ten seconds for its turn, the command stops with exit code 4 and says when to try again. When the hourly count is used up, that is the moment a whole command fits again (three requests), not just one request. There are no options to change these numbers.
- On HTTP 429 the tool reports the API's `Retry-After` value and stops. It never retries on its own, and until that wait is over every later command stops with exit code 4 without sending anything. When the API gives no `Retry-After`, the wait lasts until the next full hour GMT, which is when the documented hourly quota starts again, and the error says so. A wait of more than 24 hours is cut to 24 hours, so a wrong header or a wrong clock cannot stop the tool for days.
- A refusal can come partway through `show`, `find-file`, `deps` or `download-link`, after an earlier request of the same command was answered. The command then fails as a whole and prints no partial result.
- If the throttle file cannot be opened or written, the command fails with exit code 1 and sends nothing. Deleting the file resets the count and any wait in progress.
- Only `api.nexusmods.com` is called, and redirects are not followed. The tool never reads nexusmods.com pages, never downloads a file and performs no write operations. The one side effect is the download Nexus records when `download-link` is run.

## Use with Claude Code

`skills/nexus-lookup/SKILL.md` teaches Claude Code when and how to use the CLI. To make it available in every project, copy it into your personal skills directory. Run the same command again to update it.

```powershell
New-Item -ItemType Directory -Force "$env:USERPROFILE\.claude\skills\nexus-lookup" | Out-Null; Copy-Item -Force skills\nexus-lookup\SKILL.md "$env:USERPROFILE\.claude\skills\nexus-lookup\"
```

To let Claude Code run the tool without asking each time, add these rules to `permissions` in `%USERPROFILE%\.claude\settings.json`. The `allow` rules name each command that has no side effect, once per shell: Claude Code on Windows has separate Bash and PowerShell tools, and a rule for one does not cover the other. The `ask` rules keep a prompt for `download-link`, which records a download on a mod and prints links signed for your account.

```json
{
  "permissions": {
    "allow": [
      "Bash(nexus-lookup games *)",
      "Bash(nexus-lookup search *)",
      "Bash(nexus-lookup show *)",
      "Bash(nexus-lookup find-file *)",
      "Bash(nexus-lookup file-details *)",
      "Bash(nexus-lookup deps *)",
      "PowerShell(nexus-lookup games *)",
      "PowerShell(nexus-lookup search *)",
      "PowerShell(nexus-lookup show *)",
      "PowerShell(nexus-lookup find-file *)",
      "PowerShell(nexus-lookup file-details *)",
      "PowerShell(nexus-lookup deps *)"
    ],
    "ask": [
      "Bash(nexus-lookup *download-link*)",
      "PowerShell(nexus-lookup *download-link*)"
    ]
  }
}
```

Both halves matter. Leaving `download-link` out of `allow` means no rule lets it through, but whether Claude Code then asks depends on your permission mode and on approvals you saved earlier. An `ask` rule is checked before every `allow` rule, so it asks in those cases too. Its first `*` is there because `nexus-lookup --json download-link ...` is also a valid way to write the command; the price is a prompt for any other command that has "download-link" in it, such as a search for that phrase. Do not use a blanket `nexus-lookup *` allow rule, and replace it with the list above if you set one up earlier. Two limits: the rules match a command that starts with `nexus-lookup`, not one run by its full path or as `nexus-lookup.exe`, and Claude Code's documentation does not say whether `ask` rules still apply in its bypass-permissions mode.

The skill lets Claude download a file from one of those links, and only in this order: you asked for that file; Claude found it in the mod's file list and read its details with `file-details`, which records nothing; it told you which mod and file it is, how big it is and where it would come from and go to; and you said yes to that one download. Only then does it run `download-link`, and it asks again if that shows anything you were not told, such as a security scan status that is not `cleared`. It checks that the link is https on `cf-files.nexusmods.com` or a host under `nexus-cdn.com`, downloads without following redirects into a file named after the file ID, never after the mod author's file name, and compares the size of what arrived with the size Nexus reports. That size check catches a download that was cut off or replaced by something of another size; it does not prove that the contents are unaltered or safe. The download itself is a `curl.exe` command, which the rules above do not allow, so Claude Code asks for it as well unless you have allowed `curl` yourself.

## How the code is organized

- `src/NexusLookup.Core` holds everything that is not specific to a command line: the two API clients (GraphQL v2, and REST v3, which is the only one that sends the API key), filter building, text cleanup, the list of allowed download hosts, typed request and result models, and error types.
- `src/NexusLookup.Cli` parses arguments, calls Core and prints the result. It contains no search logic. It also holds the request gate (`RequestGate.cs`), which every request passes through on its way out.
- `tests/NexusLookup.Cli.Tests` runs whole command lines against a fake network and checks what is printed and which exit code comes back.
- `tests/NexusLookup.Core.Tests` tests Core with a fake `HttpMessageHandler`. A few live smoke tests call the real API and only run when you opt in. The one for `deps` also needs `NEXUSMODS_API_KEY`; there is none for `download-link`, because every call to it records a download:

```powershell
$env:NEXUS_LOOKUP_LIVE = "1"; dotnet test --filter "FullyQualifiedName~LiveTests"; Remove-Item Env:NEXUS_LOOKUP_LIVE
```

### How an MCP server would plug in

Core was written so that another host can use it unchanged. A future `NexusLookup.Mcp` project would reference `NexusLookup.Core` and do what the CLI's `Program.cs` does:

1. Create one `HttpClient` with automatic redirects turned off and a `NexusClientOptions` with the application version and, if the host has one, the API key, and build `new NexusCatalog(new NexusGraphQlClient(http, options), new NexusRestClient(http, options))`.
2. Expose each `NexusCatalog` method as one tool: `SearchAsync`, `GetModAsync`, `FindFileAsync`, `FindGamesAsync`, `GetFileDetailsAsync`, `GetFileDependenciesAsync` and `GetDownloadLinkAsync`. Each takes a typed request and a `CancellationToken` and returns a typed result that serializes straight to JSON.
3. Catch `NexusException` and map its subtypes (`InvalidInputException`, `NotFoundException`, `RateLimitedException`, `ApiKeyException`, `ApiException`) to MCP tool errors.

Validation and limits live in Core, so the MCP server would enforce the same rules as the CLI without repeating them. The request gate is the exception: it is part of the CLI project today, and an MCP server would have to put the same gate, with the same state file, into its `HttpClient` so that both hosts share one budget. Core never reads the console, arguments, environment variables or exit codes.

## License

[MIT](LICENSE)
