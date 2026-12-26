using System.Text;
using MarkdownReader.Core.Services;

namespace MarkdownReader.Core.Tests;

public sealed class SearchServiceTests
{
    [Fact]
    public async Task SearchAsync_FindsTextInGb18030Document()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var directory = Path.Combine(Path.GetTempPath(), "MarkdownReader.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "gb.md");
        var encoding = Encoding.GetEncoding(54936);
        await File.WriteAllBytesAsync(path, encoding.GetBytes("# 标题\n\n这里是中文关键字。"));
        var service = new SearchService();

        var results = await service.SearchAsync(directory, "中文关键字");

        Assert.Single(results);
        Assert.Equal(3, results[0].Line);
    }
}
