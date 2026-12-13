using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FourFoldAccountManager.Desktop.Services;

// The desktop WebGL login is drawn inside the canvas, including the text fields.
// Measure the form relative to the canvas, independently of letterboxing, DPI and panel size.
internal sealed class GameLoginScreen
{
    private readonly byte[] _pixels;
    private readonly int _width;
    private readonly int _height;
    private readonly int _stride;
    private readonly int _top;

    public GameLoginScreen(BitmapSource frame, Int32Rect canvas)
    {
        // A resize can leave a stale thumbnail in the capture buffer for one frame.
        // Only evaluate the markers when they span enough physical pixels.
        if (canvas.Width < 320 || canvas.Height < 180)
        {
            _pixels = [];
            return;
        }

        if (frame.Format != PixelFormats.Bgra32 && frame.Format != PixelFormats.Bgr32)
            frame = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);

        _width = canvas.Width;
        _height = canvas.Height;
        _stride = _width * 4;
        _top = (int)(_height * .50);
        var region = new Int32Rect(canvas.X, canvas.Y + _top, _width, (int)(_height * .30));
        _pixels = new byte[_stride * region.Height];
        frame.CopyPixels(region, _pixels, _stride, 0);
    }

    // Cyan button on both sides, bright centered LOGIN text and the REMEMBER label.
    public bool HasLoginForm =>
        _pixels.Length != 0 &&
        Coverage(.398, .728, .454, .759, cyan: true) > .85 &&
        Coverage(.546, .728, .602, .759, cyan: true) > .85 &&
        Coverage(.466, .730, .534, .757) > .20 &&
        Coverage(.405, .667, .467, .691) > .12;

    // The PASSWORD placeholder spans both regions. Don't overwrite a password already being entered.
    public bool HasPasswordPrompt => HasLoginForm &&
        Coverage(.393, .608, .428, .632) > .20 &&
        Coverage(.435, .608, .472, .632) > .20 &&
        Coverage(.393, .626, .472, .632) > .12 &&
        Coverage(.480, .608, .570, .632) < .015;

    // Four wide W characters would extend farther right and down than four masked asterisks.
    // Require the small marks in the password row before sending any actual password characters.
    public bool HasMaskedProbe => HasLoginForm &&
        Coverage(.391, .608, .403, .624) > .14 &&
        Coverage(.406, .608, .418, .624) > .14 &&
        Coverage(.391, .626, .416, .633) < .08 &&
        Coverage(.428, .608, .475, .632) < .02;

    public bool HasPasswordMarks => HasLoginForm && !HasPasswordPrompt &&
        Coverage(.391, .608, .398, .624) > .12;

    private double Coverage(double left, double top, double right, double bottom, bool cyan = false)
    {
        var x0 = (int)(_width * left);
        var x1 = (int)(_width * right);
        var y0 = (int)(_height * top) - _top;
        var y1 = (int)(_height * bottom) - _top;
        var hits = 0;
        for (var y = y0; y < y1; y++)
        for (var x = x0; x < x1; x++)
        {
            var offset = y * _stride + x * 4;
            var b = _pixels[offset];
            var g = _pixels[offset + 1];
            var r = _pixels[offset + 2];
            if (cyan ? r < 60 && g > 150 && b > 210 : r > 165 && g > 165 && b > 165)
                hits++;
        }

        return (double)hits / ((x1 - x0) * (y1 - y0));
    }
}
