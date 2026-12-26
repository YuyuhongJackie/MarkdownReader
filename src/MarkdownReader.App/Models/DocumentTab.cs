using System.ComponentModel;
using System.Runtime.CompilerServices;
using MarkdownReader.Core.Models;

namespace MarkdownReader.App.Models;

public sealed class DocumentTab : INotifyPropertyChanged
{
    private string _content = string.Empty;
    private string _savedContent = string.Empty;
    private bool _isDirty;

    public required string Path { get; init; }
    public string EncodingName { get; set; } = "utf-8";
    public DocumentLineEnding LineEnding { get; set; } = DocumentLineEnding.Lf;
    public bool HasBom { get; set; }
    public DateTime LastWriteTimeUtc { get; set; }
    public RenderedMarkdown? Rendered { get; set; }

    public string FileName => System.IO.Path.GetFileName(Path);
    public string DirectoryPath => System.IO.Path.GetDirectoryName(Path) ?? string.Empty;
    public string Title => string.IsNullOrWhiteSpace(FileName) ? "Untitled" : FileName;

    public string Content
    {
        get => _content;
        set
        {
            if (!SetField(ref _content, value))
            {
                return;
            }

            IsDirty = !string.Equals(_content, _savedContent, StringComparison.Ordinal);
            OnPropertyChanged(nameof(WordCount));
        }
    }

    public string SavedContent
    {
        get => _savedContent;
        set
        {
            if (SetField(ref _savedContent, value))
            {
                IsDirty = !string.Equals(_content, _savedContent, StringComparison.Ordinal);
            }
        }
    }

    public bool IsDirty
    {
        get => _isDirty;
        private set => SetField(ref _isDirty, value);
    }

    public int WordCount
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Content))
            {
                return 0;
            }

            return Content.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName ?? string.Empty));
    }
}
