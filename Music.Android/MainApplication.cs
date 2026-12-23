using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;

namespace Music.Android;

[Application(
    Label = "Music",
    Icon = "@mipmap/ic_launcher",
    RoundIcon = "@mipmap/ic_launcher")]
public class MainApplication : AvaloniaAndroidApplication<App>
{
    public MainApplication(IntPtr handle, JniHandleOwnership ownership) : base(handle, ownership)
    {
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        return base.CustomizeAppBuilder(builder)
            .WithInterFont();
    }
}
