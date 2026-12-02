namespace IMGX.Core.DesignSystem;

public sealed record ThemePalette(
    string MainBackground,
    string SidebarBackground,
    string SecondarySurface,
    string InputBackground,
    string HoverSurface,
    string SelectedSurface,
    string Border,
    string PrimaryText,
    string SecondaryText,
    string MutedText,
    string DefaultAccent,
    string Error,
    string Warning,
    string Success);

public static class DesignTokens
{
    public static readonly ThemePalette Dark = new(
        MainBackground: "#101010",
        SidebarBackground: "#141414",
        SecondarySurface: "#191919",
        InputBackground: "#161616",
        HoverSurface: "#222222",
        SelectedSurface: "#292929",
        Border: "#282828",
        PrimaryText: "#EEEEEE",
        SecondaryText: "#999999",
        MutedText: "#666666",
        DefaultAccent: "#528BFF",
        Error: "#E05252",
        Warning: "#D4A64A",
        Success: "#4CAF78");

    public static readonly ThemePalette Light = new(
        MainBackground: "#F6F6F6",
        SidebarBackground: "#ECECEC",
        SecondarySurface: "#FFFFFF",
        InputBackground: "#F1F1F1",
        HoverSurface: "#E4E4E4",
        SelectedSurface: "#D9D9D9",
        Border: "#D4D4D4",
        PrimaryText: "#141414",
        SecondaryText: "#555555",
        MutedText: "#888888",
        DefaultAccent: "#2B66D9",
        Error: "#C93B3B",
        Warning: "#AD7E1C",
        Success: "#2F8B57");

    public static readonly IReadOnlyList<(string Name, string Hex)> AccentPresets =
    [
        ("Cobalt", "#528BFF"),
        ("Slate", "#7A869A"),
        ("Emerald", "#4CAF78"),
        ("Amber", "#D4A64A"),
        ("Crimson", "#E05252"),
        ("Monochrome", "#BBBBBB")
    ];

    public const int GridUnit = 4;
    public const int CornerRadiusSmall = 4;
    public const int CornerRadiusMedium = 6;
    public const int FastAnimationMs = 120;
    public const int StandardAnimationMs = 160;
}
