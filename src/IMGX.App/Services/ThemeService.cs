using IMGX.Core.DesignSystem;
using IMGX.Core.Enums;
using IMGX.Core.Models;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace IMGX.App.Services;

public sealed class ThemeService
{
    private readonly UISettings _uiSettings = new();

    public ThemePalette CurrentPalette { get; private set; } = DesignTokens.Dark;
    public Color AccentColor { get; private set; } = ParseHex(DesignTokens.Dark.DefaultAccent);
    public bool IsDarkActive { get; private set; } = true;
    public bool AnimationsEnabled { get; private set; } = true;

    public event Action? ThemeChanged;

    public void Apply(AppSettings settings)
    {
        bool systemDark = true;
        try
        {
            var bg = _uiSettings.GetColorValue(UIColorType.Background);
            systemDark = (bg.R + bg.G + bg.B) < 384;
        }
        catch { }

        IsDarkActive = settings.Theme switch
        {
            ThemePreference.Dark => true,
            ThemePreference.Light => false,
            _ => systemDark
        };

        CurrentPalette = IsDarkActive ? DesignTokens.Dark : DesignTokens.Light;
        AccentColor = ParseHex(string.IsNullOrWhiteSpace(settings.AccentHex)
            ? CurrentPalette.DefaultAccent
            : settings.AccentHex);

        bool osAnim = true;
        try { osAnim = _uiSettings.AnimationsEnabled; } catch { }
        AnimationsEnabled = !settings.ReducedAnimations && osAnim;

        var res = Application.Current.Resources;
        SetBrush(res, "ImgxMainBgBrush", CurrentPalette.MainBackground);
        SetBrush(res, "ImgxSidebarBgBrush", CurrentPalette.SidebarBackground);
        SetBrush(res, "ImgxSurfaceBrush", CurrentPalette.SecondarySurface);
        SetBrush(res, "ImgxInputBgBrush", CurrentPalette.InputBackground);
        SetBrush(res, "ImgxHoverBgBrush", CurrentPalette.HoverSurface);
        SetBrush(res, "ImgxSelectedBgBrush", CurrentPalette.SelectedSurface);
        SetBrush(res, "ImgxBorderBrush", CurrentPalette.Border);
        SetBrush(res, "ImgxPrimaryTextBrush", CurrentPalette.PrimaryText);
        SetBrush(res, "ImgxSecondaryTextBrush", CurrentPalette.SecondaryText);
        SetBrush(res, "ImgxMutedTextBrush", CurrentPalette.MutedText);
        res["ImgxAccentBrush"] = new SolidColorBrush(AccentColor);
        SetBrush(res, "ImgxErrorBrush", CurrentPalette.Error);
        SetBrush(res, "ImgxWarningBrush", CurrentPalette.Warning);
        SetBrush(res, "ImgxSuccessBrush", CurrentPalette.Success);

        res["ImgxBaseFontSize"] = settings.BaseFontSize;

        if (Application.Current is App app && app.MainWindow?.Content is FrameworkElement root)
        {
            root.RequestedTheme = IsDarkActive ? ElementTheme.Dark : ElementTheme.Light;
        }

        ThemeChanged?.Invoke();
    }

    public SolidColorBrush GetBrush(string hex) => new(ParseHex(hex));

    public SolidColorBrush GetBreakdownBrush(string colorKey) => colorKey switch
    {
        "ImageData" => new SolidColorBrush(AccentColor),
        "Metadata" => GetBrush(CurrentPalette.Warning),
        "Header" => GetBrush(IsDarkActive ? "#6E7681" : "#6B7280"),
        "Embedded" => GetBrush(CurrentPalette.Error),
        "Padding" => GetBrush(IsDarkActive ? "#3A3A3A" : "#C4C4C4"),
        "Error" => GetBrush(CurrentPalette.Error),
        _ => GetBrush(IsDarkActive ? "#4A4A4A" : "#A0A0A0")
    };

    private static void SetBrush(ResourceDictionary res, string key, string hex)
    {
        res[key] = new SolidColorBrush(ParseHex(hex));
    }

    public static Color ParseHex(string hex)
    {
        hex = hex.Trim().TrimStart('#');
        if (hex.Length == 6 &&
            byte.TryParse(hex[..2], System.Globalization.NumberStyles.HexNumber, null, out byte r) &&
            byte.TryParse(hex[2..4], System.Globalization.NumberStyles.HexNumber, null, out byte g) &&
            byte.TryParse(hex[4..6], System.Globalization.NumberStyles.HexNumber, null, out byte b))
        {
            return Color.FromArgb(255, r, g, b);
        }
        return Color.FromArgb(255, 82, 139, 255);
    }
}
