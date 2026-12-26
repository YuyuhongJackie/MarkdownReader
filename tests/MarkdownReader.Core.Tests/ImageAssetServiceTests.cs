using MarkdownReader.Core.Services;

namespace MarkdownReader.Core.Tests;

public sealed class ImageAssetServiceTests
{
    [Fact]
    public async Task Import_CopiesIntoAssetsAndReturnsRelativePath()
    {
        var directory = Path.Combine(Path.GetTempPath(), "MarkdownReader.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var document = Path.Combine(directory, "note.md");
        var image = Path.Combine(directory, "source image.png");
        await File.WriteAllBytesAsync(document, []);
        await File.WriteAllBytesAsync(image, [1, 2, 3, 4]);
        var service = new ImageAssetService();

        var result = await service.ImportAsync(image, document);

        Assert.True(File.Exists(result.AbsolutePath));
        Assert.StartsWith("assets/", result.RelativeMarkdownPath);
        Assert.Contains("source-image-", result.RelativeMarkdownPath);
    }
}
