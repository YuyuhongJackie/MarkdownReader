using MarkdownReader.Core.Models;
using MarkdownReader.Core.Services;

namespace MarkdownReader.Core.Tests;

public sealed class HtmlExportServiceTests
{
    [Fact]
    public async Task Export_SelfContained_EmbedsLocalImage()
    {
        var directory = CreateTemporaryDirectory();
        var assets = Path.Combine(directory, "assets");
        Directory.CreateDirectory(assets);
        var document = Path.Combine(directory, "note.md");
        await File.WriteAllTextAsync(document, "# Note");
        await File.WriteAllBytesAsync(Path.Combine(assets, "picture.png"), [1, 2, 3, 4]);
        var output = Path.Combine(directory, "note.html");
        var service = new HtmlExportService();

        await service.ExportAsync(
            "<p><img src=\"assets/picture.png\" alt=\"Picture\"></p>",
            document,
            output,
            new HtmlExportOptions("body{}", "code{}", "window.test = true;", HtmlExportMode.SelfContained, "Document title"));

        var html = await File.ReadAllTextAsync(output);
        Assert.Contains("data:image/png;base64,", html);
        Assert.Contains("window.test = true;", html);
        Assert.DoesNotContain("&quot;window.test", html);
        Assert.Contains("<title>Document title</title>", html);
    }

    [Fact]
    public async Task Export_WithAssets_CopiesImages()
    {
        var directory = CreateTemporaryDirectory();
        var assets = Path.Combine(directory, "assets");
        Directory.CreateDirectory(assets);
        var document = Path.Combine(directory, "note.md");
        await File.WriteAllTextAsync(document, "# Note");
        await File.WriteAllBytesAsync(Path.Combine(assets, "picture.png"), [1, 2, 3, 4]);
        var output = Path.Combine(directory, "note.html");
        var service = new HtmlExportService();

        var result = await service.ExportAsync(
            "<p><img src=\"assets/picture.png\" alt=\"Picture\"></p>",
            document,
            output,
            new HtmlExportOptions("body{}", "code{}", "", HtmlExportMode.WithAssets));

        Assert.NotNull(result.AssetDirectory);
        Assert.True(Directory.Exists(result.AssetDirectory));
        Assert.Single(Directory.GetFiles(result.AssetDirectory!));
    }

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "MarkdownReader.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
