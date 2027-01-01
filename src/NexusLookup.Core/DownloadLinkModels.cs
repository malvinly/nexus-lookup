namespace NexusLookup.Core;

/// <summary>Asks for download links for one upload. Nexus records a download each time.</summary>
public sealed record DownloadLinkRequest
{
    /// <summary>The game's domain name, for example "stardewvalley".</summary>
    public required string GameDomain { get; init; }

    /// <summary>The upload's file ID, as "show" and "find-file" print it.</summary>
    public required int FileId { get; init; }

    internal DownloadLinkRequest Validated()
    {
        var game = Input.GameDomainInPath(GameDomain);
        Input.Range(FileId, 1, int.MaxValue, "file id");

        return this with { GameDomain = game };
    }
}

/// <param name="Links">
/// Only links on a host <see cref="DownloadHosts"/> allows. Never empty: a response with no
/// such link is an error.
/// </param>
/// <param name="ExpiresAt">When the links stop working.</param>
/// <param name="Caveats">Warnings a reader must not miss, as plain sentences.</param>
public sealed record DownloadLinkResult(
    UploadInfo Upload,
    IReadOnlyList<DownloadLink> Links,
    DateTimeOffset ExpiresAt,
    IReadOnlyList<string> Caveats);

/// <param name="Location">The download location's name, for example "Nexus CDN".</param>
/// <param name="Host">The host the link points at, so a caller can show it without parsing the URL.</param>
/// <param name="Url">
/// The signed link, tied to the user's account. It is written in escaped form, so it can be
/// passed to a download program as it is.
/// </param>
public sealed record DownloadLink(string Location, string Host, string Url);

/// <summary>
/// The hosts a download link may point at. Nexus publishes no list of its download hosts,
/// so this one is made from what the API returned on 2027-01-01: "cf-files.nexusmods.com"
/// and six hosts under "nexus-cdn.com", whose names have changed over the years. A link
/// anywhere else is left out of the result, so nothing downstream is handed it.
///
/// The same two names are written out in the download-link caveat, the command's help text,
/// the README and the skill: change them together.
/// </summary>
public static class DownloadHosts
{
    public const string NexusFiles = "cf-files.nexusmods.com";
    public const string CdnDomain = "nexus-cdn.com";

    /// <summary>
    /// True for an https link, on the default port and without a user name, whose host is
    /// <see cref="NexusFiles"/> or lies under <see cref="CdnDomain"/>. The host is tested in
    /// the form it is printed in (<see cref="PlainHost"/>), not as .NET first reads it.
    /// </summary>
    public static bool IsAllowed(Uri link) =>
        link.IsAbsoluteUri
        && link.Scheme == Uri.UriSchemeHttps
        && link.IsDefaultPort
        && link.UserInfo.Length == 0
        && PlainHost(link) is { } host
        && (host.Equals(NexusFiles, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + CdnDomain, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The host name as it may be printed and put into a link: letters, digits, '-' and '.'
    /// only, with an international name in its "xn--" form. Null for a name that has no such
    /// form. .NET accepts more than that as an address: for some names asking for the plain
    /// form throws (a full-width slash), and for others it comes out with a character no host
    /// name has (a full-width apostrophe becomes "'", a no-break space a space). Such a
    /// character would end the quoting of a link on a command line.
    /// </summary>
    internal static string? PlainHost(Uri link)
    {
        string host;
        try
        {
            host = link.IdnHost;
        }
        catch (UriFormatException)
        {
            return null;
        }

        return host.Length > 0 && host.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.') ? host : null;
    }
}
