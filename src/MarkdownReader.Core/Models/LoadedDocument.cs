namespace MarkdownReader.Core.Models;

public sealed record LoadedDocument(
    string Path,
    string Content,
    string EncodingName,
    DocumentLineEnding LineEnding,
    bool HasBom,
    DateTime LastWriteTimeUtc);
