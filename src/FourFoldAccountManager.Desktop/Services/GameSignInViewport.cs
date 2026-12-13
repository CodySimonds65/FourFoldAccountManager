using System.Windows;
using System.Windows.Media;

namespace FourFoldAccountManager.Desktop.Services;

// WebView2 captures the browser surface before WPF scales it into the panel.
// Keep the login controls readable even in a narrow grid cell or a covered tab.
internal sealed class GameSignInViewport : IDisposable
{
    private const double Width = 960;
    private const double Height = 540;
    private readonly FrameworkElement _view;
    private readonly FrameworkElement _panel;
    private readonly Size _previousSize;
    private readonly Transform _previousTransform;

    public GameSignInViewport(FrameworkElement view, FrameworkElement panel)
    {
        _view = view;
        _panel = panel;
        _previousSize = new Size(view.Width, view.Height);
        _previousTransform = view.LayoutTransform;
        view.Width = Width;
        view.Height = Height;
        FitToPanel();
        panel.SizeChanged += PanelSizeChanged;
    }

    private void PanelSizeChanged(object sender, SizeChangedEventArgs e) => FitToPanel();

    private void FitToPanel()
    {
        var scale = Math.Min(_panel.ActualWidth / Width, _panel.ActualHeight / Height);
        if (scale > 0)
            _view.LayoutTransform = new ScaleTransform(scale, scale);
    }

    public void Dispose()
    {
        _panel.SizeChanged -= PanelSizeChanged;
        _view.LayoutTransform = _previousTransform;
        _view.Width = _previousSize.Width;
        _view.Height = _previousSize.Height;
    }
}
