using HomeCommandAgent.Shared;

namespace Shared.Tests;

public sealed class CommandParserTests
{
    [Fact]
    public void Parse_keeps_quoted_paths_and_options()
    {
        var parsed = CommandParser.Parse("download-url https://example.com/a.zip --to \"C:\\Users\\Angelo\\Downloads\\a.zip\" --overwrite");

        Assert.Equal("download-url", parsed.Name);
        Assert.Equal("https://example.com/a.zip", parsed.Arguments[0]);
        Assert.Equal("C:\\Users\\Angelo\\Downloads\\a.zip", parsed.Options["to"]);
        Assert.True(parsed.Options.ContainsKey("overwrite"));
    }

    [Fact]
    public void Parse_supports_equals_options()
    {
        var parsed = CommandParser.Parse("read logs/latest.log --tail=4096");

        Assert.Equal("4096", parsed.Options["tail"]);
    }

    [Fact]
    public void Parse_supports_escaped_quotes_inside_quotes()
    {
        var parsed = CommandParser.Parse("clipboard-set \"hello \\\"quoted\\\" text\"");

        Assert.Equal("hello \"quoted\" text", parsed.Arguments[0]);
    }

    [Fact]
    public void Parse_rejects_unterminated_quote()
    {
        Assert.Throws<ArgumentException>(() => CommandParser.Parse("ls \"C:\\Users"));
    }
}
