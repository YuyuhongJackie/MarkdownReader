namespace MarkdownReader.Core.Models;

public enum HtmlExportMode
{
    SelfContained,
    WithAssets
}

public sealed record HtmlExportOptions(
    string Css,
    string HighlightCss,
    string HighlightScript,
    HtmlExportMode Mode,
    string? DocumentTitle = null);

public sealed record HtmlExportResult(string HtmlPath, string? AssetDirectory);
