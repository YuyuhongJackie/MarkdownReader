using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using MarkdownReader.App.Models;
using MarkdownReader.App.Services;
using MarkdownReader.Core.Models;
using MarkdownReader.Core.Services;

namespace MarkdownReader.App;

public partial class MainWindow : Window
{
    private const string EditorHost = "mdreader.local";
    private const string DocumentsHost = "documents.local";
    private const string ExportHostName = "export.local";

    private readonly AppPaths _paths = new();
    private readonly DocumentFileService _documentService = new();
    private readonly MarkdownRenderer _renderer = new();
    private readonly ImageAssetService _imageService = new();
    private readonly SearchService _searchService = new();
    private readonly HtmlExportService _htmlExportService = new();
    private readonly SettingsService _settingsService;
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    private AppSettings _settings = new();
    private CoreWebView2Environment? _webViewEnvironment;
    private FileSystemWatcher? _fileWatcher;
    private DocumentTab? _selectedTab;
    private CancellationTokenSource? _renderCancellation;
    private bool _documentWebReady;
    private bool _exportWebReady;
    private bool _allowClose;
    private bool _isSaving;
    private bool _updatingTabs;
    private bool _updatingExplorerToggle;
    private bool _updatingBrowserToggle;
    private DispatcherTimer? _tabScrollTimer;
    private double _tabScrollStart;
    private double _tabScrollTarget;
    private DateTime _tabScrollStartedAt;
    private string _themeSetting = "System";
    private string _viewMode = "split";
    private double _documentZoom = 1.0;
    private double _browserZoom = 1.0;
    private string? _workspaceRoot;
    private string? _documentFolder;

    public MainWindow()
    {
        InitializeComponent();
        _settingsService = new SettingsService(_paths.SettingsPath);
        DataContext = this;

        DocumentWebView.NavigationCompleted += DocumentWebView_NavigationCompleted;
        DocumentWebView.WebMessageReceived += DocumentWebView_WebMessageReceived;
        BrowserWebView.NavigationCompleted += BrowserWebView_NavigationCompleted;
        BrowserWebView.NavigationStarting += BrowserWebView_NavigationStarting;
        SizeChanged += (_, _) => SaveWindowBounds();
        LocationChanged += (_, _) => SaveWindowBounds();
        UpdateToolbarState();
    }

    public ObservableCollection<DocumentTab> Documents { get; } = [];
    public ObservableCollection<WorkspaceNode> WorkspaceNodes { get; } = [];

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _settings = await _settingsService.LoadAsync();
        _themeSetting = _settings.Theme;
        _viewMode = string.IsNullOrWhiteSpace(_settings.ViewMode) ? "split" : _settings.ViewMode;
        _documentZoom = Math.Clamp(_settings.DocumentZoom, 0.5, 2.5);
        _browserZoom = Math.Clamp(_settings.BrowserZoom, 0.5, 2.5);

        RestoreLayout();
        ThemeManager.Apply(Application.Current, _themeSetting);
        SetMode(_viewMode, syncSettings: false);

        await InitializeWebViewsAsync();
        await RestoreWorkspaceAsync();

        var commandLineFile = Environment.GetCommandLineArgs()
            .Skip(1)
            .FirstOrDefault(path => File.Exists(path) && IsDocumentFile(path));

        var initialFile = commandLineFile
            ?? (_settings.LastFile is not null && File.Exists(_settings.LastFile) ? _settings.LastFile : null);
        if (initialFile is not null)
        {
            await OpenDocumentAsync(initialFile);
        }

        if (_settings.BrowserVisible)
        {
            SetBrowserVisible(true);
            if (BrowserWebView.CoreWebView2 is not null)
            {
                NavigateBrowser(string.IsNullOrWhiteSpace(_settings.BrowserHome)
                    ? "https://www.bing.com/"
                    : _settings.BrowserHome);
            }
        }

