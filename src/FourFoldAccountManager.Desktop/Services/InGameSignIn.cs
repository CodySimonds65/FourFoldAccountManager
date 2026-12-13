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
    public string ManualReason { get; private set; } = "Check this profile's saved login.";

    internal static bool IsGamePage(string source) =>
        Uri.TryCreate(source, UriKind.Absolute, out var uri) &&
        uri.GetLeftPart(UriPartial.Path) == "https://fourfoldonline.com/WebGL/Desktop/";

    public async Task<bool> TrySubmitAsync(AccountCredentials saved)
    {
        if (string.IsNullOrWhiteSpace(saved.Username) || string.IsNullOrEmpty(saved.Password) ||
            saved.Username.Any(char.IsControl) || saved.Password.Any(char.IsControl))
            return false;

        ManualReason = "The game panel is unavailable.";
        if (view.Parent is not FrameworkElement panel) return false;
        using var viewport = new GameSignInViewport(view, panel);
        var emulatingFocus = false;
        view.PreviewMouseDown += Interrupt;
        view.PreviewKeyDown += Interrupt;
        view.PreviewTouchDown += Interrupt;
        _core.NavigationStarting += Navigating;
        try
        {
            ManualReason = "Could not confirm the in-game login screen.";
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

            if (_interrupted) throw new OperationCanceledException();
            if (_canvas == null) return false;
            // A covered tab may not have keyboard focus. Keep input inside its WebView.
            await SetFocusAsync(true);
            emulatingFocus = true;
            // Unity may render one login frame while it is still switching scenes.
            await Task.Delay(250);
            if (!await WaitForScreenAsync(screen => screen.HasPasswordPrompt)) return false;

            ManualReason = "Could not focus the in-game login fields.";
            await ClickAsync(.558);
            await ClearFieldAsync();
            await TypeAsync(saved.Username);
            await ClickAsync(.620);
            ManualReason = "Could not confirm an empty password field.";
            if (!await WaitForScreenAsync(screen => screen.HasPasswordPrompt)) return false;

            ManualReason = "Could not verify password masking. No password was entered.";
            await TypeAsync("WWWW");
            var masked = await WaitForScreenAsync(screen => screen.HasMaskedProbe);
            await ClearFieldAsync();
            if (!masked || !await WaitForScreenAsync(screen => screen.HasPasswordPrompt)) return false;

            ManualReason = "Check the in-game password field before signing in.";
            await TypeAsync(saved.Password);
            if (!await WaitForScreenAsync(screen => screen.HasPasswordMarks)) return false;
            ManualReason = "The game did not leave the sign-in screen.";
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
            if (_interrupted) ManualReason = "Automatic sign-in paused after input or navigation.";
            return false;
        }
        finally
        {
            view.PreviewMouseDown -= Interrupt;
            view.PreviewKeyDown -= Interrupt;
            view.PreviewTouchDown -= Interrupt;
            try
            {
                if (IsGamePage(_core.Source))
                    await _core.ExecuteScriptAsync("""
                        if (location.origin === 'https://fourfoldonline.com' && location.pathname === '/WebGL/Desktop/')
                            document.querySelector('style#fourfold-account-manager-scaling[media="not all"]')?.removeAttribute('media');
                        """);
            }
            catch (Exception) { /* The game may have closed during launch. */ }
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

    internal sealed record CanvasBounds(double X, double Y, double Width, double Height, double PageWidth, double PageHeight)
    {
        public Int32Rect ToPixels(int pixelWidth, int pixelHeight)
        {
            var scaleX = pixelWidth / PageWidth;
            var scaleY = pixelHeight / PageHeight;
            // innerWidth/Height are integer CSS pixels. A fractional canvas edge can round
            // one physical pixel past the screenshot, which makes WPF CopyPixels throw.
            var left = Math.Clamp((int)Math.Round(X * scaleX), 0, pixelWidth);
            var top = Math.Clamp((int)Math.Round(Y * scaleY), 0, pixelHeight);
            var right = Math.Clamp((int)Math.Round((X + Width) * scaleX), left, pixelWidth);
            var bottom = Math.Clamp((int)Math.Round((Y + Height) * scaleY), top, pixelHeight);
            return new Int32Rect(left, top, right - left, bottom - top);
        }
    }

    private async Task<CanvasBounds?> GetCanvasAsync(bool requireFocus = false)
    {
        var json = await _core.ExecuteScriptAsync($$"""
            (() => {
                if (location.origin !== 'https://fourfoldonline.com' || location.pathname !== '/WebGL/Desktop/') return null;
                const canvas = document.querySelector('canvas#unity-canvas');
                if (!canvas || ({{(requireFocus ? "true" : "false")}} && document.activeElement !== canvas)) return null;
                // Suspend only the manager's per-profile size override until sign-in finishes.
                const scaling = document.querySelector('style#fourfold-account-manager-scaling');
                if (scaling && scaling.media !== 'not all') scaling.media = 'not all';
                const {x, y, width, height} = canvas.getBoundingClientRect();
                if (width <= 0 || height <= 0 || x < -0.5 || y < -0.5 ||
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
        return new GameLoginScreen(frame, canvas.ToPixels(frame.PixelWidth, frame.PixelHeight));
    }

    private async Task<GameLoginScreen> ReadScreenAsync()
    {
        await CheckTargetAsync();
        return await CaptureAsync(_canvas!);
    }

    private async Task<bool> WaitForScreenAsync(Func<GameLoginScreen, bool> ready)
    {
        // Wait for Unity to repaint a slow tab without retyping or resubmitting anything.
        for (var attempt = 0; attempt < 6; attempt++)
        {
            if (ready(await ReadScreenAsync())) return true;
            await Task.Delay(120);
        }
        return false;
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
