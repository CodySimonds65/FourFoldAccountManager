using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using FourFoldAccountManager.Core.Quests;
using Microsoft.Web.WebView2.Wpf;

namespace FourFoldAccountManager.Desktop.Views;

// Sibling of the composition control. Only the manager draws here, and clicks always go through to the game.
internal sealed class GuideMarkerLayer : FrameworkElement
{
    // Outer edge of the bright rune in the client's 76 x 66 portal tile. Keep the outline
    // steady as particles and the translucent light column pulse above it.
    private static readonly Geometry PortalRune = CreateRune();

    private static Geometry CreateRune()
    {
        var rune = Geometry.Parse("""
            M 38,18 Q 41,18 44,24 L 54,26 Q 65,22 64,30 L 65,36
            Q 76,35 76,42 Q 76,49 64,49 L 63,52 Q 66,61 55,58
            L 44,60 Q 42,66 38,66 Q 34,66 32,60 L 21,58
            Q 10,61 13,52 L 12,49 Q 0,49 0,42 Q 0,35 11,36
            L 12,30 Q 11,22 22,26 L 32,24 Q 35,18 38,18 Z
            """);
        rune.Freeze();
        return rune;
    }

    // The canvas can be smaller than its panel, even in fill mode. Fractions of the browser viewport
    // keep CSS pixels, WPF units, monitor scaling and WebView zoom out of the coordinate conversion.
    private const string CanvasBounds = """
        (() => {
          if (location.origin !== 'https://fourfoldonline.com') return null;
          const canvas = document.querySelector('#unity-canvas');
          if (!canvas?.checkVisibility({visibilityProperty:true, opacityProperty:true})) return null;
          const r = canvas.getBoundingClientRect();
          return [r.left / innerWidth, r.top / innerHeight, r.width / innerWidth, r.height / innerHeight];
        })()
        """;

    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(1) };
    private WebView2CompositionControl? _view;
    private QuestMarker? _marker;
    private Rect _canvas = Rect.Empty;
    private bool _reading;

    public GuideMarkerLayer()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        _refresh.Tick += (_, _) => ReadBounds();
        IsVisibleChanged += (_, _) => UpdateTracking();
        SizeChanged += (_, _) => ReadBounds();
    }

    public void Show(WebView2CompositionControl? view, QuestMarker? marker)
    {
        _view = marker is null ? null : view;
        _marker = marker;
        UpdateTracking();
    }

    private void UpdateTracking()
    {
        _refresh.IsEnabled = IsVisible && _view is not null && _marker is not null;
        _canvas = Rect.Empty;
        InvalidateVisual();
        ReadBounds();
    }

    private async void ReadBounds()
    {
        if (!_refresh.IsEnabled || _reading || _view is not { } view) return;
        _reading = true;
        var bounds = Rect.Empty;
        try
        {
            if (view.CoreWebView2 is { } core)
                bounds = ParseBounds(await core.ExecuteScriptAsync(CanvasBounds));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException
                                   or JsonException or OperationCanceledException)
        {
            // A reload or a closed browser can interrupt the measurement. Hide until a valid read.
        }
        finally
        {
            _reading = false;
        }
        if (_view != view || !_refresh.IsEnabled || bounds == _canvas) return;
        _canvas = bounds;
        InvalidateVisual();
    }

    internal static Rect ParseBounds(string json)
    {
        var values = JsonSerializer.Deserialize<double[]?>(json);
        return values is [>= -1 and < 1, >= -1 and < 1, > 0 and <= 2, > 0 and <= 2]
            ? new Rect(values[0], values[1], values[2], values[3]) : Rect.Empty;
    }

    internal static Point? Project(QuestMarker marker, Rect canvas, Size size)
    {
        if (canvas.IsEmpty || size.Width <= 0 || size.Height <= 0) return null;
        var x = canvas.X + marker.X * canvas.Width;
        var y = canvas.Y + marker.Y * canvas.Height;
        return x is >= 0 and <= 1 && y is >= 0 and <= 1 ? new Point(x * size.Width, y * size.Height) : null;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_marker is not { } marker || Project(marker, _canvas, RenderSize) is not { } point) return;
        DrawMarker(dc, marker, point, RenderSize, VisualTreeHelper.GetDpi(this).PixelsPerDip,
            new Size(_canvas.Width * RenderSize.Width, _canvas.Height * RenderSize.Height));
    }

    // Contours share the same map coordinates as the anchor. Scale with the game canvas, including
    // non-uniform stretch, independently of the panel's letterboxing and the monitor's DPI.
    internal static Geometry Outline(QuestMarker marker, Point anchor, Size canvas)
    {
        Point ProjectLocal(QuestPoint p) => new(anchor.X + (p.X - marker.X) * canvas.Width,
            anchor.Y + (p.Y - marker.Y) * canvas.Height);

        if (marker.Outline is { Length: >= 3 } vertices)
        {
            var path = new StreamGeometry();
            using (var context = path.Open())
            {
                context.BeginFigure(ProjectLocal(vertices[0]), true, true);
                for (var i = 1; i < vertices.Length; i++)
                    context.LineTo(ProjectLocal(vertices[i]), true, true);
            }
            return path;
        }

        if (marker.Kind is QuestMarkerKind.Npc or QuestMarkerKind.Return)
            return new EllipseGeometry(anchor, canvas.Width * .026, canvas.Height * .07);

        // The portal uses 32 sprite pixels per world unit at 70% scale on a 25.6 x 14.4 map.
        var sx = canvas.Width * .7 / (32 * 25.6);
        var sy = canvas.Height * .7 / (32 * 14.4);
        Geometry? gate = null;
        foreach (var tile in marker.Tiles ?? [new QuestPoint(marker.X, marker.Y)])
        {
            var center = ProjectLocal(tile);
            var part = PortalRune.Clone();
            part.Transform = new MatrixTransform(sx, 0, 0, sy, center.X - 38 * sx, center.Y - 33 * sy);
            gate = gate is null ? part : Geometry.Combine(gate, part, GeometryCombineMode.Union, null);
        }
        return gate ?? Geometry.Empty;
    }

    internal static void DrawMarker(DrawingContext dc, QuestMarker marker, Point point, Size size, double dpi, Size canvas)
    {
        var accent = marker.Kind switch
        {
            QuestMarkerKind.Dungeon => Color.FromRgb(255, 210, 60),
            QuestMarkerKind.Return => Color.FromRgb(83, 240, 154),
            _ => Color.FromRgb(51, 175, 255)
        };
        var ink = new SolidColorBrush(Color.FromArgb(235, 8, 21, 36));
        var stroke = new SolidColorBrush(accent);
        var shape = Outline(marker, point, canvas);
        var weight = Math.Clamp(canvas.Height / 240, 1.4, 3);
        var glow = new SolidColorBrush(accent) { Opacity = .3 };
        dc.DrawGeometry(null, new Pen(glow, weight + 5) { LineJoin = PenLineJoin.Round }, shape);
        dc.DrawGeometry(null, new Pen(ink, weight + 1.6) { LineJoin = PenLineJoin.Round }, shape);
        dc.DrawGeometry(null, new Pen(stroke, weight) { LineJoin = PenLineJoin.Round }, shape);

        if (size.Width < 96 || size.Height < 70) return;
        var text = new FormattedText(marker.Label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI Semibold"), 12, Brushes.White, dpi)
        {
            MaxTextWidth = Math.Min(190, size.Width - 26),
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis
        };
        var width = Math.Min(text.Width + 16, size.Width - 8);
        var height = text.Height + 6;
        var left = Math.Clamp(point.X - width / 2, 4, size.Width - width - 4);
        var above = shape.Bounds.Top - height - 6;
        var top = above >= 4 ? above : Math.Min(shape.Bounds.Bottom + 6, size.Height - height - 4);
        dc.DrawRoundedRectangle(ink, new Pen(stroke, 1.5), new Rect(left, top, width, height), 6, 6);
        dc.DrawText(text, new Point(left + 8, top + 3));
    }
}