        UpdateStatus();
        SendToDocument(new { type = "setTheme", theme = _themeSetting });
        SetZoom(_documentZoom, browser: false);
        SetZoom(_browserZoom, browser: true);
    }

    private async Task InitializeWebViewsAsync()
    {
        try
        {
            var fixedRuntime = FindFixedRuntime();
            _webViewEnvironment = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: fixedRuntime,
                userDataFolder: _paths.CreateWebViewDataDirectory("shared"));

            await DocumentWebView.EnsureCoreWebView2Async(_webViewEnvironment);
            DocumentWebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            DocumentWebView.CoreWebView2.Settings.AreDevToolsEnabled = false;
            DocumentWebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                EditorHost,
                _paths.WebRoot,
                CoreWebView2HostResourceAccessKind.DenyCors);
            DocumentWebView.CoreWebView2.AddWebResourceRequestedFilter(
                $"https://{DocumentsHost}/*",
                CoreWebView2WebResourceContext.All);
            DocumentWebView.CoreWebView2.WebResourceRequested += DocumentWebView_WebResourceRequested;
            DocumentWebView.CoreWebView2.Navigate($"https://{EditorHost}/index.html");

            await BrowserWebView.EnsureCoreWebView2Async(_webViewEnvironment);
            BrowserWebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            BrowserWebView.CoreWebView2.Settings.AreDevToolsEnabled = false;
            BrowserWebView.CoreWebView2.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
                if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri))
                {
                    BrowserWebView.CoreWebView2.Navigate(uri.AbsoluteUri);
                }
            };

            await ExportWebView.EnsureCoreWebView2Async(_webViewEnvironment);
            _exportWebReady = true;
            ExportWebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            ExportWebView.CoreWebView2.Settings.AreDevToolsEnabled = false;
        }
        catch (Exception exception)
        {
            var result = MessageBox.Show(
                $"WebView2 could not be started.\n\n{exception.Message}\n\nOpen the Microsoft WebView2 download page?",
                "Markdown Reader",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (result == MessageBoxResult.Yes)
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "https://developer.microsoft.com/microsoft-edge/webview2/consumer/",
                    UseShellExecute = true
                });
            }
        }
    }

    private async void DocumentWebView_NavigationCompleted(
        object? sender,
        CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess)
        {
            MessageBox.Show(
                $"The editor surface failed to load ({e.WebErrorStatus}).",
                "Markdown Reader",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return;
        }

        _documentWebReady = true;
        SendToDocument(new { type = "setTheme", theme = _themeSetting });
        SendToDocument(new { type = "setMode", mode = _viewMode });
        if (_selectedTab is not null)
        {
            await ActivateDocumentAsync(_selectedTab);
        }
    }

    private async void DocumentWebView_WebMessageReceived(
        object? sender,
        CoreWebView2WebMessageReceivedEventArgs e)
    {
        JsonDocument message;
        try
        {
            var rawMessage = e.TryGetWebMessageAsString();
            message = JsonDocument.Parse(string.IsNullOrWhiteSpace(rawMessage) ? e.WebMessageAsJson : rawMessage);
        }
        catch (JsonException)
        {
            return;
        }

        using (message)
        {
            var root = message.RootElement;
            var type = GetString(root, "type");
            switch (type)
            {
                case "ready":
                    _documentWebReady = true;
                    if (_selectedTab is not null)
                    {
                        await ActivateDocumentAsync(_selectedTab);
                    }
                    break;
                case "contentChanged":
                    if (_selectedTab is not null)
                    {
                        _selectedTab.Content = GetString(root, "content") ?? string.Empty;
                        UpdateStatus();
                    }
                    break;
                case "renderRequested":
                    await RenderFromEditorAsync(root);
                    break;
                case "selectionChanged":
                    CursorPositionText.Text = $"Ln {GetInt(root, "line", 1)}, Col {GetInt(root, "column", 1)}";
                    break;
                case "saveRequested":
                    await SaveSelectedDocumentAsync();
                    break;
                case "openRequested":
                    await ShowOpenFileDialogAsync();
                    break;
                case "openFolderRequested":
                    await ShowOpenFolderDialogAsync();
                    break;
                case "folderSearchRequested":
                    ShowSearchWindow();
                    break;
                case "imagePaste":
                    await InsertImageBytesAsync(root, "pasted-image.png");
                    break;
                case "imageDrop":
                    await InsertImageBytesAsync(root, GetString(root, "name") ?? "image.png");
                    break;
                case "openLink":
                    var url = GetString(root, "url");
                    if (!string.IsNullOrWhiteSpace(url))
                    {
                        OpenBrowserUrl(url);
                    }
                    break;
                case "imageLoadFailed":
                    try
                    {
                        File.AppendAllText(
                            Path.Combine(_paths.DataDirectory, "diagnostic.log"),
                            $"[{DateTimeOffset.Now:O}] Image failed: {GetString(root, "url")}{Environment.NewLine}");
                    }
                    catch
                    {
                    }
                    break;
            }
        }
    }

    private async Task RenderFromEditorAsync(JsonElement root)
    {
        if (_selectedTab is null)
        {
            return;
        }

        var content = GetString(root, "content") ?? string.Empty;
        if (!string.Equals(content, _selectedTab.Content, StringComparison.Ordinal))
        {
            _selectedTab.Content = content;
        }

        var tab = _selectedTab;
        _renderCancellation?.Cancel();
        _renderCancellation = new CancellationTokenSource();
        var token = _renderCancellation.Token;

        try
        {
            var rendered = await Task.Run(
                () => _renderer.Render(content, tab.Title),
                token);
            if (token.IsCancellationRequested
                || _selectedTab != tab
                || !string.Equals(tab.Content, content, StringComparison.Ordinal))
            {
                return;
            }

            tab.Rendered = rendered;
            SendToDocument(new
            {
                type = "setPreview",
                path = tab.Path,
                html = MarkdownRenderer.PreparePreviewHtml(rendered.Html, DocumentsHost),
                outline = rendered.Outline
            });
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task ActivateDocumentAsync(DocumentTab tab)
    {
        _selectedTab = tab;
        _documentFolder = tab.DirectoryPath;
        if (!_documentWebReady || DocumentWebView.CoreWebView2 is null)
        {
            UpdateStatus();
            return;
        }

        try
        {
            DocumentWebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                DocumentsHost,
                tab.DirectoryPath,
                CoreWebView2HostResourceAccessKind.Allow);
        }
        catch
        {
        }

        var rendered = _renderer.Render(tab.Content, tab.Title);
        tab.Rendered = rendered;
        SendToDocument(new
        {
            type = "loadDocument",
            path = tab.Path,
            content = tab.Content,
            html = MarkdownRenderer.PreparePreviewHtml(rendered.Html, DocumentsHost),
            outline = rendered.Outline,
            mode = _viewMode
        });
        UpdateStatus();
        await Task.CompletedTask;
    }

    private void DocumentWebView_WebResourceRequested(
        object? sender,
        CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (_webViewEnvironment is null
            || !Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri)
            || !uri.Host.Equals(DocumentsHost, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var folder = _documentFolder;
        if (string.IsNullOrWhiteSpace(folder))
        {
            e.Response = _webViewEnvironment.CreateWebResourceResponse(
                null,
                404,
                "Not Found",
                "Content-Type: text/plain\r\nAccess-Control-Allow-Origin: *");
            return;
        }

        try
        {
            var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
            var relative = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/');
            var localPath = Path.GetFullPath(
                Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!localPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(localPath))
            {
                e.Response = _webViewEnvironment.CreateWebResourceResponse(
                    null,
                    404,
                    "Not Found",
                    "Content-Type: text/plain\r\nAccess-Control-Allow-Origin: *");
                return;
            }

            var bytes = File.ReadAllBytes(localPath);
            var headers =
                $"Content-Type: {HtmlExportService.GetMimeType(localPath)}\r\n" +
                "Access-Control-Allow-Origin: *\r\n" +
                "Cache-Control: no-cache";
            e.Response = _webViewEnvironment.CreateWebResourceResponse(
                new MemoryStream(bytes),
                200,
                "OK",
                headers);
        }
        catch
        {
            e.Response = _webViewEnvironment.CreateWebResourceResponse(
                null,
                500,
                "Internal Server Error",
                "Content-Type: text/plain\r\nAccess-Control-Allow-Origin: *");
        }
    }

    private async Task RestoreWorkspaceAsync()
    {
        if (!string.IsNullOrWhiteSpace(_settings.LastFolder) && Directory.Exists(_settings.LastFolder))
        {
            await OpenWorkspaceAsync(_settings.LastFolder);
        }
    }

    private async Task OpenWorkspaceAsync(string path)
    {
        _workspaceRoot = Path.GetFullPath(path);
        WorkspaceNodes.Clear();
        var root = new WorkspaceNode(_workspaceRoot, true);
        root.LoadChildren();
        root.IsExpanded = true;
        WorkspaceNodes.Add(root);
        FileTree.ItemsSource = WorkspaceNodes;
        WorkspaceNameText.Text = Path.GetFileName(_workspaceRoot).ToUpperInvariant();
        _settings.LastFolder = _workspaceRoot;
        StartFileWatcher();
        await Task.CompletedTask;
    }

    private void StartFileWatcher()
    {
        _fileWatcher?.Dispose();
        if (_workspaceRoot is null)
        {
            return;
        }

        try
        {
            _fileWatcher = new FileSystemWatcher(_workspaceRoot)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                Filter = "*.*",
                EnableRaisingEvents = true
            };
            _fileWatcher.Changed += OnWatchedFileChanged;
            _fileWatcher.Created += OnWatchedFileChanged;
            _fileWatcher.Renamed += OnWatchedFileChanged;
        }
        catch
        {
            _fileWatcher = null;
        }
    }

    private void OnWatchedFileChanged(object sender, FileSystemEventArgs e)
    {
        if (_isSaving || !IsDocumentFile(e.FullPath))
        {
            return;
        }

        Dispatcher.BeginInvoke(async () =>
        {
            var tab = Documents.FirstOrDefault(
                document => string.Equals(document.Path, e.FullPath, StringComparison.OrdinalIgnoreCase));
            if (tab is null || !File.Exists(tab.Path))
            {
                return;
            }

            var modified = File.GetLastWriteTimeUtc(tab.Path);
            if (modified <= tab.LastWriteTimeUtc.AddMilliseconds(100))
            {
                return;
            }

            var result = MessageBox.Show(
                $"{tab.FileName} was changed outside Markdown Reader.\n\nReload it from disk?",
                "File changed",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (result == MessageBoxResult.Yes)
            {
                await ReloadDocumentAsync(tab);
            }
        }, DispatcherPriority.Background);
    }

    private async Task ReloadDocumentAsync(DocumentTab tab)
    {
        try
        {
            var loaded = await _documentService.LoadAsync(tab.Path);
            tab.Content = loaded.Content;
            tab.SavedContent = loaded.Content;
            tab.EncodingName = loaded.EncodingName;
            tab.LineEnding = loaded.LineEnding;
            tab.HasBom = loaded.HasBom;
            tab.LastWriteTimeUtc = loaded.LastWriteTimeUtc;
            UpdateStatus();
            if (ReferenceEquals(tab, _selectedTab))
            {
                await ActivateDocumentAsync(tab);
            }
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "Reload failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task OpenDocumentAsync(string path, int? lineNumber = null)
    {
        var fullPath = Path.GetFullPath(path);
        var existing = Documents.FirstOrDefault(
            document => string.Equals(document.Path, fullPath, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            SelectDocument(existing);
            if (lineNumber is not null)
            {
                SendToDocument(new { type = "scrollToLine", line = lineNumber.Value });
            }
            return;
        }

        try
        {
            var loaded = await _documentService.LoadAsync(fullPath);
            var documentDirectory = Path.GetDirectoryName(loaded.Path);
            if (!string.IsNullOrWhiteSpace(documentDirectory)
                && (string.IsNullOrWhiteSpace(_workspaceRoot)
                    || !IsPathInsideDirectory(loaded.Path, _workspaceRoot)))
            {
                await OpenWorkspaceAsync(documentDirectory);
            }

            var tab = new DocumentTab
            {
                Path = loaded.Path,
                Content = loaded.Content,
                SavedContent = loaded.Content,
                EncodingName = loaded.EncodingName,
                LineEnding = loaded.LineEnding,
                HasBom = loaded.HasBom,
                LastWriteTimeUtc = loaded.LastWriteTimeUtc
            };
            Documents.Add(tab);
            SelectDocument(tab);
            AddRecentFile(tab.Path);
            _settings.LastFile = tab.Path;
            if (lineNumber is not null)
            {
                SendToDocument(new { type = "scrollToLine", line = lineNumber.Value });
            }
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "Open failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SelectDocument(DocumentTab tab)
    {
        _updatingTabs = true;
        DocumentTabs.SelectedItem = tab;
        _updatingTabs = false;
        _selectedTab = tab;
        _ = ActivateDocumentAsync(tab);
        Dispatcher.BeginInvoke(RevealSelectedTab, DispatcherPriority.Loaded);
    }

    private async Task<bool> SaveSelectedDocumentAsync(bool saveAs = false)
    {
        if (_selectedTab is null)
        {
            return false;
        }

        var tab = _selectedTab;
        var path = tab.Path;
        if (saveAs)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Save Markdown document",
                Filter = "Markdown files|*.md;*.markdown;*.mdown;*.mkd|All files|*.*",
                FileName = tab.FileName,
                InitialDirectory = tab.DirectoryPath
            };
            if (dialog.ShowDialog(this) != true)
            {
                return false;
            }

            path = dialog.FileName;
        }

        try
        {
            _isSaving = true;
            SaveStateText.Text = "Saving...";
            var modified = await _documentService.SaveAsync(
                path,
                tab.Content,
                tab.EncodingName,
                tab.LineEnding,
                tab.HasBom);
            tab.LastWriteTimeUtc = modified;
            tab.SavedContent = tab.Content;
            SaveStateText.Text = "Saved";
            AddRecentFile(path);
            if (!string.Equals(path, tab.Path, StringComparison.OrdinalIgnoreCase))
            {
                var previousPath = tab.Path;
                var replacement = new DocumentTab
                {
                    Path = Path.GetFullPath(path),
                    Content = tab.Content,
                    SavedContent = tab.Content,
                    EncodingName = tab.EncodingName,
                    LineEnding = tab.LineEnding,
                    HasBom = tab.HasBom,
                    LastWriteTimeUtc = modified
                };
                var index = Documents.IndexOf(tab);
                Documents[index] = replacement;
                SelectDocument(replacement);
                SendToDocument(new { type = "closeDocument", path = previousPath });
            }

            UpdateStatus();
            return true;
        }
        catch (Exception exception)
        {
            SaveStateText.Text = "Save failed";
            MessageBox.Show(exception.Message, "Save failed", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        finally
        {
            _isSaving = false;
        }
    }

    private void AddRecentFile(string path)
    {
        _settings.RecentFiles.RemoveAll(item => string.Equals(item, path, StringComparison.OrdinalIgnoreCase));
        _settings.RecentFiles.Insert(0, path);
        if (_settings.RecentFiles.Count > 12)
        {
            _settings.RecentFiles.RemoveRange(12, _settings.RecentFiles.Count - 12);
        }
    }

    private void UpdateStatus()
    {
        var tab = _selectedTab;
        if (tab is null)
        {
            StatusPathText.Text = string.Empty;
            WordCountText.Text = "0 words";
            EncodingText.Text = "UTF-8";
            LineEndingText.Text = "LF";
            SaveStateText.Text = "Ready";
            CursorPositionText.Text = "Ln 1, Col 1";
        }
        else
        {
            StatusPathText.Text = tab.Path;
            WordCountText.Text = $"{tab.WordCount:N0} words";
            EncodingText.Text = tab.EncodingName.ToUpperInvariant();
            LineEndingText.Text = tab.LineEnding switch
            {
                DocumentLineEnding.CrLf => "CRLF",
                DocumentLineEnding.Cr => "CR",
                _ => "LF"
            };
            SaveStateText.Text = tab.IsDirty ? "Modified" : "Saved";
        }

        UpdateToolbarState();
    }

    private void UpdateToolbarState()
    {
        SaveButton.IsEnabled = _selectedTab is not null;
        Title = _selectedTab is null
            ? "Markdown Reader"
            : $"{_selectedTab.Title}{(_selectedTab.IsDirty ? " *" : string.Empty)} - Markdown Reader";
    }

    private void RestoreLayout()
    {
        Width = Math.Max(MinWidth, _settings.WindowWidth);
        Height = Math.Max(MinHeight, _settings.WindowHeight);
        if (!double.IsNaN(_settings.WindowLeft) && !double.IsNaN(_settings.WindowTop))
        {
            Left = _settings.WindowLeft;
            Top = _settings.WindowTop;
        }

        Topmost = _settings.Topmost;
        TopmostToggle.IsChecked = Topmost;
        ExplorerColumn.Width = new GridLength(Math.Max(180, _settings.ExplorerWidth));
        SetBrowserVisible(_settings.BrowserVisible);
        SetExplorerVisible(_settings.ExplorerVisible);
        WindowStartupLocation = WindowStartupLocation.Manual;
    }

    private void SaveWindowBounds()
    {
        if (!IsLoaded || WindowState != WindowState.Normal)
        {
            return;
        }

        _settings.WindowWidth = ActualWidth;
        _settings.WindowHeight = ActualHeight;
        _settings.WindowLeft = Left;
        _settings.WindowTop = Top;
        _settings.ExplorerWidth = ExplorerColumn.ActualWidth;
        if (BrowserPanel.Visibility == Visibility.Visible)
        {
            _settings.BrowserWidth = BrowserColumn.ActualWidth;
        }
    }

    private async Task SaveSettingsAsync()
    {
        SaveWindowBounds();
        _settings.Theme = _themeSetting;
        _settings.ViewMode = _viewMode;
        _settings.Topmost = Topmost;
        _settings.ExplorerVisible = ExplorerToggle.IsChecked == true;
        _settings.BrowserVisible = BrowserPanel.Visibility == Visibility.Visible;
        _settings.DocumentZoom = _documentZoom;
        _settings.BrowserZoom = _browserZoom;
        _settings.LastFile = _selectedTab?.Path;
        await _settingsService.SaveAsync(_settings);
    }

    private void SetExplorerVisible(bool visible)
    {
        _updatingExplorerToggle = true;
        ExplorerToggle.IsChecked = visible;
        _updatingExplorerToggle = false;
        ExplorerColumn.Width = visible ? new GridLength(Math.Max(180, _settings.ExplorerWidth)) : new GridLength(0);
        ExplorerSplitterColumn.Width = visible ? new GridLength(4) : new GridLength(0);
        ExplorerPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        ExplorerSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetBrowserVisible(bool visible)
    {
        _updatingBrowserToggle = true;
        BrowserToggle.IsChecked = visible;
        _updatingBrowserToggle = false;
        BrowserToggle.Content = visible ? "Hide" : "Browser";
        BrowserToggle.ToolTip = visible ? "Hide browser (Ctrl+B)" : "Show browser (Ctrl+B)";
        BrowserPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        BrowserSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        BrowserColumn.Width = visible ? new GridLength(Math.Max(280, _settings.BrowserWidth)) : new GridLength(0);
        BrowserSplitterColumn.Width = visible ? new GridLength(4) : new GridLength(0);
    }

    private void SetMode(string mode, bool syncSettings = true)
    {
        _viewMode = mode is "editor" or "split" or "preview" or "reading" ? mode : "split";
        ModeEditorToggle.IsChecked = _viewMode == "editor";
        ModeSplitToggle.IsChecked = _viewMode == "split";
        ModePreviewToggle.IsChecked = _viewMode == "preview";
        ModeReadingToggle.IsChecked = _viewMode == "reading";
        if (syncSettings)
        {
            _settings.ViewMode = _viewMode;
        }
        SendToDocument(new { type = "setMode", mode = _viewMode });
    }

    private void SendToDocument(object message)
    {
        if (!_documentWebReady || DocumentWebView.CoreWebView2 is null)
        {
            return;
        }

        DocumentWebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message, _jsonOptions));
    }

    private async Task ShowOpenFileDialogAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open Markdown document",
            Filter = "Markdown files|*.md;*.markdown;*.mdown;*.mkd;*.txt|All files|*.*",
            Multiselect = false
        };
        if (dialog.ShowDialog(this) == true)
        {
            await OpenDocumentAsync(dialog.FileName);
        }
    }

    private async Task ShowOpenFolderDialogAsync()
    {
        var dialog = new OpenFolderDialog { Title = "Open Markdown folder" };
        if (dialog.ShowDialog(this) == true)
        {
            await OpenWorkspaceAsync(dialog.FolderName);
        }
    }

    private void ShowSearchWindow()
    {
        var root = _workspaceRoot
            ?? (_selectedTab is not null ? _selectedTab.DirectoryPath : null);
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            MessageBox.Show(
                "Open a folder before searching across documents.",
                "Search",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var window = new SearchWindow(_searchService, root) { Owner = this };
        if (window.ShowDialog() == true && window.SelectedMatch is not null)
        {
            _ = OpenDocumentAsync(window.SelectedMatch.Path, window.SelectedMatch.Line);
        }
    }

    private async Task InsertImageBytesAsync(JsonElement message, string fallbackName)
    {
        if (_selectedTab is null)
        {
            await ShowOpenFileDialogAsync();
            if (_selectedTab is null)
            {
                return;
            }
        }

        var base64 = GetString(message, "base64");
        if (string.IsNullOrWhiteSpace(base64))
        {
            return;
        }

        try
        {
            var bytes = Convert.FromBase64String(base64);
            var name = GetString(message, "name") ?? fallbackName;
            var imported = await _imageService.SaveDroppedBytesAsync(bytes, name, _selectedTab.Path);
            var safeAlt = imported.AltText.Replace("]", "\\]", StringComparison.Ordinal);
            var markdown = $"![{safeAlt}]({imported.RelativeMarkdownPath})";
            SendToDocument(new { type = "insertText", text = markdown });
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "Insert image failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task InsertImageFromFileAsync()
    {
        if (_selectedTab is null)
        {
            await ShowOpenFileDialogAsync();
            if (_selectedTab is null)
            {
                return;
            }
        }

        var dialog = new OpenFileDialog
        {
            Title = "Insert image",
            Filter = "Images|*.png;*.jpg;*.jpeg;*.gif;*.webp;*.bmp;*.svg;*.avif|All files|*.*"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var imported = await _imageService.ImportAsync(dialog.FileName, _selectedTab.Path);
            var markdown = $"![{imported.AltText.Replace("]", "\\]", StringComparison.Ordinal)}]({imported.RelativeMarkdownPath})";
            SendToDocument(new { type = "insertText", text = markdown });
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "Insert image failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenBrowserUrl(string url)
    {
        SetBrowserVisible(true);
        NavigateBrowser(url);
    }

    private void NavigateBrowser(string input)
    {
        if (BrowserWebView.CoreWebView2 is null)
        {
            return;
        }

        var url = NormalizeBrowserAddress(input);
        BrowserWebView.CoreWebView2.Navigate(url);
    }

    private static string NormalizeBrowserAddress(string input)
    {
        var value = input.Trim();
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return uri.AbsoluteUri;
        }

        if (value.Contains('.') && !value.Contains(' '))
        {
            return "https://" + value;
        }

        return "https://www.bing.com/search?q=" + Uri.EscapeDataString(value);
    }

    private void BrowserWebView_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        BrowserAddressBox.Text = e.Uri;
    }

    private void BrowserWebView_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (BrowserWebView.CoreWebView2 is not null)
        {
            BrowserAddressBox.Text = BrowserWebView.CoreWebView2.Source;
        }
    }

    private async Task ExportHtmlAsync(HtmlExportMode mode)
    {
        if (_selectedTab is null)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Export rendered HTML",
            Filter = "HTML files|*.html",
            FileName = Path.GetFileNameWithoutExtension(_selectedTab.FileName) + ".html",
            InitialDirectory = _selectedTab.DirectoryPath
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var rendered = _renderer.Render(_selectedTab.Content, _selectedTab.Title);
            var options = new HtmlExportOptions(
                await ReadWebAssetAsync("styles/github-markdown.css"),
                await ReadWebAssetAsync("styles/highlight.css"),
                await ReadWebAssetAsync("highlight.js"),
                mode,
                rendered.Title);
            var result = await _htmlExportService.ExportAsync(
                rendered.Html,
                _selectedTab.Path,
                dialog.FileName,
                options);
            var message = result.AssetDirectory is null
                ? "HTML exported successfully."
                : $"HTML exported successfully.\n\nKeep the assets folder beside the HTML file:\n{result.AssetDirectory}";
            MessageBox.Show(message, "Export complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "HTML export failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task ExportPdfAsync()
    {
        if (_selectedTab is null || !_exportWebReady || ExportWebView.CoreWebView2 is null)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Export PDF",
            Filter = "PDF files|*.pdf",
            FileName = Path.GetFileNameWithoutExtension(_selectedTab.FileName) + ".pdf",
            InitialDirectory = _selectedTab.DirectoryPath
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var exportDirectory = Path.Combine(_paths.DataDirectory, "export");
        Directory.CreateDirectory(exportDirectory);
        var tempHtml = Path.Combine(exportDirectory, $"{Guid.NewGuid():N}.html");

        try
        {
            var rendered = _renderer.Render(_selectedTab.Content, _selectedTab.Title);
            var options = new HtmlExportOptions(
                await ReadWebAssetAsync("styles/github-markdown.css"),
                await ReadWebAssetAsync("styles/highlight.css"),
                await ReadWebAssetAsync("highlight.js"),
                HtmlExportMode.SelfContained,
                rendered.Title);
            await _htmlExportService.ExportAsync(
                rendered.Html,
                _selectedTab.Path,
                tempHtml,
                options);

            ExportWebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                ExportHostName,
                exportDirectory,
                CoreWebView2HostResourceAccessKind.DenyCors);
            var navigation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnCompleted(object? _, CoreWebView2NavigationCompletedEventArgs args)
            {
                ExportWebView.NavigationCompleted -= OnCompleted;
                navigation.TrySetResult(args.IsSuccess);
            }
            ExportWebView.NavigationCompleted += OnCompleted;
            ExportWebView.CoreWebView2.Navigate($"https://{ExportHostName}/{Path.GetFileName(tempHtml)}");
            if (!await navigation.Task)
            {
                throw new InvalidOperationException("The print view could not be loaded.");
            }

            await Task.Delay(250);
            var printSettings = ExportWebView.CoreWebView2.Environment.CreatePrintSettings();
            printSettings.PageWidth = 8.27;
            printSettings.PageHeight = 11.69;
            printSettings.MarginTop = 0.45;
            printSettings.MarginBottom = 0.45;
            printSettings.MarginLeft = 0.45;
            printSettings.MarginRight = 0.45;
            printSettings.ShouldPrintBackgrounds = true;
            printSettings.ShouldPrintHeaderAndFooter = false;
            var success = await ExportWebView.CoreWebView2.PrintToPdfAsync(dialog.FileName, printSettings);
            if (!success)
            {
                throw new InvalidOperationException("WebView2 did not produce a PDF.");
            }

            MessageBox.Show("PDF exported successfully.", "Export complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "PDF export failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            try
            {
                File.Delete(tempHtml);
            }
            catch
            {
            }
        }
    }

    private async Task<string> ReadWebAssetAsync(string relativePath)
    {
        return await File.ReadAllTextAsync(Path.Combine(_paths.WebRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
    }

    private void SetZoom(double zoom, bool browser)
    {
        zoom = Math.Clamp(zoom, 0.5, 2.5);
        if (browser)
        {
            _browserZoom = zoom;
            BrowserWebView.ZoomFactor = zoom;
        }
        else
        {
            _documentZoom = zoom;
            DocumentWebView.ZoomFactor = zoom;
        }
    }

    private string? FindFixedRuntime()
    {
        var configured = Environment.GetEnvironmentVariable("WEBVIEW2_BROWSER_EXECUTABLE_FOLDER");
        if (!string.IsNullOrWhiteSpace(configured)
            && File.Exists(Path.Combine(configured, "msedgewebview2.exe")))
        {
            return configured;
        }

        var local = Path.Combine(AppContext.BaseDirectory, "WebView2Runtime");
        var localExecutable = FindWebViewExecutable(local);
        if (localExecutable is not null)
        {
            return Path.GetDirectoryName(localExecutable);
        }

        var developmentRuntime = Path.Combine(@"C:\depends\WebView2\fixed");
        var developmentExecutable = FindWebViewExecutable(developmentRuntime);
        return developmentExecutable is null ? null : Path.GetDirectoryName(developmentExecutable);
    }

    private static string? FindWebViewExecutable(string root)
    {
        try
        {
            if (!Directory.Exists(root))
            {
                return null;
            }

            return Directory.EnumerateFiles(root, "msedgewebview2.exe", SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    private async Task<bool> ConfirmCloseAsync()
    {
        foreach (var tab in Documents.ToList())
        {
            if (!tab.IsDirty)
            {
                continue;
            }

            SelectDocument(tab);
            var result = MessageBox.Show(
                $"Save changes to {tab.FileName}?",
                "Unsaved changes",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);
            if (result == MessageBoxResult.Cancel)
            {
                return false;
            }

            if (result == MessageBoxResult.Yes && !await SaveSelectedDocumentAsync())
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsDocumentFile(string path)
    {
        return Path.GetExtension(path).ToLowerInvariant() is ".md" or ".markdown" or ".mdown" or ".mkd" or ".txt";
    }

    private static string? GetString(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static int GetInt(JsonElement element, string property, int fallback)
    {
        return element.TryGetProperty(property, out var value) && value.TryGetInt32(out var result)
            ? result
            : fallback;
    }

    private async void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DocumentTab tab })
        {
            return;
        }

        _updatingTabs = true;
        DocumentTabs.SelectedItem = tab;
        _updatingTabs = false;
        _selectedTab = tab;
        if (tab.IsDirty)
        {
            var result = MessageBox.Show(
                $"Save changes to {tab.FileName}?",
                "Unsaved changes",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);
            if (result == MessageBoxResult.Cancel)
            {
                return;
            }

            if (result == MessageBoxResult.Yes && !await SaveSelectedDocumentAsync())
            {
                return;
            }
        }

        var index = Documents.IndexOf(tab);
        var closingPath = tab.Path;
        Documents.Remove(tab);
        if (Documents.Count > 0)
        {
            SendToDocument(new { type = "closeDocument", path = closingPath });
            DocumentTabs.SelectedIndex = Math.Min(index, Documents.Count - 1);
        }
        else
        {
            _selectedTab = null;
            SendToDocument(new { type = "clearDocument" });
            UpdateStatus();
        }
    }

    private async void OpenFile_Click(object sender, RoutedEventArgs e) => await ShowOpenFileDialogAsync();
    private async void OpenFolder_Click(object sender, RoutedEventArgs e) => await ShowOpenFolderDialogAsync();
    private async void Save_Click(object sender, RoutedEventArgs e) => await SaveSelectedDocumentAsync();
    private async void InsertImage_Click(object sender, RoutedEventArgs e) => await InsertImageFromFileAsync();
    private void Search_Click(object sender, RoutedEventArgs e) => ShowSearchWindow();
    private async void NewFile_Click(object sender, RoutedEventArgs e) => await CreateNewFileAsync();

    private void RecentButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = RecentButton,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };

        var recentFiles = _settings.RecentFiles
            .Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToList();

        if (recentFiles.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = "No recent files", IsEnabled = false });
        }
        else
        {
            foreach (var path in recentFiles)
            {
                var item = new MenuItem
                {
                    Header = Path.GetFileName(path),
                    ToolTip = path,
                    Tag = path
                };
                item.Click += async (_, _) => await OpenDocumentAsync(path);
                menu.Items.Add(item);
            }
        }

        menu.IsOpen = true;
    }

    private async Task CreateNewFileAsync()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Create Markdown document",
            Filter = "Markdown files|*.md;*.markdown|All files|*.*",
            FileName = "untitled.md",
            InitialDirectory = _workspaceRoot ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            await File.WriteAllTextAsync(dialog.FileName, string.Empty, new UTF8Encoding(false));
            await OpenDocumentAsync(dialog.FileName);
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "Create file failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void DocumentTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingTabs || DocumentTabs.SelectedItem is not DocumentTab tab)
        {
            return;
        }

        _ = ActivateDocumentAsync(tab);
        Dispatcher.BeginInvoke(RevealSelectedTab, DispatcherPriority.Loaded);
    }

    private void RevealSelectedTab()
    {
        if (DocumentTabs.SelectedItem is null
            || FindVisualChild<ScrollViewer>(DocumentTabs) is not { } scroller
            || scroller.ScrollableWidth <= 0
            || DocumentTabs.ItemContainerGenerator.ContainerFromItem(DocumentTabs.SelectedItem) is not ListBoxItem item)
        {
            return;
        }

        var origin = item.TranslatePoint(new Point(0, 0), scroller);
        var target = scroller.HorizontalOffset;
        if (origin.X < 0)
        {
            target += origin.X - 8;
        }
        else if (origin.X + item.ActualWidth > scroller.ViewportWidth)
        {
            target += origin.X + item.ActualWidth - scroller.ViewportWidth + 8;
        }

        target = Math.Clamp(target, 0, scroller.ScrollableWidth);
        if (Math.Abs(target - scroller.HorizontalOffset) > 0.5)
        {
            StartTabScroll(scroller, target);
        }
    }

    private void DocumentTabs_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var scroller = FindVisualChild<ScrollViewer>(DocumentTabs);
        if (scroller is null || scroller.ScrollableWidth <= 0)
        {
            return;
        }

        var target = Math.Clamp(
            scroller.HorizontalOffset - (Math.Sign(e.Delta) * 96),
            0,
            scroller.ScrollableWidth);
        StartTabScroll(scroller, target);
        e.Handled = true;
    }

    private void StartTabScroll(ScrollViewer scroller, double target)
    {
        _tabScrollTimer?.Stop();
        _tabScrollStart = scroller.HorizontalOffset;
        _tabScrollTarget = target;
        _tabScrollStartedAt = DateTime.UtcNow;
        var timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(15)
        };
        _tabScrollTimer = timer;
        timer.Tick += (_, _) =>
        {
            var elapsed = (DateTime.UtcNow - _tabScrollStartedAt).TotalMilliseconds;
            var progress = Math.Clamp(elapsed / 160.0, 0, 1);
            var eased = 1 - Math.Pow(1 - progress, 3);
            scroller.ScrollToHorizontalOffset(
                _tabScrollStart + ((_tabScrollTarget - _tabScrollStart) * eased));
            if (progress >= 1)
            {
                timer.Stop();
            }
        };
        timer.Start();
    }

    private static T? FindVisualChild<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T result)
            {
                return result;
            }

            if (FindVisualChild<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private async void FileTree_PreviewMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FileTree.SelectedItem is WorkspaceNode { IsDirectory: false, IsPlaceholder: false } node)
        {
            await OpenDocumentAsync(node.FullPath);
            e.Handled = true;
        }
    }

    private async void FileTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is not WorkspaceNode node)
        {
            return;
        }

        if (node.IsDirectory)
        {
            node.LoadChildren();
            if (FindTreeViewItem(FileTree, node) is { } container)
            {
                container.IsExpanded = true;
            }
            return;
        }

        if (!node.IsPlaceholder)
        {
            StatusPathText.Text = node.FullPath;
            await OpenDocumentAsync(node.FullPath);
        }
    }

    private static TreeViewItem? FindTreeViewItem(ItemsControl parent, object item)
    {
        for (var index = 0; index < parent.Items.Count; index++)
        {
            var child = parent.Items[index];
            if (parent.ItemContainerGenerator.ContainerFromIndex(index) is not TreeViewItem container)
            {
                continue;
            }

            if (ReferenceEquals(child, item))
            {
                return container;
            }

            if (FindTreeViewItem(container, item) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private static bool IsPathInsideDirectory(string path, string directory)
    {
        var fullPath = Path.GetFullPath(path);
        var fullDirectory = Path.GetFullPath(directory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(fullDirectory, StringComparison.OrdinalIgnoreCase);
    }

    private void FileTreeItem_Expanded(object sender, RoutedEventArgs e)
    {
        if (sender is TreeViewItem { DataContext: WorkspaceNode node })
        {
            node.LoadChildren();
        }
    }

    private void ExplorerToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingExplorerToggle)
        {
            return;
        }

        SetExplorerVisible(ExplorerToggle.IsChecked == true);
    }

    private void ModeEditor_Click(object sender, RoutedEventArgs e) => SetMode("editor");
    private void ModeSplit_Click(object sender, RoutedEventArgs e) => SetMode("split");
    private void ModePreview_Click(object sender, RoutedEventArgs e) => SetMode("preview");
    private void ModeReading_Click(object sender, RoutedEventArgs e) => SetMode("reading");

    private void BrowserToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingBrowserToggle)
        {
            return;
        }

        var showBrowser = BrowserToggle.IsChecked == true;
        SetBrowserVisible(showBrowser);
        if (showBrowser && BrowserWebView.CoreWebView2 is not null)
        {
            NavigateBrowser(string.IsNullOrWhiteSpace(_settings.BrowserHome)
                ? "https://www.bing.com/"
                : _settings.BrowserHome);
        }
    }

    private void SyncPreviewToSource_Click(object sender, RoutedEventArgs e)
    {
        SendToDocument(new { type = "syncPreviewToSource" });
    }

    private void SyncSourceToPreview_Click(object sender, RoutedEventArgs e)
    {
        SendToDocument(new { type = "syncSourceToPreview" });
    }

    private void BrowserClose_Click(object sender, RoutedEventArgs e)
    {
        SetBrowserVisible(false);
    }

    private void TopmostToggle_Click(object sender, RoutedEventArgs e)
    {
        Topmost = TopmostToggle.IsChecked == true;
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        _themeSetting = _themeSetting switch
        {
            "System" => "Light",
            "Light" => "Dark",
            _ => "System"
        };
        ThemeManager.Apply(Application.Current, _themeSetting);
        SendToDocument(new { type = "setTheme", theme = _themeSetting });
        ThemeButton.ToolTip = $"Theme: {_themeSetting}";
    }

    private void ExportButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.ContextMenu is not null)
        {
            button.ContextMenu.PlacementTarget = button;
            button.ContextMenu.IsOpen = true;
        }
    }

    private async void ExportPdf_Click(object sender, RoutedEventArgs e) => await ExportPdfAsync();
    private async void ExportHtmlSelfContained_Click(object sender, RoutedEventArgs e) => await ExportHtmlAsync(HtmlExportMode.SelfContained);
    private async void ExportHtmlAssets_Click(object sender, RoutedEventArgs e) => await ExportHtmlAsync(HtmlExportMode.WithAssets);

    private void BrowserBack_Click(object sender, RoutedEventArgs e)
    {
        if (BrowserWebView.CoreWebView2?.CanGoBack == true)
        {
            BrowserWebView.CoreWebView2.GoBack();
        }
    }

    private void BrowserForward_Click(object sender, RoutedEventArgs e)
    {
        if (BrowserWebView.CoreWebView2?.CanGoForward == true)
        {
            BrowserWebView.CoreWebView2.GoForward();
        }
    }

    private void BrowserRefresh_Click(object sender, RoutedEventArgs e) => BrowserWebView.CoreWebView2?.Reload();
    private void BrowserGo_Click(object sender, RoutedEventArgs e) => NavigateBrowser(BrowserAddressBox.Text);

    private void BrowserAddressBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            NavigateBrowser(BrowserAddressBox.Text);
            e.Handled = true;
        }
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var control = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (control && e.Key == Key.O)
        {
            if (shift)
            {
                await ShowOpenFolderDialogAsync();
            }
            else
            {
                await ShowOpenFileDialogAsync();
            }
            e.Handled = true;
        }
        else if (control && e.Key == Key.S)
        {
            await SaveSelectedDocumentAsync(saveAs: shift);
            e.Handled = true;
        }
        else if (control && e.Key == Key.N)
        {
            await CreateNewFileAsync();
            e.Handled = true;
        }
        else if (control && shift && e.Key == Key.F)
        {
            ShowSearchWindow();
            e.Handled = true;
        }
        else if (control && e.Key == Key.B)
        {
            var showBrowser = BrowserPanel.Visibility != Visibility.Visible;
            SetBrowserVisible(showBrowser);
            if (showBrowser)
            {
                NavigateBrowser(string.IsNullOrWhiteSpace(_settings.BrowserHome)
                    ? "https://www.bing.com/"
                    : _settings.BrowserHome);
            }
            e.Handled = true;
        }
        else if (control && e.Key == Key.D1)
        {
            SetMode("editor");
            e.Handled = true;
        }
        else if (control && e.Key == Key.D2)
        {
            SetMode("split");
            e.Handled = true;
        }
        else if (control && e.Key == Key.D3)
        {
            SetMode("preview");
            e.Handled = true;
        }
        else if (control && e.Key == Key.D4)
        {
            SetMode("reading");
            e.Handled = true;
        }
        else if (control && e.Key == Key.E)
        {
            SetMode("editor");
            SendToDocument(new { type = "focusEditor" });
            e.Handled = true;
        }
        else if (control && (e.Key == Key.OemPlus || e.Key == Key.Add))
        {
            SetZoom((BrowserWebView.IsKeyboardFocusWithin ? _browserZoom : _documentZoom) + 0.1,
                BrowserWebView.IsKeyboardFocusWithin);
            e.Handled = true;
        }
        else if (control && (e.Key == Key.OemMinus || e.Key == Key.Subtract))
        {
            SetZoom((BrowserWebView.IsKeyboardFocusWithin ? _browserZoom : _documentZoom) - 0.1,
                BrowserWebView.IsKeyboardFocusWithin);
            e.Handled = true;
        }
        else if (control && e.Key == Key.D0)
        {
            SetZoom(1.0, BrowserWebView.IsKeyboardFocusWithin);
            e.Handled = true;
        }
        else if (control && e.Key == Key.F)
        {
            SendToDocument(new { type = "openSearch" });
            e.Handled = true;
        }
    }

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        e.Cancel = true;
        if (!await ConfirmCloseAsync())
        {
            return;
        }

        try
        {
            await SaveSettingsAsync();
        }
        catch
        {
        }

        _fileWatcher?.Dispose();
        _allowClose = true;
        Close();
    }
}
