using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NordicAirPlayer.Services;
using NordicAirPlayer.ViewModels;
using NordicAirPlayer.Views;

namespace NordicAirPlayer;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        ThemePaletteService.ApplyTheme("Light");
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? [];
            if (args.Contains("--generate-icon"))
            {
                string assetsDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Assets"));
                if (!Directory.Exists(Path.Combine(assetsDir, "..")))
                    assetsDir = Path.Combine(Directory.GetCurrentDirectory(), "Assets");

                AppIconGenerator.GenerateIconFiles(
                    Path.Combine(assetsDir, "app-icon.png"),
                    Path.Combine(assetsDir, "app-icon.ico"));
                Environment.Exit(0);
                return;
            }

            try
            {
                var vm = new MainWindowViewModel();
                var win = new MainWindow
                {
                    DataContext = vm
                };
                desktop.MainWindow = win;
                desktop.ShutdownRequested += (_, _) => vm.Dispose();

                int flagIdx = Array.IndexOf(args, "--verify-screenshots");
                if (flagIdx >= 0 && flagIdx + 1 < args.Length)
                {
                    string outDir = args[flagIdx + 1];
                    win.Opened += async (_, _) =>
                    {
                        try
                        {
                            await CaptureVerificationScreenshotsAsync(desktop, win, vm, outDir);
                        }
                        catch (Exception ex)
                        {
                            File.WriteAllText(Path.Combine(AppPaths.DataRoot, "verify_error.log"), ex.ToString());
                            desktop.Shutdown(1);
                        }
                    };
                }
                win.Show();
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(AppPaths.DataRoot, "startup_error.log"), ex.ToString());
                throw;
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static async Task CaptureVerificationScreenshotsAsync(
        IClassicDesktopStyleApplicationLifetime desktop,
        MainWindow win,
        MainWindowViewModel vm,
        string outDir)
    {
        Directory.CreateDirectory(outDir);

        for (int i = 0; i < 60 && !vm.AllTracks.All(t => t.IsAnalyzed); i++)
            await Task.Delay(100);

        await Task.Delay(350);

        await CaptureWindowAsync(win, Path.Combine(outDir, "01_albums_ru_light.png"));

        vm.SetLanguageCommand.Execute("EN");
        await Task.Delay(180);
        await CaptureWindowAsync(win, Path.Combine(outDir, "02_albums_en_light.png"));

        vm.NavigateCommand.Execute("Playlists");
        await Task.Delay(180);
        await CaptureWindowAsync(win, Path.Combine(outDir, "03_playlists_light.png"));

        vm.SetThemeCommand.Execute("Dark");
        vm.NavigateCommand.Execute("Library");
        await Task.Delay(180);
        await CaptureWindowAsync(win, Path.Combine(outDir, "04_library_dark.png"));

        vm.SetThemeCommand.Execute("Light");
        vm.NavigateCommand.Execute("AudioLab");
        vm.ApplyEqPresetCommand.Execute("Rock");
        await Task.Delay(180);
        await CaptureWindowAsync(win, Path.Combine(outDir, "05_audiolab_light.png"));

        // Restore clean defaults for user launch
        vm.SetLanguageCommand.Execute("RU");
        vm.ApplyEqPresetCommand.Execute("Flat");
        vm.NavigateCommand.Execute("Albums");

        desktop.Shutdown(0);
    }

    private static async Task CaptureWindowAsync(MainWindow win, string filePath)
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var size = new PixelSize((int)Math.Max(1, win.Width), (int)Math.Max(1, win.Height));
            win.Measure(win.ClientSize);
            win.Arrange(new Rect(win.ClientSize));
            win.UpdateLayout();

            using var rtb = new RenderTargetBitmap(size, new Vector(96, 96));
            rtb.Render(win);
            rtb.Save(filePath);
        }, DispatcherPriority.Render);
    }
}
