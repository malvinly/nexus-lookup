namespace NexusLookup.Core.Tests;

/// <summary>
/// REST v3 response bodies for the tests of deps and download-link, in the shape the live
/// API returned on 2027-01-01. The CLI tests link to this file, as they do to FakeHandler.
/// </summary>
internal static class RestFixtures
{
    /// <summary>One upload as v3 writes it, without the "data" wrapper.</summary>
    public static string UploadJson(
        int fileId, string name, string version, string category = "main", string scan = "cleared") =>
        """
        {"id":"ID","file":{"id":"2295883","name":"File group"},"position":"128.0","game_scoped_id":"FILE",
         "name":"NAME","version":"VERSION","category":"CATEGORY","uploaded_at":"2026-03-15T02:46:10Z",
         "manifest_url":"https://mod-file-manifests.nexusmods.com/de/1d/bd/example","is_primary":true,
         "supports_mod_managers":true,"security_scan_status":"SCAN","size_in_bytes":389967}
        """
            .Replace("ID", ((1303L << 32) | (uint)fileId).ToString())
            .Replace("FILE", fileId.ToString())
            .Replace("NAME", name)
            .Replace("VERSION", version)
            .Replace("CATEGORY", category)
            .Replace("SCAN", scan);

    /// <summary>The answer to looking up file 160463 of Stardew Valley.</summary>
    public static string Upload(string category = "main", string scan = "cleared", string name = "Content Patcher 2.9.1") =>
        "{\"data\":" + UploadJson(160463, name, "2.9.1", category, scan) + "}";

    public const string NoDependencies = """{"dependency_definitions":[],"dlc_dependency_definitions":[]}""";

    private static string Mod(int modId, string name, string more = "") =>
        """{"id":"1","game_scoped_id":"MOD","name":"NAME","game":{"id":"1303","name":"Stardew Valley","domain_name":"stardewvalley"}MORE}"""
            .Replace("MOD", modId.ToString())
            .Replace("NAME", name)
            .Replace("MORE", more);

    /// <summary>
    /// Two dependencies and one DLC requirement. The first is one mod with no upper bound. The
    /// second can be met by either of two mods: a hidden adult one within a range, and one
    /// whose range is a single upload and whose mod comes without status or adult flag.
    /// </summary>
    public static string Dependencies()
    {
        var smapi = Mod(2400, "SMAPI - Stardew Modding API", ",\"thumbnail_url\":null,\"status\":\"published\",\"adult_content\":false");
        var libraryA = Mod(500, "Library A", ",\"status\":\"hidden\",\"adult_content\":true");
        var libraryB = Mod(501, "Library B");

        return $$"""
            {"dependency_definitions":[
               {"id":"1025","ranges":[
                 {"id":"893",
                  "target_mod_file":{"id":"2445637","name":"SMAPI","mod":{{smapi}}},
                  "min_version":{{UploadJson(153074, "SMAPI 4.4.0", "4.4.0", "old_version")}},
                  "max_version":null}]},
               {"id":"1026","ranges":[
                 {"id":"894",
                  "target_mod_file":{"id":"77","name":"Lib A","mod":{{libraryA}}},
                  "min_version":{{UploadJson(9001, "Lib A 1.0", "1.0")}},
                  "max_version":{{UploadJson(9005, "Lib A 1.4", "1.4")}}},
                 {"id":"895",
                  "target_mod_file":{"id":"78","name":"Lib B","mod":{{libraryB}}},
                  "min_version":{{UploadJson(9100, "Lib B 2.0", "2.0")}},
                  "max_version":{{UploadJson(9100, "Lib B 2.0", "2.0")}}}]}],
             "dlc_dependency_definitions":[
               {"id":"5","dlc_targets":[{"id":"1","dlc_id":"10","name":"Expansion One"},{"id":"2","dlc_id":"11","name":"Expansion Two"}]}]}
            """;
    }

    /// <summary>The query string of a signed link. The values are made up.</summary>
    public const string Signature = "?expires=1798853334&md5=abcDEF-123_xyz&user_id=1";

    public const string FileOnCdn = "https://cf-files.nexusmods.com/cdn/1303/1915/Content Patcher 2.9.1-1915-2-9-1-1773542770.zip" + Signature;
    public const string FileOnPremium = "https://amsterdam-premium.nexus-cdn.com/1303/1915/Content Patcher 2.9.1-1915-2-9-1-1773542770.zip" + Signature;

    /// <summary>A download-link answer with the given (location name, URL) pairs.</summary>
    public static string Links(params (string Name, string Url)[] links)
    {
        var items = links.Select(l => "{\"name\":\"" + l.Name + "\",\"short_name\":\"x\",\"url\":\"" + l.Url + "\"}");

        return "{\"data\":{\"links\":[" + string.Join(",", items) + "],\"expires_at\":\"2027-01-02T01:28:54Z\"}}";
    }

    public static string TwoLinks() =>
        Links(("Nexus Global Content Delivery Network", FileOnCdn), ("Amsterdam (Premium)", FileOnPremium));
}
