namespace MarkdownReader.Core.Models;

public sealed record SearchMatch(
    string Path,
    int Line,
    int Column,
    string Preview);
