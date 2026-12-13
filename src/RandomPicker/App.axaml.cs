using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using RandomPicker.Views;

namespace RandomPicker;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow();

            var args = Environment.GetCommandLineArgs();
            var screenshotArg = args.FirstOrDefault(a => a.StartsWith("--screenshot=", StringComparison.Ordinal));
            var tabArg = args.FirstOrDefault(a => a.StartsWith("--tab=", StringComparison.Ordinal));
            var themeArg = args.FirstOrDefault(a => a.StartsWith("--theme=", StringComparison.Ordinal));
            bool instantFlag = args.Contains("--instant");
            bool autoDraw = args.Contains("--autodraw");
            bool sidebarFlag = args.Contains("--sidebar");
            bool aboutFlag = args.Contains("--about");

            if (desktop.MainWindow is MainWindow window)
            {
                if (themeArg is not null)
                    window.SetTheme(themeArg["--theme=".Length..]);
                if (tabArg is not null)
                    window.SelectTab(tabArg["--tab=".Length..]);
                if (instantFlag)
                    window.SetInstant(true);

                if (autoDraw || screenshotArg is not null || sidebarFlag || aboutFlag)
                {
                    window.Opened += async (_, _) =>
                    {
                        await Task.Delay(500);
                        if (sidebarFlag)
                        {
                            window.SetSidebarMode(true);
                            await Task.Delay(250);
                        }
                        if (aboutFlag)
                        {
                            window.OpenAbout();
                            await Task.Delay(200);
                        }
                        if (autoDraw)
                        {
                            window.StartDebugDraw();
                            await Task.Delay(500);
                        }
                        if (screenshotArg is not null)
                        {
                            var path = screenshotArg["--screenshot=".Length..];
                            await window.SaveScreenshotAsync(path);
                        }
                    };
                }
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
