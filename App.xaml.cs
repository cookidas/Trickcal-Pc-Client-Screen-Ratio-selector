using System.Windows;

namespace GpgRatioLauncher;

public partial class App : Application
{
    private void Application_Startup(object sender, StartupEventArgs e)
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DisplayManager.RestoreEmergencyIfNeeded();
        DispatcherUnhandledException += (_, args) =>
        {
            DisplayManager.RestoreEmergencyIfNeeded();
            MessageBox.Show(
                $"예기치 않은 오류가 발생하여 원래 해상도 복구를 시도했습니다.\n\n{args.Exception.Message}",
                "GPG 화면 비율 런처 오류",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

        var cliOptions = CliLaunchOptions.Parse(e.Args);
        var window = new MainWindow(cliOptions);
        MainWindow = window;
        window.Show();
    }
}

public sealed class CliLaunchOptions
{
    public int? Width { get; }
    public int? Height { get; }
    public string? Uri { get; }
    public bool AutoLaunch { get; }
    public bool AutoExit { get; }

    public CliLaunchOptions(int? width, int? height, string? uri, bool autoLaunch, bool autoExit)
    {
        Width = width;
        Height = height;
        Uri = uri;
        AutoLaunch = autoLaunch;
        AutoExit = autoExit;
    }

    public static CliLaunchOptions Parse(string[] args)
    {
        int? width = null;
        int? height = null;
        string? uri = null;
        bool autoLaunch = false;
        bool autoExit = false;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--width" or "-w" when i + 1 < args.Length && int.TryParse(args[i + 1], out int w):
                    width = w;
                    autoLaunch = true;
                    i++;
                    break;
                case "--height" or "-h" when i + 1 < args.Length && int.TryParse(args[i + 1], out int h):
                    height = h;
                    autoLaunch = true;
                    i++;
                    break;
                case "--uri" or "-u" when i + 1 < args.Length:
                    uri = args[i + 1];
                    i++;
                    break;
                case "--launch":
                    autoLaunch = true;
                    break;
                case "--auto-exit":
                    autoExit = true;
                    break;
            }
        }

        return new CliLaunchOptions(width, height, uri, autoLaunch, autoExit);
    }
}
