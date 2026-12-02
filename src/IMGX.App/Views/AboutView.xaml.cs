using IMGX.Core.Interfaces;
using Microsoft.UI.Xaml.Controls;

namespace IMGX.App.Views;

public sealed partial class AboutView : UserControl
{
    public AboutView(IExternalToolLocator tools)
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            VersionsText.Text =
                $"IMGX:        1.0.0\n" +
                $"Runtime:     .NET {Environment.Version}\n" +
                $"ExifTool:    {tools.ExifToolVersion ?? "Not detected"}\n" +
                $"FFprobe:     {tools.FfprobeVersion ?? "Not detected"}\n" +
                $"OpenXML SDK: 3.5.1\n" +
                $"PdfPig:      0.1.16\n" +
                $"SkiaSharp:   4.159.0";
        };
    }
}
