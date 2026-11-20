using Godot;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;

namespace sMPGWM.Tests.SensorSystem;

[Category("Godot")]
public sealed class SensorHudTests
{
    [Test]
    public void SessionConstructsSingleDisabledScannerViewportWithoutChangingWorldCamera()
    {
        var parent = new Node();
        var world = new Node2D();
        var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(parent);
        parent.AddChild(world); parent.AddChild(canvas);
        var failures = new List<string>();
        var errors = new List<Exception>();
        var coordinator = new SessionCoordinator(() => { }, failures.Add, errors.Add);
        using var scope = new SessionScope(errors.Add);
        try
        {
            coordinator.Initialization.PrepareDefinitions(GameConfig.EnsureCompatibilityData);
            var session = GameSessionFactory.Create(scope, parent, canvas, world,
                new(NetworkRole.Host, NetworkType.Lan, 10, 100), coordinator);
            Assert.That(session.Player.Sensors, Is.Not.Null);
            var scanner = canvas.GetNode<ScannerControl>("Root/Hudlayer/PlayerHud/ScannerAnchor/ScannerControl");
            var viewport = scanner.GetNode<SubViewport>("ScannerViewport");
            Assert.That(viewport.Size.X, Is.GreaterThan(0));
            Assert.That(viewport.Size.Y, Is.GreaterThan(0));
            Assert.That(viewport.RenderTargetUpdateMode, Is.EqualTo(SubViewport.UpdateMode.Disabled));
            Assert.That(viewport.GuiDisableInput, Is.True);
            Assert.That(viewport.AudioListenerEnable2D || viewport.AudioListenerEnable3D, Is.False);
            Assert.That(viewport.GetCamera2D(), Is.SameAs(viewport.GetNode<Camera2D>("ScannerCamera")));
            Assert.That(scanner.GetNode<TextureRect>("ScannerImage").Texture, Is.Null);
            Assert.That(world.GetViewport().GetCamera2D(), Is.Not.SameAs(viewport.GetCamera2D()));
            Assert.That(failures, Is.Empty);
        }
        finally
        {
            scope.Dispose(); parent.Free();
        }
        Assert.That(errors, Is.Empty);
    }
}
