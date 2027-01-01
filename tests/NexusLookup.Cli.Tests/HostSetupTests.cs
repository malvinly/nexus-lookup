namespace NexusLookup.Cli.Tests;

/// <summary>
/// The two things Program.cs sets up that protect the API key. They do not touch the
/// console, so they are a class of their own.
/// </summary>
public class HostSetupTests
{
    [Fact]
    public void The_network_does_not_follow_redirects()
    {
        // A followed redirect would carry the API key to whatever host the redirect names.
        using var network = App.CreateNetwork();

        Assert.False(network.AllowAutoRedirect);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \t ")]
    public void A_key_variable_that_is_missing_or_blank_means_no_key(string? value)
    {
        Assert.Null(App.CreateOptions("1.2.3", value).ApiKey);
    }

    [Fact]
    public void Spaces_and_line_breaks_copied_along_with_the_key_are_dropped()
    {
        var options = App.CreateOptions("1.2.3", "  the-key\r\n");

        Assert.Equal("the-key", options.ApiKey);
        Assert.Equal("1.2.3", options.ApplicationVersion);
    }
}
