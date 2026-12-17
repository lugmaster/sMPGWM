using Godot;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class MapMenuLayoutTests
{
    [Test]
    public void MapFillsAvailableSpaceAndStaysInsideTheClippedParentAfterResize()
    {
        using var scene = new UiWindowManagerTests.MenuScene();
        var boundary = scene.Canvas.GetNode<Control>("%UiContainer");
        boundary.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
        scene.Canvas.OpenMenu(UiWindowId.MapMenu);
        var menu = (MapMenu)scene.VisibleMenu!;
        foreach (var size in new[] { new Vector2(1200, 800), new Vector2(720, 520), new Vector2(1344, 832) })
        {
            boundary.Size = size;
            SortLayout(boundary);
            Assert.That(menu.GetGlobalRect(), Is.EqualTo(boundary.GetGlobalRect()));
            Assert.That(menu.GetNode<Control>("CenterContainer/MenuPanel").GetGlobalRect(), Is.EqualTo(boundary.GetGlobalRect()));
            AssertPlotFillsContent(menu);
        }
    }

    private static void AssertPlotFillsContent(MapMenu menu)
    {
        var view = menu.GetNode<UniverseMapView>("%ContentContainer/UniverseMap");
        var plot = view.GetNode<Control>("Plot");
        Assert.That(plot.Size.Y, Is.GreaterThan(view.Size.Y - 1));
        Assert.That(plot.MouseFilter, Is.EqualTo(Control.MouseFilterEnum.Stop));
        Assert.That(plot.ClipContents, Is.True);
    }

    private static void SortLayout(Node root)
    {
        for (var pass = 0; pass < 8; pass++) SortChildren(root);
    }

    private static void SortChildren(Node node)
    {
        // The synchronous Godot test host does not drain deferred minimum-size notifications.
        if (node is Control control) control.EmitSignal(Control.SignalName.MinimumSizeChanged);
        if (node is Container container) container.Notification((int)Container.NotificationSortChildren);
        foreach (var child in node.GetChildren()) SortChildren(child);
    }
}
