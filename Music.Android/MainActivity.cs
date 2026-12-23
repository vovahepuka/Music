using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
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
public class MainActivity : AvaloniaMainActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        AndroidEnvironment.UnhandledExceptionRaiser += (_, e) =>
        {
            TryWriteCrashLog(e.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                TryWriteCrashLog(ex);
        };

        base.OnCreate(savedInstanceState);
    }

    private void TryWriteCrashLog(Exception ex)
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
    }
}
