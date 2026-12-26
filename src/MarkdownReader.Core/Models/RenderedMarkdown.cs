namespace MarkdownReader.Core.Models;

public sealed record RenderedMarkdown(
    string Html,
    string PlainText,
    string Title,
    IReadOnlyList<MarkdownHeading> Outline);
