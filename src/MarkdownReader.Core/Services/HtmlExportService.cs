using System.Net;
using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using MarkdownReader.Core.Models;

namespace MarkdownReader.Core.Services;

public sealed class HtmlExportService
{
    private static readonly HttpClient HttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(8)
    };

    public async Task<HtmlExportResult> ExportAsync(
        string htmlFragment,
        string documentPath,
        string outputPath,
        HtmlExportOptions options,
        CancellationToken cancellationToken = default)
    {
        var documentDirectory = Path.GetDirectoryName(Path.GetFullPath(documentPath))
            ?? throw new InvalidOperationException("The document does not have a parent directory.");
        var outputDirectory = Path.GetDirectoryName(Path.GetFullPath(outputPath))
            ?? throw new InvalidOperationException("The export destination is invalid.");
        Directory.CreateDirectory(outputDirectory);

        var parser = new HtmlParser();
        var htmlDocument = await parser.ParseDocumentAsync(
            $"<!doctype html><html><body>{htmlFragment}</body></html>",
            cancellationToken);
        var body = htmlDocument.Body
            ?? throw new InvalidOperationException("The exported HTML body could not be created.");
        string? assetDirectory = null;

        if (options.Mode == HtmlExportMode.WithAssets)
        {
            assetDirectory = Path.Combine(
                outputDirectory,
                $"{Path.GetFileNameWithoutExtension(outputPath)}.assets");
        }

        var imageIndex = 0;
        foreach (var image in body.QuerySelectorAll("img, source"))
        {
            var source = image.GetAttribute("src") ?? image.GetAttribute("srcset");
            if (string.IsNullOrWhiteSpace(source)
                || source.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                || source.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || source.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var localPath = ResolveLocalPath(documentDirectory, source);
            if (localPath is null || !File.Exists(localPath))
            {
                continue;
            }

            if (options.Mode == HtmlExportMode.SelfContained)
            {
                var bytes = await File.ReadAllBytesAsync(localPath, cancellationToken);
                image.SetAttribute("src", $"data:{GetMimeType(localPath)};base64,{Convert.ToBase64String(bytes)}");
                image.RemoveAttribute("srcset");
                continue;
            }

            Directory.CreateDirectory(assetDirectory!);
            var fileName = $"{imageIndex++:D3}-{Path.GetFileName(localPath)}";
            var destination = Path.Combine(assetDirectory!, fileName);
            File.Copy(localPath, destination, true);
            image.SetAttribute("src", $"{Path.GetFileName(assetDirectory)}/{fileName}");
            image.RemoveAttribute("srcset");
        }

        await EmbedRemoteImagesAsync(body, options.Mode, cancellationToken);

        var title = WebUtility.HtmlEncode(
            string.IsNullOrWhiteSpace(options.DocumentTitle)
                ? Path.GetFileNameWithoutExtension(outputPath)
                : options.DocumentTitle);
        var html = BuildHtmlDocument(title, body.InnerHtml, options);
        await File.WriteAllTextAsync(outputPath, html, new UTF8Encoding(false), cancellationToken);
        return new HtmlExportResult(Path.GetFullPath(outputPath), assetDirectory);
    }

    public static string BuildStandaloneHtml(string title, string htmlFragment, HtmlExportOptions options)
    {
        return BuildHtmlDocument(WebUtility.HtmlEncode(title), htmlFragment, options);
    }

    private static async Task EmbedRemoteImagesAsync(
        IElement body,
        HtmlExportMode mode,
        CancellationToken cancellationToken)
    {
        if (mode != HtmlExportMode.SelfContained)
        {
            return;
        }

        foreach (var image in body.QuerySelectorAll("img"))
        {
            var source = image.GetAttribute("src");
            if (string.IsNullOrWhiteSpace(source)
                || !Uri.TryCreate(source, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                continue;
            }

            try
            {
                var bytes = await HttpClient.GetByteArrayAsync(uri, cancellationToken);
                var contentType = GetMimeType(uri.AbsolutePath);
                image.SetAttribute("src", $"data:{contentType};base64,{Convert.ToBase64String(bytes)}");
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                // Keep the remote URL when an image cannot be downloaded.
            }
        }
    }

    private static string BuildHtmlDocument(string title, string body, HtmlExportOptions options)
    {
        var script = options.HighlightScript;
        var scriptTag = string.IsNullOrWhiteSpace(script) ? string.Empty : $"<script>{script}</script>";

        return $$"""
            <!doctype html>
            <html lang="zh-CN" data-color-mode="light">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <title>{{title}}</title>
              <style>{{options.Css}}</style>
              <style>{{options.HighlightCss}}</style>
              <style>
                body { margin: 0; background: #ffffff; }
                .markdown-body { box-sizing: border-box; min-width: 200px; max-width: 980px; margin: 0 auto; padding: 45px; }
                @media (max-width: 767px) { .markdown-body { padding: 24px; } }
                @media print {
                  body { background: #fff; }
                  .markdown-body { max-width: none; padding: 0; }
                  pre, blockquote, table, img { break-inside: avoid; }
                  h1, h2, h3 { break-after: avoid; }
                }
              </style>
            </head>
            <body>
              <main class="markdown-body">{{body}}</main>
              {{scriptTag}}
            </body>
            </html>
            """;
    }

    private static string? ResolveLocalPath(string documentDirectory, string source)
    {
        if (source.StartsWith("#", StringComparison.Ordinal))
        {
            return null;
        }

        var cleanSource = Uri.UnescapeDataString(source.Split('#', 2)[0].Split('?', 2)[0]);
        if (Path.IsPathRooted(cleanSource))
        {
            return Path.GetFullPath(cleanSource);
        }

        return Path.GetFullPath(Path.Combine(documentDirectory, cleanSource.Replace('/', Path.DirectorySeparatorChar)));
    }

    public static string GetMimeType(string path)
    {
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".svg" => "image/svg+xml",
            ".avif" => "image/avif",
            ".bmp" => "image/bmp",
            _ => "application/octet-stream"
        };
    }
}
