using System.IO;

namespace MarkdownReader.App.Services;

public sealed class AppPaths
{
    public AppPaths()
    {
        var portableData = Path.Combine(AppContext.BaseDirectory, "data");
        DataDirectory = CanWrite(portableData)
            ? portableData
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MarkdownReader");

        Directory.CreateDirectory(DataDirectory);
        SettingsPath = Path.Combine(DataDirectory, "settings.json");
        WebRoot = Path.Combine(AppContext.BaseDirectory, "Web");
    }

    public string DataDirectory { get; }
    public string SettingsPath { get; }
    public string WebRoot { get; }

    public string CreateWebViewDataDirectory(string name)
    {
        var path = Path.Combine(DataDirectory, "webview", name);
        Directory.CreateDirectory(path);
        return path;
    }

    private static bool CanWrite(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            var probe = Path.Combine(path, $".write-{Guid.NewGuid():N}");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
