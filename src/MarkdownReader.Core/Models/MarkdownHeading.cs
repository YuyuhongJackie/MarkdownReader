namespace MarkdownReader.Core.Models;

public sealed record MarkdownHeading(int Level, string Text, string Id, int Line);
