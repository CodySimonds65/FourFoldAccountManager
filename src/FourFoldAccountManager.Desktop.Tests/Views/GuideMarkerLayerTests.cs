using System.Windows;
using System.Windows.Media;
using FourFoldAccountManager.Core.Quests;
using FourFoldAccountManager.Desktop.Views;
using Xunit;

namespace FourFoldAccountManager.Desktop.Tests.Views;

public sealed class GuideMarkerLayerTests
{
    [Fact]
    public void MarkerUsesTheCanvasOffsetAndScalesWithThePanel()
    {
        var canvas = GuideMarkerLayer.ParseBounds("[0.25,0.1,0.5,0.8]");
        var marker = new QuestMarker("test", .75, .5, "Next");
        Assert.Equal(new Point(500, 200), GuideMarkerLayer.Project(marker, canvas, new Size(800, 400)));
        Assert.Equal(new Point(250, 400), GuideMarkerLayer.Project(marker, canvas, new Size(400, 800)));
        Assert.Null(GuideMarkerLayer.Project(marker, GuideMarkerLayer.ParseBounds("null"), new Size(800, 400)));
        Assert.Null(GuideMarkerLayer.Project(marker, new Rect(.5, 0, 1, 1), new Size(800, 400)));
    }

    [Fact]
    public void JonaAndTheExitAreDrawnWithoutTakingClicks() => WpfTestHost.Run(() =>
    {
        var layer = new GuideMarkerLayer();
        Assert.False(layer.IsHitTestVisible);
        var quest = QuestCatalog.Find("town-road-ledger")!;
        var size = new Size(640, 360);
        var map = new Rect(0, 0, 1, 1);
        foreach (var step in quest.Steps)
        {
            var marker = QuestCatalog.NextMarker(step, "shikaakwa_b3", step == quest.Steps[^1])!;
            var point = GuideMarkerLayer.Project(marker, map, size)!.Value;
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open())
                GuideMarkerLayer.DrawMarker(dc, marker, point, size, 1.5, size);
            Assert.True(drawing.Bounds.Contains(point));
            Assert.InRange(drawing.Bounds.Right, 0, size.Width);
        }
    });

    [Fact]
    public void SilhouetteTracksTheVisibleCharacterAndEveryPortalTile() => WpfTestHost.Run(() =>
    {
        var quest = QuestCatalog.Find("town-road-ledger")!;
        var panel = new Size(957, 602);
        var canvas = new Rect(0, 32d / panel.Height, 1, 538d / panel.Height);
        var artwork = new Size(957, 538);
        Geometry Shape(QuestMarker marker) => GuideMarkerLayer.Outline(marker,
            GuideMarkerLayer.Project(marker, canvas, panel)!.Value, artwork);

        var npc = Shape(QuestCatalog.NextMarker(quest.Steps[0], "shikaakwa_b3")!);
        // Ground truth from the 957 x 538 game viewport with a 32 px top bar.
        Assert.True(npc.FillContains(new Point(743, 295)));
        Assert.False(npc.FillContains(new Point(679, 287)));
        Assert.InRange(npc.Bounds.Height, 72, 77);
        Assert.InRange(npc.Bounds.Width, 52, 57);
        var turnIn = Shape(QuestCatalog.NextMarker(quest.Steps[^1], "shikaakwa_b3", true)!);
        Assert.Equal(npc.Bounds, turnIn.Bounds);
        var gate = Shape(QuestCatalog.NextMarker(quest.Steps[1], "shikaakwa_b3")!);
        foreach (var y in new[] { 481, 496, 511, 526, 542 })
            Assert.True(gate.FillContains(new Point(917, y)));
        Assert.InRange(gate.Bounds.Height, 99, 102);
        Assert.InRange(gate.Bounds.Width, 61, 63);
        Assert.False(gate.FillContains(new Point(880, 511)));
    });
}
