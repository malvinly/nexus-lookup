namespace NexusLookup.Core;

/// <summary>Small helpers shared by the request types' validation.</summary>
internal static class Input
{
    /// <summary>Trims text, and treats empty or whitespace-only text as "not given".</summary>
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
