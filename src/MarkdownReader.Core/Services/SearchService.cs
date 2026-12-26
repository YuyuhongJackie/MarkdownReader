using MarkdownReader.Core.Models;

namespace MarkdownReader.Core.Services;

public sealed class SearchService
{
    private readonly DocumentFileService _documentService = new();

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".md", ".markdown", ".mdown", ".mkd", ".txt"
    };

    public async Task<IReadOnlyList<SearchMatch>> SearchAsync(
        string rootDirectory,
        string query,
        int maximumResults = 500,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var results = new List<SearchMatch>();
        foreach (var path in EnumerateFiles(rootDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (results.Count >= maximumResults)
            {
                break;
            }

            string[] lines;
            try
            {
                var document = await _documentService.LoadAsync(path, cancellationToken);
                lines = document.Content
                    .Replace("\r\n", "\n", StringComparison.Ordinal)
                    .Replace('\r', '\n')
                    .Split('\n');
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            for (var lineIndex = 0; lineIndex < lines.Length && results.Count < maximumResults; lineIndex++)
            {
                var column = lines[lineIndex].IndexOf(query, StringComparison.OrdinalIgnoreCase);
                if (column < 0)
                {
                    continue;
                }

                var preview = lines[lineIndex].Trim();
                if (preview.Length > 180)
                {
                    preview = preview[..180] + "...";
                }

                results.Add(new SearchMatch(path, lineIndex + 1, column + 1, preview));
            }
        }

        return results;
    }

    private static IEnumerable<string> EnumerateFiles(string rootDirectory)
    {
        var pending = new Stack<string>();
        pending.Push(rootDirectory);

        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            string[] files;
            string[] children;

            try
            {
                files = Directory.GetFiles(directory);
                children = Directory.GetDirectories(directory);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in files)
            {
                if (Extensions.Contains(Path.GetExtension(file)))
                {
                    yield return file;
                }
            }

            foreach (var child in children)
            {
                var name = Path.GetFileName(child);
                if (name.Equals(".git", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("bin", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("obj", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                pending.Push(child);
            }
        }
    }
}
