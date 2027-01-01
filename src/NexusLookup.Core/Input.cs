namespace NexusLookup.Core;

/// <summary>Small helpers shared by the request types' validation.</summary>
internal static class Input
{
    /// <summary>
    /// For required text only: trims it and returns null when it is empty or blank, so the
    /// caller can reject it with its own message. Optional values go through
    /// <see cref="Optional"/> instead, which refuses a blank value.
    /// </summary>
    public static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// For optional text: null means "not given" and anything else is trimmed. A value that
    /// is given but blank is an error. Treating it as "not given" would quietly widen the
    /// search, for example when a script passes an empty variable.
    /// </summary>
    public static string? Optional(string? value, string name)
    {
        if (value is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidInputException($"{name} was given but is empty. Leave it out or give it a value.");
        }

        return value.Trim();
    }

    /// <summary>Game domains are lowercase on Nexus ("kingdomcomedeliverance2").</summary>
    public static string? GameDomain(string? value) => Optional(value, "game")?.ToLowerInvariant();

    /// <summary>
    /// A required game domain that becomes part of a REST URL path. Only the characters seen
    /// in domain names are accepted, so a value can never reach a different path.
    /// </summary>
    public static string GameDomainInPath(string? value)
    {
        var game = GameDomain(value)
            ?? throw new InvalidInputException("A game is required, for example kingdomcomedeliverance2.");

        if (!game.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            throw new InvalidInputException("A game domain name has only letters, digits, '-' and '_'. Find the right one with the games command.");
        }

        return game;
    }

    /// <summary>
    /// The API adds wildcards to these values itself and would search for a typed '*' as
    /// literal text, which finds nothing. Checked live: games "skyrim*" gave 0, "skyrim" gave 4.
    /// </summary>
    public static void NoWildcard(string? value, string name)
    {
        if (value is not null && value.Contains('*'))
        {
            // "Remove it" alone would be wrong advice for "kingdom*deliverance": the value is
            // matched as one piece of text, and "kingdomdeliverance" is in no name.
            throw new InvalidInputException($"'*' is not a wildcard in {name}. Partial matching is already built in: give one part of the text, without the '*'.");
        }
    }

    public static void Range(int value, int min, int max, string name)
    {
        if (value < min || value > max)
        {
            throw new InvalidInputException($"{name} must be between {min} and {max}, but was {value}.");
        }
    }

    public static void NotNegative(int? value, string name)
    {
        if (value < 0)
        {
            throw new InvalidInputException($"{name} cannot be negative, but was {value}.");
        }
    }
}
