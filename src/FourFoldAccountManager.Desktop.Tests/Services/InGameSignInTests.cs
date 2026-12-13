using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FourFoldAccountManager.Desktop.Services;
using Xunit;

namespace FourFoldAccountManager.Desktop.Tests.Services;

public sealed class InGameSignInTests
{
    [Fact]
    public void FractionalDesktopScaleKeepsLetterboxedCanvasInsideTheCapturedFrame()
    {
        // At 150% scaling WebView2 rounds innerWidth down, but the canvas CSS width is fractional.
        var canvas = new InGameSignIn.CanvasBounds(0, 20.416667938232422, 957.3333740234375, 538.5, 957, 579);
        var rect = canvas.ToPixels(1436, 869);
        Assert.Equal(new Int32Rect(0, 31, 1436, 808), rect);
        var frame = BitmapSource.Create(1436, 869, 96, 96, PixelFormats.Bgr32, null, new int[1436 * 869], 1436 * 4);
        Assert.False(new GameLoginScreen(frame, rect).HasLoginForm);
    }

    [Fact]
    public void RoundsEachEdgeSeparatelyForAnInsetCanvas()
    {
        var canvas = new InGameSignIn.CanvasBounds(10.25, 20.25, 700.25, 400.25, 900, 500);
        Assert.Equal(new Int32Rect(15, 30, 1051, 601), canvas.ToPixels(1350, 750));
    }

    [Theory]
    [InlineData("https://fourfoldonline.com/WebGL/Desktop/", true)]
    [InlineData("https://fourfoldonline.com/WebGL/Desktop/?v=1", true)]
    [InlineData("https://fourfoldonline.com/play.php", false)]
    [InlineData("https://fourfoldonline.com/WebGL/Desktop/other", false)]
    [InlineData("https://other.example/WebGL/Desktop/", false)]
    [InlineData("https://fourfoldonline.com.other.example/WebGL/Desktop/", false)]
    [InlineData("https://user@fourfoldonline.com/WebGL/Desktop/", false)]
    [InlineData("http://fourfoldonline.com/WebGL/Desktop/", false)]
    [InlineData("https://fourfoldonline.com:8443/WebGL/Desktop/", false)]
    [InlineData("about:blank", false)]
    public void OnlyDesktopGameIsEligible(string url, bool expected) =>
        Assert.Equal(expected, InGameSignIn.IsGamePage(url));

    [Theory]
    [InlineData(945, 532, 0, 35)]
    [InlineData(960, 602, 0, 0)]
    [InlineData(640, 360, 80, 100)]
    [InlineData(1920, 1080, 0, 0)]
    public void ChecksThePromptAndMaskedInputInsideTheCanvas(int width, int height, int x, int y)
    {
        var canvas = new Int32Rect(x, y, width, height);
        var prompt = Render(canvas, "prompt");
        Assert.True(prompt.HasPasswordPrompt);
        Assert.False(prompt.HasMaskedProbe);
        Assert.False(prompt.HasPasswordMarks);

        var probe = Render(canvas, "masked");
        Assert.False(probe.HasPasswordPrompt);
        Assert.True(probe.HasMaskedProbe);
        Assert.True(probe.HasPasswordMarks);
    }

    [Fact]
    public void RejectsMissingControlsVisibleProbeAndPartiallyEnteredPassword()
    {
        var canvas = new Int32Rect(0, 0, 960, 540);
        Assert.False(Render(canvas, "prompt", button: false).HasPasswordPrompt);
        Assert.False(Render(canvas, "prompt", remember: false).HasPasswordPrompt);
        Assert.False(Render(canvas, "visible").HasMaskedProbe);
        Assert.False(Render(canvas, "partial").HasPasswordPrompt);
        Assert.False(Render(canvas, "filled").HasPasswordPrompt);
        Assert.False(Render(canvas, "empty").HasPasswordMarks);
    }

    // Synthetic blocks only. No screenshots of accounts or game assets in the test suite.
    private static GameLoginScreen Render(Int32Rect canvas, string field, bool button = true, bool remember = true)
    {
        var width = canvas.X * 2 + canvas.Width;
        var height = canvas.Y * 2 + canvas.Height;
        var pixels = new int[width * height];

        void Paint(double x, double y, double right, double bottom, int color = 0xffffff)
        {
            var start = canvas.X + (int)(canvas.Width * x);
            var end = canvas.X + (int)(canvas.Width * right);
            for (var row = (int)(canvas.Height * y); row < (int)(canvas.Height * bottom); row++)
                Array.Fill(pixels, color, (canvas.Y + row) * width + start, end - start);
        }

        if (button)
        {
            Paint(.386, .715, .614, .775, 0x03ceff);
            Paint(.467, .735, .533, .755);
        }
        if (remember) Paint(.405, .673, .467, .686);
        switch (field)
        {
            case "prompt": Paint(.392, .611, .474, .630); break;
            case "masked": Paint(.392, .611, .418, .622); break;
            case "visible": Paint(.392, .611, .448, .630); break;
            case "partial": Paint(.392, .611, .400, .622); break;
            case "filled": Paint(.392, .611, .474, .622); break;
        }

        var frame = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
        return new GameLoginScreen(frame, canvas);
    }
}
