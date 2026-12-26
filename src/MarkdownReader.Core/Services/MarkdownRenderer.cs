using System.Net;
using System.Text;
using AngleSharp.Html.Parser;
using Ganss.Xss;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MarkdownReader.Core.Models;

namespace MarkdownReader.Core.Services;

public sealed class MarkdownRenderer
{
    private readonly MarkdownPipeline _pipeline;
    private readonly HtmlSanitizer _sanitizer;

    public MarkdownRenderer()
    {
        _pipeline = new MarkdownPipelineBuilder()
            .UseAdvancedExtensions()
            .UseAutoIdentifiers()
            .UseEmojiAndSmiley()
            .UseTaskLists()
            .Build();

        _sanitizer = new HtmlSanitizer();
        _sanitizer.AllowedTags.Add("input");
        _sanitizer.AllowedTags.Add("picture");
        _sanitizer.AllowedTags.Add("source");
        _sanitizer.AllowedAttributes.Add("class");
        _sanitizer.AllowedAttributes.Add("id");
        _sanitizer.AllowedAttributes.Add("src");
        _sanitizer.AllowedAttributes.Add("srcset");
        _sanitizer.AllowedAttributes.Add("alt");
        _sanitizer.AllowedAttributes.Add("title");
        _sanitizer.AllowedAttributes.Add("width");
        _sanitizer.AllowedAttributes.Add("height");
        _sanitizer.AllowedAttributes.Add("type");
        _sanitizer.AllowedAttributes.Add("checked");
        _sanitizer.AllowedAttributes.Add("disabled");
        _sanitizer.AllowedAttributes.Add("data-lang");
        _sanitizer.AllowedSchemes.Add("data");
    }

    public RenderedMarkdown Render(string markdown, string fallbackTitle = "Untitled")
    {
        markdown ??= string.Empty;
        var document = Markdown.Parse(markdown, _pipeline);
        var html = _sanitizer.Sanitize(document.ToHtml(_pipeline));
        var headings = ExtractHeadings(document);
        var title = headings.FirstOrDefault()?.Text;

        if (string.IsNullOrWhiteSpace(title))
        {
            title = fallbackTitle;
        }

        var plainText = FlattenPlainText(document);
        return new RenderedMarkdown(html, plainText, title, headings);
    }

    public static string PreparePreviewHtml(string html, string virtualHost)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return string.Empty;
        }

        var parser = new HtmlParser();
        var document = parser.ParseDocument($"<!doctype html><html><body>{html}</body></html>");
        var body = document.Body;
        if (body is null)
        {
            return html;
        }

        var baseUri = new Uri($"https://{virtualHost}/");
        foreach (var element in body.QuerySelectorAll("img[src], source[src]"))
        {
            var source = element.GetAttribute("src");
            if (string.IsNullOrWhiteSpace(source)
                || source.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                || source.StartsWith("#", StringComparison.Ordinal)
                || Uri.TryCreate(source, UriKind.Absolute, out _))
            {
                continue;
            }

            element.SetAttribute("src", new Uri(baseUri, source).AbsoluteUri);
        }

        foreach (var source in body.QuerySelectorAll("source[srcset]"))
        {
            var value = source.GetAttribute("srcset");
            if (string.IsNullOrWhiteSpace(value) || value.Contains("://", StringComparison.Ordinal))
            {
                continue;
            }

            source.SetAttribute("srcset", new Uri(baseUri, value.Split(' ')[0]).AbsoluteUri);
        }

        return body.InnerHtml;
    }

    private static IReadOnlyList<MarkdownHeading> ExtractHeadings(MarkdownDocument document)
    {
        return document
            .Descendants<HeadingBlock>()
            .Select(heading =>
            {
                var text = GetInlineText(heading.Inline);
                return new MarkdownHeading(heading.Level, text, Slugify(text), heading.Line + 1);
            })
            .Where(heading => !string.IsNullOrWhiteSpace(heading.Text))
            .ToList();
    }

    private static string FlattenPlainText(MarkdownDocument document)
    {
        var builder = new StringBuilder();
        foreach (var literal in document.Descendants<LiteralInline>())
        {
            builder.Append(literal.Content);
            builder.Append(' ');
        }

        return builder.ToString().Trim();
    }

    private static string GetInlineText(ContainerInline? inline)
    {
        if (inline is null)
        {
            return string.Empty;
        }

        return string.Concat(inline.Descendants<LiteralInline>().Select(literal => literal.Content.ToString())).Trim();
    }

    private static string Slugify(string text)
    {
        var normalized = WebUtility.HtmlDecode(text).Trim().ToLowerInvariant();
        var builder = new StringBuilder(normalized.Length);
        var previousDash = false;

        foreach (var character in normalized)
        {
            if (char.IsLetterOrDigit(character) || character > 127)
            {
                builder.Append(character);
                previousDash = false;
            }
            else if (!previousDash)
            {
                builder.Append('-');
                previousDash = true;
            }
        }

        return builder.ToString().Trim('-');
    }
}
