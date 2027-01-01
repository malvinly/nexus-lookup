namespace NexusLookup.Core;

/// <summary>Small helpers shared by the request types' validation.</summary>
internal static class Input
{
    /// <summary>Trims text, and treats empty or whitespace-only text as "not given".</summary>
    public static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Game domains are lowercase on Nexus ("kingdomcomedeliverance2").</summary>
    public static string? GameDomain(string? value) => Clean(value)?.ToLowerInvariant();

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
