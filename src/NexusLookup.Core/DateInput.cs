using System.Globalization;

namespace NexusLookup.Core;

/// <summary>Date handling shared by every host, so "2026-06-01" means the same thing everywhere.</summary>
public static class DateInput
{
    /// <summary>
    /// Parses a date written as yyyy-MM-dd and returns midnight UTC on that day.
    /// Throws <see cref="InvalidInputException"/> for anything else.
    /// </summary>
    public static DateTimeOffset Parse(string text)
    {
        if (DateOnly.TryParseExact(
                text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        }

        throw new InvalidInputException($"'{text}' is not a date. Use the form yyyy-MM-dd, for example 2026-06-01.");
    }

    /// <summary>The API's date filters take Unix seconds as a string, not a number.</summary>
    internal static string ToUnixSeconds(DateTimeOffset value) =>
        value.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
}
