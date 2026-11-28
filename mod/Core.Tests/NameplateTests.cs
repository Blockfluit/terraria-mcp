using LlmPlayer.Core.Control;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class NameplateTests
{
    private static float Height(float scale) => 20f * scale;

    [Theory]
    [InlineData("Claude Opus 5.5", "Claude Opus 5.5")]
    [InlineData("  Claude \n\t Opus  ", "Claude Opus")]
    [InlineData("a\u0000b", "a b")]
    [InlineData("   ", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Sanitize_TrimsCollapsesAndDropsControlChars(string? input, string? expected) =>
        Assert.Equal(expected, Nameplate.Sanitize(input));

    [Fact]
    public void Sanitize_CutsToFortyChars_WithoutTrailingSpace()
    {
        var s = Nameplate.Sanitize(new string('x', 39) + " yyyyyy");
        Assert.Equal(new string('x', 39), s);
        Assert.Equal(40, Nameplate.Sanitize(new string('z', 100))!.Length);
    }

    [Fact]
    public void Sanitize_NeverSplitsASurrogatePair()
    {
        var s = Nameplate.Sanitize(new string('x', 39) + "😀", 40);
        Assert.Equal(new string('x', 39), s);
    }

    [Fact]
    public void ShortTask_CutsLongLabels()
    {
        Assert.Equal("move_to (12, 34)", Nameplate.ShortTask("move_to (12, 34)"));
        var t = Nameplate.ShortTask("explore_caves radius 80 stop on life crystal");
        Assert.Equal(Nameplate.MaxTaskLength, t!.Length);
        Assert.EndsWith("…", t);
        Assert.Null(Nameplate.ShortTask(" "));
    }

    [Fact]
    public void Layout_DefaultTextAndNoTask_OneLineAboveHead()
    {
        var lines = Nameplate.Layout(null, "AI", null, Height);
        var l = Assert.Single(lines);
        Assert.Equal("AI", l.Text);
        Assert.Equal(Nameplate.TitleScale, l.Scale);
        Assert.Equal(-Nameplate.HeadGap, l.BottomY);
    }

    [Fact]
    public void Layout_TitleAboveTaskLine()
    {
        var lines = Nameplate.Layout(new NameplateLabel("Claude Opus 5.5"), "AI", "mine (10, 20)", Height);
        Assert.Equal(2, lines.Count);
        Assert.Equal("Claude Opus 5.5", lines[0].Text);
        Assert.Equal("mine (10, 20)", lines[1].Text);
        Assert.Equal(Nameplate.SubtitleScale, lines[1].Scale);
        Assert.Equal(-Nameplate.HeadGap, lines[1].BottomY);
        Assert.Equal(-Nameplate.HeadGap - Height(Nameplate.SubtitleScale) - Nameplate.LineGap, lines[0].BottomY);
    }

    [Fact]
    public void Layout_SubtitleWinsOverTask()
    {
        var lines = Nameplate.Layout(new NameplateLabel("Claude Opus 5.5", "AI"), "AI", "attack boss", Height);
        Assert.Equal(new[] { "Claude Opus 5.5", "AI" }, lines.Select(l => l.Text));
    }

    [Fact]
    public void Layout_BlankDefaultFallsBackToAI() =>
        Assert.Equal("AI", Nameplate.Layout(null, " ", null, Height)[0].Text);

    [Fact]
    public void FromParams_RequiresText_SanitizesBoth()
    {
        Assert.Null(Nameplate.FromParams("  ", "x", out var err));
        Assert.Equal("text is empty", err);
        Assert.Equal(new NameplateLabel("Claude Opus 5.5", null), Nameplate.FromParams(" Claude Opus 5.5 ", "", out err));
        Assert.Equal("", err);
        Assert.Equal(new NameplateLabel("A", "B C"), Nameplate.FromParams("A", "B\nC", out _));
    }

    [Fact]
    public void Json_RoundTrips_AndRejectsGarbage()
    {
        var l = new NameplateLabel("Claude Opus 5.5", "AI");
        Assert.Equal(l, Nameplate.Parse(Nameplate.Serialize(l)));
        var noSub = new NameplateLabel("X");
        Assert.Equal(noSub, Nameplate.Parse(Nameplate.Serialize(noSub)));
        Assert.Null(Nameplate.Parse("not json"));
        Assert.Null(Nameplate.Parse("[1]"));
        Assert.Null(Nameplate.Parse("{\"text\":\" \"}"));
        Assert.Null(Nameplate.Parse("{\"text\":5}"));
    }
}
