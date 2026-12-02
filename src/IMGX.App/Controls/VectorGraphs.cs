using IMGX.App.Services;
using IMGX.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace IMGX.App.Controls;

public sealed class ContentBreakdownBar : Grid
{
    public ContentBreakdownBar()
    {
        Height = 14;
        CornerRadius = new CornerRadius(3);
    }

    public void SetSegments(IReadOnlyList<ContentBreakdownSegment> segments, ThemeService theme)
    {
        Children.Clear();
        ColumnDefinitions.Clear();

        if (segments.Count == 0)
        {
            Background = theme.GetBreakdownBrush("Unclassified");
            return;
        }

        int col = 0;
        foreach (var seg in segments.Where(s => s.ByteCount > 0))
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.5, seg.Percentage), GridUnitType.Star) });
            var rect = new Border
            {
                Background = theme.GetBreakdownBrush(seg.ColorKey),
                Margin = new Thickness(col == 0 ? 0 : 1, 0, 0, 0)
            };
            ToolTipService.SetToolTip(rect, $"{seg.Label}: {seg.ByteCount:N0} bytes ({seg.Percentage:F1}%)");
            SetColumn(rect, col++);
            Children.Add(rect);
        }
    }
}

public sealed class FileByteMapBar : Canvas
{
    private IReadOnlyList<StructureNode> _nodes = [];
    private long _totalBytes;
    private ThemeService? _theme;

    public event Action<StructureNode>? NodeClicked;

    public FileByteMapBar()
    {
        Height = 28;
        SizeChanged += (_, _) => Redraw();
    }

    public void Render(IReadOnlyList<StructureNode> nodes, long totalBytes, ThemeService theme)
    {
        _nodes = nodes;
        _totalBytes = Math.Max(1, totalBytes);
        _theme = theme;
        Redraw();
    }

    private void Redraw()
    {
        Children.Clear();
        if (_theme is null || ActualWidth <= 2 || _nodes.Count == 0) return;

        var bg = new Rectangle
        {
            Width = ActualWidth,
            Height = ActualHeight,
            Fill = _theme.GetBrush(_theme.CurrentPalette.InputBackground),
            Stroke = _theme.GetBrush(_theme.CurrentPalette.Border),
            StrokeThickness = 1
        };
        Children.Add(bg);

        foreach (var n in _nodes)
        {
            double x = n.StartOffset / (double)_totalBytes * ActualWidth;
            double w = Math.Max(2, n.Length / (double)_totalBytes * ActualWidth);
            if (x >= ActualWidth) continue;
            if (x + w > ActualWidth) w = ActualWidth - x;

            var rect = new Rectangle
            {
                Width = w,
                Height = ActualHeight - 2,
                Fill = _theme.GetBreakdownBrush(n.ColorKey)
            };
            SetLeft(rect, x);
            SetTop(rect, 1);
            ToolTipService.SetToolTip(rect, $"{n.Name}\n0x{n.StartOffset:X} ({n.Length:N0} B)");
            rect.PointerPressed += (_, _) => NodeClicked?.Invoke(n);
            Children.Add(rect);
        }
    }
}

public sealed class EntropyGraphControl : Canvas
{
    private IReadOnlyList<EntropyWindowPoint> _points = [];
    private ThemeService? _theme;
    private double _zoomStart = 0.0;
    private double _zoomEnd = 1.0;

    public event Action<long>? OffsetSelected;

    public EntropyGraphControl()
    {
        Height = 180;
        SizeChanged += (_, _) => Redraw();
        PointerPressed += OnCanvasPointerPressed;
    }

    public void Render(IReadOnlyList<EntropyWindowPoint> points, ThemeService theme, double zoomStart = 0.0, double zoomEnd = 1.0)
    {
        _points = points;
        _theme = theme;
        _zoomStart = Math.Clamp(zoomStart, 0, 0.98);
        _zoomEnd = Math.Clamp(zoomEnd, _zoomStart + 0.02, 1.0);
        Redraw();
    }

