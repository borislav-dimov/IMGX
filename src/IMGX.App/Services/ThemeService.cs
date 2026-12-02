using IMGX.Core.DesignSystem;
using IMGX.Core.Enums;
using IMGX.Core.Models;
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
        UpdateThemeDict(res, CurrentPalette, AccentColor, IsDarkActive ? "Dark" : "Light");
        res["ImgxBaseFontSize"] = settings.BaseFontSize;

        if (Application.Current is App app && app.MainWindow?.Content is FrameworkElement root)
        {
            root.RequestedTheme = IsDarkActive ? ElementTheme.Dark : ElementTheme.Light;
        }

        ThemeChanged?.Invoke();
    }

    private static void UpdateThemeDict(ResourceDictionary appRes, ThemePalette pal, Color accent, string dictKey)
    {
        UpdateDictionaryBrushes(appRes, pal, accent);
        foreach (var merged in appRes.MergedDictionaries)
        {
            if (merged.ThemeDictionaries.TryGetValue(dictKey, out var obj) && obj is ResourceDictionary themeDict)
                UpdateDictionaryBrushes(themeDict, pal, accent);
        }
    }

    private static void UpdateDictionaryBrushes(ResourceDictionary dict, ThemePalette pal, Color accent)
    {
        SetColor(dict, "ImgxMainBgBrush", ParseHex(pal.MainBackground));
        SetColor(dict, "ImgxSidebarBgBrush", ParseHex(pal.SidebarBackground));
        SetColor(dict, "ImgxSurfaceBrush", ParseHex(pal.SecondarySurface));
        SetColor(dict, "ImgxInputBgBrush", ParseHex(pal.InputBackground));
        SetColor(dict, "ImgxHoverBgBrush", ParseHex(pal.HoverSurface));
        SetColor(dict, "ImgxSelectedBgBrush", ParseHex(pal.SelectedSurface));
        SetColor(dict, "ImgxBorderBrush", ParseHex(pal.Border));
        SetColor(dict, "ImgxPrimaryTextBrush", ParseHex(pal.PrimaryText));
        SetColor(dict, "ImgxSecondaryTextBrush", ParseHex(pal.SecondaryText));
        SetColor(dict, "ImgxMutedTextBrush", ParseHex(pal.MutedText));
        SetColor(dict, "ImgxAccentBrush", accent);
        SetColor(dict, "ToggleButtonBackgroundChecked", accent);
        SetColor(dict, "ToggleButtonBackgroundCheckedPointerOver", accent);
        SetColor(dict, "ImgxErrorBrush", ParseHex(pal.Error));
        SetColor(dict, "ImgxWarningBrush", ParseHex(pal.Warning));
        SetColor(dict, "ImgxSuccessBrush", ParseHex(pal.Success));
    }

    private static void SetColor(ResourceDictionary dict, string key, Color color)
    {
        if (dict.TryGetValue(key, out var existing) && existing is SolidColorBrush brush)
            brush.Color = color;
        else
            dict[key] = new SolidColorBrush(color);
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

    public static Color ParseHex(string hex)
    {
        hex = hex.Trim().TrimStart('#');
        if (hex.Length == 8 &&
            byte.TryParse(hex[..2], System.Globalization.NumberStyles.HexNumber, null, out byte a8) &&
            byte.TryParse(hex[2..4], System.Globalization.NumberStyles.HexNumber, null, out byte r8) &&
            byte.TryParse(hex[4..6], System.Globalization.NumberStyles.HexNumber, null, out byte g8) &&
            byte.TryParse(hex[6..8], System.Globalization.NumberStyles.HexNumber, null, out byte b8))
        {
            return Color.FromArgb(a8, r8, g8, b8);
        }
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
