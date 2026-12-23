using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Music.Android.ViewModels;

namespace Music.Android.Views;

public partial class MainView : UserControl
{
    public MainView()
    {
        InitializeComponent();
        DataContext = new MainViewModel();

        SeekSlider.AddHandler(PointerPressedEvent, OnSeekPressed, RoutingStrategies.Tunnel);
        SeekSlider.AddHandler(PointerReleasedEvent, OnSeekReleased, RoutingStrategies.Tunnel);
    }

    private void OnSeekPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
            vm.IsSeeking = true;
    }

    private void OnSeekReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.IsSeeking = false;
            vm.SeekTo(SeekSlider.Value);
        }
    }
}
