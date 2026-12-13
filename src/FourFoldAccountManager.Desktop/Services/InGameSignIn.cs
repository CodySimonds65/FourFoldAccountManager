using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace FourFoldAccountManager.Desktop.Services;

/// <summary>One explicit launch, one WebView, at most one in-game submission.</summary>
internal sealed class InGameSignIn(WebView2CompositionControl view)
{
    private readonly CoreWebView2 _core = view.CoreWebView2;
    private CanvasBounds? _canvas;
    private bool _interrupted;

    internal static bool IsGamePage(string source) =>
        Uri.TryCreate(source, UriKind.Absolute, out var uri) &&
        uri.GetLeftPart(UriPartial.Path) == "https://fourfoldonline.com/WebGL/Desktop/";

    public async Task<bool> TrySubmitAsync(AccountCredentials saved)
    {
        if (string.IsNullOrWhiteSpace(saved.Username) || string.IsNullOrEmpty(saved.Password) ||
            saved.Username.Any(char.IsControl) || saved.Password.Any(char.IsControl))
            return false;

        var emulatingFocus = false;
        view.PreviewMouseDown += Interrupt;
        view.PreviewKeyDown += Interrupt;
        view.PreviewTouchDown += Interrupt;
        _core.NavigationStarting += Navigating;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            while (!timeout.IsCancellationRequested && !_interrupted)
            {
                await Task.Delay(500);
                if (!IsGamePage(_core.Source)) continue;
                var canvas = await GetCanvasAsync();
                if (canvas == null || !(await CaptureAsync(canvas)).HasPasswordPrompt) continue;
                _canvas = canvas;
                break;
            }

            if (_canvas == null || _interrupted) return false;
            // A covered tab may not have keyboard focus. Keep input inside its WebView.
            await SetFocusAsync(true);
            emulatingFocus = true;
            if (!(await ReadScreenAsync()).HasPasswordPrompt) return false;

            await ClickAsync(.558);
            await ClearFieldAsync();
            await TypeAsync(saved.Username);
            await ClickAsync(.620);
            if (!(await ReadScreenAsync()).HasPasswordPrompt) return false;

            await TypeAsync("WWWW");
            var masked = (await ReadScreenAsync()).HasMaskedProbe;
            await ClearFieldAsync();
            if (!masked || !(await ReadScreenAsync()).HasPasswordPrompt) return false;

            await TypeAsync(saved.Password);
            if (!(await ReadScreenAsync()).HasPasswordMarks) return false;
            await ClickAsync(.744);

            // Move the pointer off the button and ignore a single transitional frame.
            await InputAsync("Input.dispatchMouseEvent", new { type = "mouseMoved", x = 1, y = 1 });
            var missing = 0;
            for (var i = 0; i < 10; i++)
            {
                await Task.Delay(500);
                missing = (await ReadScreenAsync()).HasLoginForm ? 0 : missing + 1;
                if (missing == 2) return true;
            }
            return false;
        }
        catch (Exception)
        {
            // Never surface browser input or exception details in the UI or logs.
            return false;
        }
        finally
        {
            view.PreviewMouseDown -= Interrupt;
            view.PreviewKeyDown -= Interrupt;
            view.PreviewTouchDown -= Interrupt;
            try
            {
                _core.NavigationStarting -= Navigating;
                if (emulatingFocus) await SetFocusAsync(false);
            }
            catch (Exception) { /* View closed during launch. */ }
        }
    }

    private void Interrupt(object? sender, RoutedEventArgs e) => _interrupted = true;
    private void Navigating(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (_canvas != null) _interrupted = true;
    }

    private Task<string> SetFocusAsync(bool enabled) =>
        _core.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled", JsonSerializer.Serialize(new { enabled }));

    private sealed record CanvasBounds(double X, double Y, double Width, double Height, double PageWidth, double PageHeight);

    private async Task<CanvasBounds?> GetCanvasAsync(bool requireFocus = false)
    {
        var json = await _core.ExecuteScriptAsync($$"""
            (() => {
                if (location.origin !== 'https://fourfoldonline.com' || location.pathname !== '/WebGL/Desktop/') return null;
                const canvas = document.querySelector('canvas#unity-canvas');
                if (!canvas || ({{(requireFocus ? "true" : "false")}} && document.activeElement !== canvas)) return null;
                const {x, y, width, height} = canvas.getBoundingClientRect();
                if (width < 320 || height < 180 || x < 0 || y < 0 ||
                    x + width > innerWidth + 0.5 || y + height > innerHeight + 0.5) return null;
                for (const row of [0.558, 0.620, 0.744])
                    if (document.elementFromPoint(x + width / 2, y + height * row) !== canvas) return null;
                return {X:x, Y:y, Width:width, Height:height, PageWidth:innerWidth, PageHeight:innerHeight};
            })()
            """);
        return JsonSerializer.Deserialize<CanvasBounds>(json);
    }

    private async Task<GameLoginScreen> CaptureAsync(CanvasBounds canvas)
    {
        using var stream = new MemoryStream();
        await _core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
        stream.Position = 0;
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var scaleX = frame.PixelWidth / canvas.PageWidth;
        var scaleY = frame.PixelHeight / canvas.PageHeight;
        return new GameLoginScreen(frame, new Int32Rect((int)Math.Round(canvas.X * scaleX),
            (int)Math.Round(canvas.Y * scaleY), (int)Math.Round(canvas.Width * scaleX),
            (int)Math.Round(canvas.Height * scaleY)));
    }

    private async Task<GameLoginScreen> ReadScreenAsync()
    {
        await CheckTargetAsync();
        return await CaptureAsync(_canvas!);
    }

    private async Task CheckTargetAsync(bool requireFocus = false)
    {
        if (_interrupted || _canvas == null || _canvas != await GetCanvasAsync(requireFocus))
            throw new OperationCanceledException();
    }

    private Task<string> InputAsync(string method, object parameters)
    {
        if (_interrupted || !IsGamePage(_core.Source)) throw new OperationCanceledException();
        return _core.CallDevToolsProtocolMethodAsync(method, JsonSerializer.Serialize(parameters));
    }

    private async Task ClickAsync(double row)
    {
        await CheckTargetAsync();
        var x = _canvas!.X + _canvas.Width / 2;
        var y = _canvas.Y + _canvas.Height * row;
        foreach (var type in new[] { "mouseMoved", "mousePressed", "mouseReleased" })
        {
            await InputAsync("Input.dispatchMouseEvent", new
            {
                type, x, y, button = "left", buttons = type == "mousePressed" ? 1 : 0, clickCount = 1
            });
            await Task.Delay(80);
        }
    }

    private async Task ClearFieldAsync()
    {
        await CheckTargetAsync(requireFocus: true);
        foreach (var type in new[] { "rawKeyDown", "keyUp" })
            await InputAsync("Input.dispatchKeyEvent", new { type, key = "a", code = "KeyA", modifiers = 2, windowsVirtualKeyCode = 65 });
        await Task.Delay(80);
        foreach (var type in new[] { "rawKeyDown", "keyUp" })
            await InputAsync("Input.dispatchKeyEvent", new { type, key = "Backspace", code = "Backspace", windowsVirtualKeyCode = 8 });
        await Task.Delay(150);
    }

    private async Task TypeAsync(string text)
    {
        await CheckTargetAsync(requireFocus: true);
        foreach (var character in text.EnumerateRunes())
            await InputAsync("Input.dispatchKeyEvent", new { type = "char", text = character.ToString() });
        await Task.Delay(180);
    }
}
