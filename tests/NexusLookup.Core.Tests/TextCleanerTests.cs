namespace NexusLookup.Core.Tests;

public class TextCleanerTests
{
    [Fact]
    public void Newline_plus_br_is_one_line_break()
    {
        var text = TextCleaner.ToPlainText("first\n<br />second\n<br />\n<br />third");

        Assert.Equal("first\nsecond\n\nthird", text);
    }

    [Fact]
    public void Formatting_tags_are_removed_and_their_content_kept()
    {
        var text = TextCleaner.ToPlainText("[size=3][b][color=yellow]Compatible[/color][/b] with [i]v1.4[/i][/size]");

        Assert.Equal("Compatible with v1.4", text);
    }

    [Fact]
    public void Lists_become_dashed_lines()
    {
        var text = TextCleaner.ToPlainText("[list]\n<br />[*][b]Main:[/b] smooth\n<br />[*]Lite: easier\n<br />[/list]");

        Assert.Equal("- Main: smooth\n- Lite: easier", text);
    }

    [Fact]
    public void Links_keep_their_text_and_target()
    {
        var text = TextCleaner.ToPlainText(
            "See [url=https://www.nexusmods.com/skyrim/mods/1]this mod[/url], " +
            "[url]https://example.com[/url] and <a href=\"https://example.org\">that</a>.");

        Assert.Equal(
            "See this mod (https://www.nexusmods.com/skyrim/mods/1), https://example.com and that (https://example.org).",
            text);
    }

    [Fact]
    public void Images_are_dropped_and_a_linked_image_leaves_the_link()
    {
        var text = TextCleaner.ToPlainText("A[img]https://example.com/a.png[/img]B [url=https://example.com][img]x.png[/img][/url]");

        Assert.Equal("AB https://example.com", text);
    }

    [Fact]
    public void Html_tags_are_removed_and_entities_decoded()
    {
        var text = TextCleaner.ToPlainText("<p>Game&#92;Mods &amp; <strong>more</strong></p>");

        Assert.Equal(@"Game\Mods & more", text);
    }

    [Fact]
    public void Encoded_angle_brackets_stay_as_text()
    {
        var text = TextCleaner.ToPlainText("Edit the &lt;Mods&gt; folder");

        Assert.Equal("Edit the <Mods> folder", text);
    }

    [Fact]
    public void Ordinary_bracketed_text_is_kept()
    {
        var text = TextCleaner.ToPlainText("[WIP] Works with [1.4]");

        Assert.Equal("[WIP] Works with [1.4]", text);
    }

    [Fact]
    public void Control_characters_are_removed()
    {
        var text = TextCleaner.ToPlainText("safe\u001b[31m text\u0007");

        Assert.Equal("safe[31m text", text);
    }

    [Fact]
    public void Runs_of_blank_lines_collapse_to_one()
    {
        var text = TextCleaner.ToPlainText("a\n\n\n\n\nb   \nc");

        Assert.Equal("a\n\nb\nc", text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Nothing_in_nothing_out(string? raw)
    {
        Assert.Equal("", TextCleaner.ToPlainText(raw));
    }

    [Fact]
    public void Single_line_squeezes_all_whitespace()
    {
        Assert.Equal("one two three", TextCleaner.ToSingleLine("one\n<br />two\n\n  three"));
    }

    [Fact]
    public void Truncate_cuts_long_text_and_reports_it()
    {
        Assert.Equal(("hello", true), TextCleaner.Truncate("hello world", 6));
        Assert.Equal(("hello", false), TextCleaner.Truncate("hello", 5));
    }

    [Fact]
    public void Truncate_does_not_split_a_surrogate_pair()
    {
        var (text, truncated) = TextCleaner.Truncate("ab\U0001F600cd", 3);

        Assert.Equal("ab", text);
        Assert.True(truncated);
    }
}
