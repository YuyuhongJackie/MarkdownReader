using System.IO;
using System.Windows;
using System.Windows.Threading;
using MarkdownReader.App.Services;

namespace MarkdownReader.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            LogException(args.Exception);
            MessageBox.Show(
                args.Exception.Message,
                "Markdown Reader",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
            {
                LogException(exception);
                MessageBox.Show(
                    exception.Message,
                    "Markdown Reader",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        };

        ThemeManager.Apply(this, "System");
    }

    private static void LogException(Exception exception)
    {
        try
        {
            var directory = Path.Combine(AppContext.BaseDirectory, "data");
            Directory.CreateDirectory(directory);
            File.AppendAllText(
                Path.Combine(directory, "error.log"),
                $"[{DateTimeOffset.Now:O}]{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
        }
    }
}
