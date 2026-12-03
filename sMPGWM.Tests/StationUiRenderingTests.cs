using Godot;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

namespace sMPGWM.Tests;

public static class StationUiRenderingTests
{
    public static async Task Verify(SceneTree tree)
    {
        var viewport = new SubViewport { Size = new Vector2I(1280, 720), TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        using var inventory = new InventoryController();
        try
        {
            var hud = GD.Load<PackedScene>("res://scenes/ui/player_hud/player_hud.tscn").Instantiate<PlayerHud>();
            viewport.AddChild(hud);
            tree.Root.GetNode("Tests").AddChild(viewport);
            hud.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            var communications = hud.GetNode<StationCommunications>("RadarAnchor/StationCommunications");
            communications.Open(1, "Trading Station");
            communications.SetAnswer("Granted");
            await DrawFrame(tree);
            var bounds = new Rect2(Vector2.Zero, viewport.Size);
            var commsRect = communications.GetGlobalRect();
            var radarRect = hud.GetNode<Control>("RadarAnchor/RadarControl").GetGlobalRect();
            Assert.That(bounds.Encloses(commsRect), Is.True, "Communications must fit inside the viewport.");
            Assert.That(commsRect.End.Y, Is.LessThanOrEqualTo(radarRect.Position.Y), "Communications must sit above the radar.");
            AssertPixels(viewport, commsRect);
            Capture(viewport, "communications");
            communications.Close();

            var host = new CenterContainer();
            viewport.AddChild(host);
            host.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            var boarding = GD.Load<PackedScene>("res://scenes/ui/menu/game_overlay_menu/station_boarding_menu.tscn")
                .Instantiate<StationBoardingMenu>();
            host.AddChild(boarding);
            boarding.Bind(inventory, "Trading Station");
            await DrawFrame(tree);
            var panel = boarding.GetNode<Control>("CenterContainer/MenuPanel").GetGlobalRect();
            var station = boarding.GetNode<Control>("%StationInventory").GetGlobalRect();
            var cargo = boarding.GetNode<Control>("%PlayerInventory").GetGlobalRect();
            Assert.That(bounds.Encloses(panel), Is.True, "Boarding must fit inside the viewport.");
            Assert.That(station.End.X, Is.LessThan(cargo.Position.X), "Station inventory must be left of player cargo.");
            AssertPixels(viewport, panel);
            Capture(viewport, "boarding");
        }
        finally { viewport.Free(); }
    }

    private static async Task DrawFrame(SceneTree tree)
    {
        for (var frame = 0; frame < 3; frame++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private static void AssertPixels(SubViewport viewport, Rect2 rect)
    {
        using var image = viewport.GetTexture().GetImage();
        var visible = 0;
        for (var y = (int)rect.Position.Y; y < (int)rect.End.Y; y += 4)
            for (var x = (int)rect.Position.X; x < (int)rect.End.X; x += 4)
                if (image.GetPixel(x, y).A > .1f) visible++;
        Assert.That(visible, Is.GreaterThan(100), "The station UI must produce visible pixels.");
    }

    private static void Capture(SubViewport viewport, string name)
    {
        var directory = System.Environment.GetEnvironmentVariable("SMPGWM_STATION_UI_CAPTURE");
        if (string.IsNullOrWhiteSpace(directory)) return;
        Directory.CreateDirectory(directory);
        using var image = viewport.GetTexture().GetImage();
        image.SavePng(Path.Combine(directory, name + ".png"));
    }
}
