using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Android.Widget;
using Avalonia;
using Avalonia.Android;

namespace Music.Android;

[Activity(
    Label = "Music",
    Icon = "@mipmap/ic_launcher",
    Theme = "@android:style/Theme.Material.Light.NoActionBar",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode |
                           ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout |
                           ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden |
                           ConfigChanges.Navigation | ConfigChanges.Density)]
public class MainActivity : AvaloniaMainActivity<App>
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        return base.CustomizeAppBuilder(builder)
            .WithInterFont();
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        AndroidEnvironment.UnhandledExceptionRaiser += (_, e) =>
        {
            TryLogAndReport(e.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                TryLogAndReport(ex);
        };

        try
        {
            base.OnCreate(savedInstanceState);
        }
        catch (Exception ex)
        {
            TryLogAndReport(ex);
            throw;
        }
    }

    private void TryLogAndReport(Exception ex)
    {
        try
        {
            var dir = GetExternalFilesDir(null)?.AbsolutePath ?? FilesDir?.AbsolutePath;
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "music_crash.txt"), ex.ToString());
            }
        }
        catch { }

        try
        {
            RunOnUiThread(() =>
                Toast.MakeText(this, $"Crash: {ex.GetType().Name}: {ex.Message}", ToastLength.Long)?.Show());
        }
        catch { }
    }
}
