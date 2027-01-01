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
    public void An_image_tag_that_is_never_closed_does_not_swallow_the_text_after_it()
    {
        var text = TextCleaner.ToPlainText("[img]a.png then [b]kept[/b] text [img]b.png[/img] end");

        Assert.Equal("a.png then kept text  end", text);
    }

    [Fact]
    public void Videos_rules_and_html_images_have_a_text_form_or_none()
    {
        Assert.Equal("https://www.youtube.com/watch?v=abc123", TextCleaner.ToPlainText("[youtube]abc123[/youtube]"));
        Assert.Equal("above\n----\nbelow", TextCleaner.ToPlainText("above\n[line]\nbelow"));
        Assert.Equal("text", TextCleaner.ToPlainText("<img src='x.png'>text"));
        Assert.Equal("a b", TextCleaner.ToPlainText("a&nbsp;b"));
    }

    [Fact]
    public void Thousands_of_unclosed_tags_are_processed_quickly()
    {
        var hostile = string.Concat(Enumerable.Repeat("[url=x][img]<a href='y'>[youtube]", 5000));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        TextCleaner.ToPlainText(hostile);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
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
    public void Control_characters_written_as_entities_are_removed_too()
    {
        // "&#27;" only becomes an escape character once entities are decoded.
        var text = TextCleaner.ToPlainText("safe&#27;[31m text&#7;");

        Assert.Equal("safe[31m text", text);
    }

    [Fact]
    public void A_label_loses_control_characters_and_line_breaks_but_nothing_else()
    {
        Assert.Equal("Name[31m fake line x", TextCleaner.Label("Name\u001b[31m\r\nfake line\tx"));
        Assert.Equal("one two three", TextCleaner.Label("one\u2028two\u2029three")); // Unicode line separators
        Assert.Equal("<Tag> &amp; [b]bold[/b]", TextCleaner.Label("<Tag> &amp; [b]bold[/b]"));
        Assert.Equal("", TextCleaner.Label(null));
    }

    [Fact]
    public void A_label_keeps_spacing_exactly_so_file_paths_stay_true()
    {
        // Two spaces, a non-breaking space and a leading space are all part of the real path.
        Assert.Equal(" Data/My  Mod/a\u00A0b.xml ", TextCleaner.Label(" Data/My  Mod/a\u00A0b.xml "));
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
