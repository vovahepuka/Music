using Avalonia;
using Avalonia.Media;

namespace NordicAirPlayer.Services;

public static class ThemePaletteService
{
    public static void ApplyTheme(string themeName)
    {
        var app = Application.Current;
        if (app is null)
            return;

        bool isDark = string.Equals(themeName, "Dark", StringComparison.OrdinalIgnoreCase);
        var res = app.Resources;

        if (!isDark)
        {
            // Nordic Air — Crisp Studio Glass (matches concept art)
            SetBrush(res, "WindowBackdropBrush", Color.Parse("#F5F8FC"));
            SetBrush(res, "WindowOuterBorderBrush", Color.Parse("#DDE5F0"));
            SetBrush(res, "SidebarGlassBrush", Color.Parse("#F2F5FA"));
            SetBrush(res, "MainGlassBrush", Color.Parse("#FFFFFF"));
            SetBrush(res, "RightPaneGlassBrush", Color.Parse("#F3F6FB"));
            SetBrush(res, "CardGlassBrush", Color.Parse("#FFFFFF"));
            SetBrush(res, "CardSoftBrush", Color.Parse("#F5F8FC"));
            SetBrush(res, "CardBorderBrush", Color.Parse("#E6ECF5"));
            SetBrush(res, "CardSubtleBorderBrush", Color.Parse("#E2E9F2"));
            SetBrush(res, "CardHoverBrush", Color.Parse("#EDF3FC"));
            SetBrush(res, "RowSelectedBrush", Color.Parse("#EBF3FF"));
            SetBrush(res, "InputGlassBrush", Color.Parse("#F3F6FB"));
            SetBrush(res, "InputBorderBrush", Color.Parse("#DCE4F0"));
            SetBrush(res, "DividerBrush", Color.Parse("#E6ECF4"));
            SetBrush(res, "PrimaryTextBrush", Color.Parse("#111827"));
            SetBrush(res, "SecondaryTextBrush", Color.Parse("#64748B"));
            SetBrush(res, "MutedTextBrush", Color.Parse("#94A3B8"));
            SetBrush(res, "AccentBrush", Color.Parse("#1877F2"));
            SetBrush(res, "AccentHoverBrush", Color.Parse("#1466D4"));
            SetBrush(res, "AccentSoftBrush", Color.Parse("#1A1877F2"));
            SetBrush(res, "PeakCoralBrush", Color.Parse("#FF4778"));
            SetBrush(res, "PillBgBrush", Color.Parse("#EDF2F8"));
            SetBrush(res, "SwitchOffBrush", Color.Parse("#CBD5E1"));
            SetBrush(res, "OverlayBackdropBrush", Color.Parse("#800F172A"));
            SetBrush(res, "ToastBgBrush", Color.Parse("#EE111827"));
        }
        else
        {
            // Nordic Night — Deep Liquid Glass
            SetBrush(res, "WindowBackdropBrush", Color.Parse("#0F1624"));
            SetBrush(res, "WindowOuterBorderBrush", Color.Parse("#25324B"));
            SetBrush(res, "SidebarGlassBrush", Color.Parse("#101725"));
            SetBrush(res, "MainGlassBrush", Color.Parse("#141D2E"));
            SetBrush(res, "RightPaneGlassBrush", Color.Parse("#111928"));
            SetBrush(res, "CardGlassBrush", Color.Parse("#1A253A"));
            SetBrush(res, "CardSoftBrush", Color.Parse("#1D2A42"));
            SetBrush(res, "CardBorderBrush", Color.Parse("#283650"));
            SetBrush(res, "CardSubtleBorderBrush", Color.Parse("#24314A"));
            SetBrush(res, "CardHoverBrush", Color.Parse("#24334E"));
            SetBrush(res, "RowSelectedBrush", Color.Parse("#293E63"));
            SetBrush(res, "InputGlassBrush", Color.Parse("#1B263B"));
            SetBrush(res, "InputBorderBrush", Color.Parse("#2D3D5A"));
            SetBrush(res, "DividerBrush", Color.Parse("#223047"));
            SetBrush(res, "PrimaryTextBrush", Color.Parse("#F1F5F9"));
            SetBrush(res, "SecondaryTextBrush", Color.Parse("#94A3B8"));
            SetBrush(res, "MutedTextBrush", Color.Parse("#64748B"));
            SetBrush(res, "AccentBrush", Color.Parse("#3696FF"));
            SetBrush(res, "AccentHoverBrush", Color.Parse("#4DA3FF"));
            SetBrush(res, "AccentSoftBrush", Color.Parse("#2B3696FF"));
            SetBrush(res, "PeakCoralBrush", Color.Parse("#FF5E88"));
            SetBrush(res, "PillBgBrush", Color.Parse("#202E47"));
            SetBrush(res, "SwitchOffBrush", Color.Parse("#334461"));
            SetBrush(res, "OverlayBackdropBrush", Color.Parse("#A6050A14"));
            SetBrush(res, "ToastBgBrush", Color.Parse("#EE1E293B"));
        }
    }

    private static void SetBrush(Avalonia.Controls.IResourceDictionary res, string key, Color color) =>
        res[key] = new SolidColorBrush(color);
}
