namespace NexusLookup.Core;

// The shapes of the GraphQL responses, one record per thing we ask for. They mirror the
// API's field names and exist only to be deserialized, then mapped to the public result
// types. A non-nullable property here means "the API must send this": if it does not,
// deserialization fails and the caller gets an ApiException (see NexusGraphQlClient).
//
// Nullability follows the API's own schema (checked by introspection on 2027-01-01):
// a property is nullable here exactly where the schema's field is nullable. The schema
// promises the rest, so a null there really would mean the API changed.

internal sealed record Page<T>(int TotalCount, List<T> Nodes);

internal sealed record GameRef(string DomainName);

// search. "Game" is only asked for when a game was given, hence the default.
internal sealed record SearchData(Page<SearchMod> Mods, GameIdOnly? Game = null);

internal sealed record GameIdOnly(int Id);

internal sealed record SearchMod(
    int ModId,
    string Name,
    string? Author,
    string Summary,
    string Version,
    DateTimeOffset UpdatedAt,
    int Downloads,
    int Endorsements,
    bool? AdultContent,
    GameRef Game);

// game lookup by domain
internal sealed record GameData(GameNode? Game);

internal sealed record GameNode(int Id, string Name, string DomainName);

// games
internal sealed record GamesData(Page<GameListNode> Games);

internal sealed record GameListNode(int Id, string Name, string DomainName, int? ModCount);

// show
internal sealed record ShowData(ModNode Mod, List<FileNode> ModFiles);

internal sealed record ModNode(
    int ModId,
    string Name,
    string Summary,
    string Description,
    string? Author,
    UserRef Uploader,
    string Version,
    string Status,
    string Category,
    bool? AdultContent,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    int Downloads,
    int Endorsements,
    List<TagNode> Tags,
    RequirementsNode ModRequirements);

internal sealed record UserRef(string Name);

internal sealed record TagNode(string Name);

internal sealed record RequirementsNode(
    List<DlcNode> DlcRequirements,
    Page<RequirementNode> NexusRequirements,
    Page<RequirementNode> ModsRequiringThisMod);

internal sealed record DlcNode(ExpansionNode GameExpansion);

internal sealed record ExpansionNode(string Name);

// The API types these two IDs as strings.
internal sealed record RequirementNode(
    string ModId, string GameId, string ModName, string Url, string? Notes, bool ExternalRequirement);

// "Date" is Unix seconds. "SizeInBytes" arrives as a string because it is a BigInt.
internal sealed record FileNode(
    int FileId,
    string Name,
    string Version,
    string Category,
    long Date,
    long? SizeInBytes,
    string Uri,
    string? Description,
    int TotalDownloads);

// find-file
internal sealed record FileContentsData(Page<FileContentNode> ModFileContents);

internal sealed record FileContentNode(int GameId, int ModId, int FileId, string FilePath, long FileSize);

internal sealed record FileLookupData(Page<LegacyMod> LegacyMods, Page<FileCategoryNode> ModFilesByUid);

// "category" is an enum in the schema and is read as its name, for example "OLD_VERSION".
internal sealed record FileCategoryNode(int FileId, string Category, GameIdOnly Game);

internal sealed record LegacyMod(
    int ModId, string Name, string? Author, int Downloads, bool? AdultContent, string Status, GameIdRef Game);

internal sealed record GameIdRef(int Id, string DomainName);
