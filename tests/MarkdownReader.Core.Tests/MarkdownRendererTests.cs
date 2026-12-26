using MarkdownReader.Core.Services;

namespace MarkdownReader.Core.Tests;

public sealed class MarkdownRendererTests
{
    [Fact]
    public void Render_SupportsGfmAndRemovesScripts()
    {
        var renderer = new MarkdownRenderer();
        var result = renderer.Render("# Hello\n\n- [x] Done\n\n| A | B |\n|---|---|\n| 1 | 2 |\n\n<script>alert(1)</script>");

        Assert.Contains("<table", result.Html);
        Assert.Contains("checkbox", result.Html);
        Assert.DoesNotContain("<script", result.Html, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Hello", result.Title);
        Assert.Single(result.Outline);
        Assert.Equal(1, result.Outline[0].Line);
    }

    [Fact]
    public void PreparePreviewHtml_RewritesRelativeImages()
    {
        var html = MarkdownRenderer.PreparePreviewHtml(
            "<p><img src=\"assets/picture.png\" alt=\"Picture\"></p>",
            "documents.local");

        Assert.Contains("https://documents.local/assets/picture.png", html);
    }
}
