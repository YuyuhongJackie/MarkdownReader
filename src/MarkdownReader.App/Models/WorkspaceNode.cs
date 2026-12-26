using System.Collections.ObjectModel;
using System.IO;

namespace MarkdownReader.App.Models;

public sealed class WorkspaceNode
{
    private static readonly HashSet<string> DocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".md", ".markdown", ".mdown", ".mkd", ".txt"
    };

    private bool _childrenLoaded;

    public WorkspaceNode(string fullPath, bool isDirectory, bool isPlaceholder = false)
    {
        FullPath = fullPath;
        IsDirectory = isDirectory;
        IsPlaceholder = isPlaceholder;
        Name = isPlaceholder ? "Loading..." : Path.GetFileName(fullPath);
        if (string.IsNullOrWhiteSpace(Name))
        {
            Name = fullPath;
        }

        if (isDirectory && !isPlaceholder && CanHaveChildren(fullPath))
        {
            Children.Add(new WorkspaceNode(fullPath, true, true));
        }
    }

    public string FullPath { get; }
    public string Name { get; }
    public bool IsDirectory { get; }
    public bool IsPlaceholder { get; }
    public bool IsExpanded { get; set; }
    public ObservableCollection<WorkspaceNode> Children { get; } = [];
    public bool HasChildrenLoaded => _childrenLoaded;

    public void LoadChildren()
    {
        if (!IsDirectory || IsPlaceholder || _childrenLoaded)
        {
            return;
        }

        _childrenLoaded = true;
        Children.Clear();

        try
        {
            var directories = Directory.EnumerateDirectories(FullPath)
                .Where(path => ShouldIncludeDirectory(Path.GetFileName(path)))
                .OrderBy(path => Path.GetFileName(path), StringComparer.CurrentCultureIgnoreCase)
                .Select(path => new WorkspaceNode(path, true));

            var files = Directory.EnumerateFiles(FullPath)
                .Where(path => DocumentExtensions.Contains(Path.GetExtension(path)))
                .OrderBy(path => Path.GetFileName(path), StringComparer.CurrentCultureIgnoreCase)
                .Select(path => new WorkspaceNode(path, false));

            foreach (var node in directories.Concat(files))
            {
                Children.Add(node);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static bool CanHaveChildren(string path)
    {
        try
        {
            return Directory.EnumerateDirectories(path).Any(child => ShouldIncludeDirectory(Path.GetFileName(child)))
                || Directory.EnumerateFiles(path).Any(child => DocumentExtensions.Contains(Path.GetExtension(child)));
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool ShouldIncludeDirectory(string name)
    {
        return !name.StartsWith(".", StringComparison.Ordinal)
            && !name.Equals("bin", StringComparison.OrdinalIgnoreCase)
            && !name.Equals("obj", StringComparison.OrdinalIgnoreCase)
            && !name.Equals("node_modules", StringComparison.OrdinalIgnoreCase);
    }
}