    private void OnCanvasPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_points.Count == 0 || ActualWidth <= 0) return;
        var pt = e.GetCurrentPoint(this).Position;
        double rel = Math.Clamp(pt.X / ActualWidth, 0, 1);
        var visible = GetVisibleSlice();
        if (visible.Count == 0) return;
        int idx = Math.Clamp((int)(rel * (visible.Count - 1)), 0, visible.Count - 1);
        OffsetSelected?.Invoke(visible[idx].Offset);
    }

    private IReadOnlyList<EntropyWindowPoint> GetVisibleSlice()
    {
        if (_points.Count == 0) return [];
        int s = Math.Clamp((int)(_zoomStart * _points.Count), 0, _points.Count - 1);
        int e = Math.Clamp((int)(_zoomEnd * _points.Count), s + 1, _points.Count);
        return _points.Skip(s).Take(e - s).ToList();
    }

    private void Redraw()
    {
        Children.Clear();
        if (_theme is null || ActualWidth <= 4 || ActualHeight <= 4) return;

        double w = ActualWidth;
        double h = ActualHeight;

        Children.Add(new Rectangle
        {
            Width = w,
            Height = h,
            Fill = _theme.GetBrush(_theme.CurrentPalette.InputBackground),
            Stroke = _theme.GetBrush(_theme.CurrentPalette.Border),
            StrokeThickness = 1
        });

        // Horizontal reference lines (2, 4, 6, 7.5 bits)
        var gridBrush = _theme.GetBrush(_theme.CurrentPalette.Border);
        foreach (double level in new[] { 2.0, 4.0, 6.0, 7.5 })
        {
            double gy = h - (level / 8.0 * (h - 12)) - 6;
            Children.Add(new Line { X1 = 0, X2 = w, Y1 = gy, Y2 = gy, Stroke = gridBrush, StrokeThickness = 1 });
        }

        var visible = GetVisibleSlice();
        if (visible.Count < 2) return;

        var poly = new Polyline
        {
            Stroke = new SolidColorBrush(_theme.AccentColor),
            StrokeThickness = 1.5
        };

        for (int i = 0; i < visible.Count; i++)
        {
            double px = i / (double)(visible.Count - 1) * (w - 4) + 2;
            double py = h - (Math.Clamp(visible[i].Entropy, 0, 8) / 8.0 * (h - 12)) - 6;
            poly.Points.Add(new Point(px, py));
        }

        Children.Add(poly);
    }
}

public sealed class HistogramGraphControl : Canvas
{
    private double[] _bins = [];
    private string _hexColor = "#528BFF";
    private ThemeService? _theme;

    public HistogramGraphControl()
    {
        Height = 96;
        SizeChanged += (_, _) => Redraw();
    }

    public void Render(int[] counts, string hexColor, ThemeService theme)
    {
        _bins = counts.Select(c => (double)c).ToArray();
        _hexColor = hexColor;
        _theme = theme;
        Redraw();
    }

    public void Render(long[] counts, string hexColor, ThemeService theme)
    {
        _bins = counts.Select(c => (double)c).ToArray();
        _hexColor = hexColor;
        _theme = theme;
        Redraw();
    }

    private void Redraw()
    {
        Children.Clear();
        if (_theme is null || ActualWidth <= 4 || ActualHeight <= 4 || _bins.Length == 0) return;

        Children.Add(new Rectangle
        {
            Width = ActualWidth,
            Height = ActualHeight,
            Fill = _theme.GetBrush(_theme.CurrentPalette.InputBackground),
            Stroke = _theme.GetBrush(_theme.CurrentPalette.Border),
            StrokeThickness = 1
        });

        double max = _bins.Max();
        if (max <= 0) return;

        var barBrush = _theme.GetBrush(_hexColor);
        double barW = Math.Max(1.0, (ActualWidth - 4) / _bins.Length);
        for (int i = 0; i < _bins.Length; i++)
        {
            double bh = _bins[i] / max * (ActualHeight - 8);
            if (bh < 0.5) continue;
            var rect = new Rectangle { Width = Math.Max(1, barW - 0.3), Height = bh, Fill = barBrush };
            SetLeft(rect, 2 + i * barW);
            SetTop(rect, ActualHeight - 4 - bh);
            Children.Add(rect);
        }
    }
}

