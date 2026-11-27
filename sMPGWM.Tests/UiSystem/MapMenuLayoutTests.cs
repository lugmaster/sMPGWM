using Godot;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class MapMenuLayoutTests
{
    [Test]
    public void MapFillsAvailableSpaceAndStaysInsideTheClippedParentAfterResize()
    {
        var boundary = new Control { Size = new Vector2(1200, 800), ClipContents = true };
        var scroll = new ScrollContainer
        {
            Position = new Vector2(0, 30), Size = boundary.Size,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        var row = new HFlowContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            Alignment = FlowContainer.AlignmentMode.Center
        };
        boundary.AddChild(scroll);
        scroll.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        scroll.OffsetTop = 30;
        scroll.OffsetBottom = 30;
        scroll.AddChild(row);
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(boundary);
        try
        {
            var menu = GD.Load<PackedScene>("res://scenes/ui/menu/game_overlay_menu/map_menu.tscn").Instantiate<MapMenu>();
            row.AddChild(menu);
            SortLayout(boundary);
            AssertContainedAndExpanded(boundary, menu);

            boundary.Size = new Vector2(720, 520);
            SortLayout(boundary);
            AssertContainedAndExpanded(boundary, menu);
        }
        finally { boundary.Free(); }
    }

    private static void AssertContainedAndExpanded(Control boundary, MapMenu menu)
    {
        var area = boundary.GetGlobalRect();
        var window = menu.GetGlobalRect();
        var panel = menu.GetNode<Control>("CenterContainer/MenuPanel");
        Assert.That(window.Position.X, Is.GreaterThanOrEqualTo(area.Position.X - 1));
        Assert.That(window.Position.Y, Is.GreaterThanOrEqualTo(area.Position.Y - 1));
        Assert.That(window.End.X, Is.LessThanOrEqualTo(area.End.X + 1),
            $"boundary={area}; scroll={((Control)menu.GetParent().GetParent()).GetGlobalRect()}; " +
            $"row={((Control)menu.GetParent()).GetGlobalRect()}; menu={window}, min={menu.GetCombinedMinimumSize()}; " +
            $"panel={panel.GetGlobalRect()}, panelMin={panel.GetCombinedMinimumSize()}");
        Assert.That(window.End.Y, Is.LessThanOrEqualTo(area.End.Y + 1));
        Assert.That(window.Size.X, Is.GreaterThan(area.Size.X * 0.9f));
        Assert.That(window.Size.Y, Is.GreaterThan(area.Size.Y * 0.8f));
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
