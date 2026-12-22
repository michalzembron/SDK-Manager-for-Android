using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using SdkManagerForAndroid.Models;
using SdkManagerForAndroid.ViewModels;
using SdkManagerForAndroid.Views;

namespace SdkManagerForAndroid;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        ApplyPalette(ThemePalette.All[0]);
    }

    internal static void ApplyPalette(ThemePalette palette)
    {
        var resources = Current!.Resources;
        var accent = Color.Parse(palette.Accent);
        var tint = Color.Parse(palette.Tint);
        var glow = Color.Parse(palette.Glow);
        var bright = Mix(accent, Colors.White, 0.35);
        var chrome = Mix(Color.Parse("#101113"), tint, 0.13);
        var raised = Mix(Color.Parse("#1D1E20"), tint, 0.21);

        resources["WallStart"] = chrome;
        resources["WallEnd"] = Mix(Color.Parse("#151519"), tint, 0.48);
        resources["Tint"] = tint;
        resources["Glow"] = glow;
        resources["TintFade"] = WithAlpha(tint, 0);
        resources["GlowFade"] = WithAlpha(glow, 0);
        resources["SystemAccentColor"] = accent;
        resources["SystemAccentColorLight1"] = Mix(accent, Colors.White, 0.15);
        resources["SystemAccentColorLight2"] = Mix(accent, Colors.White, 0.25);
        resources["SystemAccentColorLight3"] = bright;
        resources["SystemAccentColorDark1"] = Mix(accent, tint, 0.25);
        resources["SystemAccentColorDark2"] = Mix(accent, tint, 0.5);
        resources["SystemAccentColorDark3"] = Mix(accent, tint, 0.75);

        resources["ThemeSidebarBackgroundBrush"] = new SolidColorBrush(WithAlpha(chrome, 150));
        resources["ThemeCardBackgroundBrush"] = new SolidColorBrush(WithAlpha(raised, 153));
        resources["ThemeInsetBrush"] = new SolidColorBrush(WithAlpha(chrome, 160));
        resources["ThemePopupBrush"] = new SolidColorBrush(chrome);
        resources["AccentBrush"] = new SolidColorBrush(accent);
        resources["AccentBrightBrush"] = new SolidColorBrush(bright);
        resources["AccentLineBrush"] = new SolidColorBrush(WithAlpha(accent, 97));
        resources["AccentSoftBrush"] = new SolidColorBrush(WithAlpha(accent, 31));
        resources["SystemControlHighlightListAccentLowBrush"] = new SolidColorBrush(WithAlpha(accent, 48));
        resources["SystemControlHighlightListAccentMediumBrush"] = new SolidColorBrush(WithAlpha(accent, 72));
        resources["SystemControlHighlightListAccentHighBrush"] = new SolidColorBrush(WithAlpha(accent, 100));
        resources["SelectionBrush"] = new SolidColorBrush(tint);
    }

    private static Color WithAlpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

    private static Color Mix(Color a, Color b, double amount)
    {
        byte Blend(byte x, byte y) => (byte)System.Math.Round(x + (y - x) * amount);
        return Color.FromRgb(Blend(a.R, b.R), Blend(a.G, b.G), Blend(a.B, b.B));
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            window.DataContext = new MainWindowViewModel(new DesktopServices(window), AppSettingsService.LoadSettings());
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