public sealed class WaveformGraphControl : Canvas
{
    private float[] _peaks = [];
    private ThemeService? _theme;

    public WaveformGraphControl()
    {
        Height = 92;
        SizeChanged += (_, _) => Redraw();
    }

    public void Render(float[] peaks, ThemeService theme)
    {
        _peaks = peaks;
        _theme = theme;
        Redraw();
    }

    private void Redraw()
    {
        Children.Clear();
        if (_theme is null || ActualWidth <= 4 || ActualHeight <= 4) return;

        Children.Add(new Rectangle
        {
            Width = ActualWidth,
            Height = ActualHeight,
            Fill = _theme.GetBrush(_theme.CurrentPalette.InputBackground),
            Stroke = _theme.GetBrush(_theme.CurrentPalette.Border),
            StrokeThickness = 1
        });

        double mid = ActualHeight / 2.0;
        Children.Add(new Line { X1 = 0, X2 = ActualWidth, Y1 = mid, Y2 = mid, Stroke = _theme.GetBrush(_theme.CurrentPalette.Border), StrokeThickness = 1 });

        if (_peaks.Length == 0) return;
        var brush = new SolidColorBrush(_theme.AccentColor);
        double step = (ActualWidth - 8) / _peaks.Length;
        for (int i = 0; i < _peaks.Length; i++)
        {
            double barH = Math.Max(2, _peaks[i] * (ActualHeight - 12));
            var r = new Rectangle { Width = Math.Max(1.5, step - 1.5), Height = barH, Fill = brush };
            SetLeft(r, 4 + i * step);
            SetTop(r, mid - barH / 2.0);
            Children.Add(r);
        }
    }
}

public sealed class OfflineCoordinateCanvas : Canvas
{
    private double _lat;
    private double _lon;
    private ThemeService? _theme;

    public OfflineCoordinateCanvas()
    {
        SizeChanged += (_, _) => Redraw();
    }

    public void Render(double lat, double lon, ThemeService theme)
    {
        _lat = lat;
        _lon = lon;
        _theme = theme;
        Redraw();
    }

    private void Redraw()
    {
        Children.Clear();
        if (_theme is null || ActualWidth <= 10 || ActualHeight <= 10) return;

        double w = ActualWidth, h = ActualHeight;
        Children.Add(new Rectangle
        {
            Width = w,
            Height = h,
            Fill = _theme.GetBrush(_theme.CurrentPalette.InputBackground),
            Stroke = _theme.GetBrush(_theme.CurrentPalette.Border),
            StrokeThickness = 1
        });

        var gridBrush = _theme.GetBrush(_theme.CurrentPalette.Border);
        for (int lon = -150; lon <= 150; lon += 30)
        {
            double x = (lon + 180.0) / 360.0 * w;
            Children.Add(new Line { X1 = x, X2 = x, Y1 = 0, Y2 = h, Stroke = gridBrush, StrokeThickness = lon == 0 ? 1.5 : 1 });
        }
        for (int lat = -60; lat <= 60; lat += 30)
        {
            double y = (90.0 - lat) / 180.0 * h;
            Children.Add(new Line { X1 = 0, X2 = w, Y1 = y, Y2 = y, Stroke = gridBrush, StrokeThickness = lat == 0 ? 1.5 : 1 });
        }

        double mx = Math.Clamp((_lon + 180.0) / 360.0 * w, 6, w - 6);
        double my = Math.Clamp((90.0 - _lat) / 180.0 * h, 6, h - 6);

        var accent = new SolidColorBrush(_theme.AccentColor);
        Children.Add(new Line { X1 = mx, X2 = mx, Y1 = 0, Y2 = h, Stroke = accent, StrokeThickness = 1 });
        Children.Add(new Line { X1 = 0, X2 = w, Y1 = my, Y2 = my, Stroke = accent, StrokeThickness = 1 });

        var marker = new Rectangle
        {
            Width = 10,
            Height = 10,
            Fill = accent,
            Stroke = _theme.GetBrush(_theme.CurrentPalette.PrimaryText),
            StrokeThickness = 1.5
        };
        SetLeft(marker, mx - 5);
        SetTop(marker, my - 5);
        Children.Add(marker);
    }
}
