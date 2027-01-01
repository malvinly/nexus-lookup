namespace NexusLookup.Core.Tests;

public class DateInputTests
{
    [Fact]
    public void A_date_is_read_as_midnight_utc()
    {
        var parsed = DateInput.Parse("2026-01-01");

        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), parsed);
    }

    [Fact]
    public void A_date_converts_to_unix_seconds_as_a_string()
    {
        // 1767225600 is the value verified against the live API for 2026-01-01.
        Assert.Equal("1767225600", DateInput.ToUnixSeconds(DateInput.Parse("2026-01-01")));
    }

    [Fact]
    public void The_conversion_uses_the_instant_not_the_local_clock_time()
    {
        var oneAmInParis = new DateTimeOffset(2026, 1, 1, 1, 0, 0, TimeSpan.FromHours(1));

        Assert.Equal("1767225600", DateInput.ToUnixSeconds(oneAmInParis));
    }

    [Theory]
    [InlineData("")]
    [InlineData("yesterday")]
    [InlineData("01/02/2026")]
    [InlineData("2026-13-01")]
    [InlineData("2026-1-1")]
    public void Anything_else_is_invalid_input(string text)
    {
        var ex = Assert.Throws<InvalidInputException>(() => DateInput.Parse(text));

        Assert.Contains("yyyy-MM-dd", ex.Message);
    }
}
