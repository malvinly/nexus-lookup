namespace NexusLookup.Core;

/// <summary>Asks for games whose name contains some text, to find a game's domain name and ID.</summary>
public sealed record GamesRequest
{
    public const int MaxLimit = 80;
    public const int MinNameLength = 2;

    /// <summary>Part of the game's name, for example "kingdom come". Case is ignored.</summary>
    public required string Name { get; init; }

    public int Limit { get; init; } = 10;

    internal GamesRequest Validated()
    {
        var name = Input.Clean(Name)
            ?? throw new InvalidInputException("A game name to look for is required.");

        if (name.Length < MinNameLength)
        {
            throw new InvalidInputException($"The game name must be at least {MinNameLength} characters long.");
        }

        Input.NoWildcard(name, "the game name");
        Input.Range(Limit, 1, MaxLimit, "limit");

        return this with { Name = name };
    }
}

/// <param name="Caveats">Plain sentences a reader needs in order not to over-read this result.</param>
public sealed record GamesResult(int TotalCount, IReadOnlyList<GameInfo> Games, IReadOnlyList<string> Caveats);

/// <param name="DomainName">The name used in URLs and by the other commands' game option.</param>
public sealed record GameInfo(int Id, string Name, string DomainName, int? ModCount);
