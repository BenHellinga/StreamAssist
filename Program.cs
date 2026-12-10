using Avalonia;
using System;

namespace StreamAssist;

sealed class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        Shell.AppRestart.WaitForOldCopy(args); // restarted to load a backup: the old copy closes first
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .LogToTrace();
}
