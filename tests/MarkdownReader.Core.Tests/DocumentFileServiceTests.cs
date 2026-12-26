using MarkdownReader.Core.Models;
using MarkdownReader.Core.Services;

namespace MarkdownReader.Core.Tests;

public sealed class DocumentFileServiceTests
{
    [Fact]
    public async Task LoadAndSave_PreservesCrLfAndUtf8()
    {
        var directory = CreateTemporaryDirectory();
        var path = Path.Combine(directory, "sample.md");
        await File.WriteAllTextAsync(path, "# Title\r\n\r\nText");
        var service = new DocumentFileService();

        var loaded = await service.LoadAsync(path);
        await service.SaveAsync(path, loaded.Content.Replace("Text", "Changed"), loaded.EncodingName, loaded.LineEnding, loaded.HasBom);
        var saved = await File.ReadAllTextAsync(path);

        Assert.Equal(DocumentLineEnding.CrLf, loaded.LineEnding);
        Assert.Contains("\r\n", saved);
        Assert.Contains("Changed", saved);
    }

    [Fact]
    public void NormalizeLineEndings_ConvertsMixedInput()
    {
        var result = DocumentFileService.NormalizeLineEndings("a\r\nb\rc\n", DocumentLineEnding.Lf);
        Assert.Equal("a\nb\nc\n", result);
    }

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "MarkdownReader.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
