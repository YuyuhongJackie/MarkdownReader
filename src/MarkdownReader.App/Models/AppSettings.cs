namespace MarkdownReader.App.Models;

public sealed class AppSettings
{
    public string Theme { get; set; } = "System";
    public string ViewMode { get; set; } = "split";
    public string BrowserHome { get; set; } = "https://www.bing.com/";
    public string? LastFolder { get; set; }
    public string? LastFile { get; set; }
    public List<string> RecentFiles { get; set; } = [];
    public bool ExplorerVisible { get; set; } = true;
    public bool BrowserVisible { get; set; }
    public bool Topmost { get; set; }
    public bool BrowserPinned { get; set; } = true;
    public double WindowWidth { get; set; } = 1320;
    public double WindowHeight { get; set; } = 840;
    public double WindowLeft { get; set; } = double.NaN;
    public double WindowTop { get; set; } = double.NaN;
    public double ExplorerWidth { get; set; } = 250;
    public double BrowserWidth { get; set; } = 420;
    public double DocumentZoom { get; set; } = 1.0;
    public double BrowserZoom { get; set; } = 1.0;
}
