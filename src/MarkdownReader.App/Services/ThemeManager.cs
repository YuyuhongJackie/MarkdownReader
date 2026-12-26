using System.Windows;
using Microsoft.Win32;

namespace MarkdownReader.App.Services;

public static class ThemeManager
{
    public static string Resolve(string requestedTheme)
    {
        if (!requestedTheme.Equals("System", StringComparison.OrdinalIgnoreCase))
        {
            return requestedTheme.Equals("Dark", StringComparison.OrdinalIgnoreCase) ? "Dark" : "Light";
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return Convert.ToInt32(key?.GetValue("AppsUseLightTheme", 1)) == 0 ? "Dark" : "Light";
        }
        catch
        {
            return "Light";
        }
    }

    public static void Apply(Application application, string requestedTheme)
    {
        var resolved = Resolve(requestedTheme);
        var dictionary = new ResourceDictionary
        {
            Source = new Uri($"Themes/{resolved}.xaml", UriKind.Relative)
        };

        if (application.Resources.MergedDictionaries.Count == 0)
        {
            application.Resources.MergedDictionaries.Add(dictionary);
        }
        else
        {
            application.Resources.MergedDictionaries[0] = dictionary;
        }
    }
}
