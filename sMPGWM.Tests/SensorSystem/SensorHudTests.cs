using Godot;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.SensorSystem;

[Category("Godot")]
public sealed class SensorHudTests
{
    [Test]
    public void SessionConstructsSingleDisabledScannerViewportWithoutChangingWorldCamera()
    {
        using var context = new TestSessionContext();
        Assert.That(context.GameSession.PlayerController.ShipSensorController, Is.Not.Null);
        var scanner = context.UiCanvas.GetNode<ScannerControl>("Root/Hudlayer/PlayerHud/ScannerAnchor/ScannerControl");
        var viewport = scanner.GetNode<SubViewport>("ScannerViewport");
        Assert.That(viewport.Size.X, Is.GreaterThan(0));
        Assert.That(viewport.Size.Y, Is.GreaterThan(0));
        Assert.That(viewport.RenderTargetUpdateMode, Is.EqualTo(SubViewport.UpdateMode.Disabled));
        Assert.That(viewport.GuiDisableInput, Is.True);
        Assert.That(viewport.AudioListenerEnable2D, Is.False);
        Assert.That(viewport.AudioListenerEnable3D, Is.False);
        Assert.That(viewport.GetCamera2D(), Is.SameAs(viewport.GetNode<Camera2D>("ScannerCamera")));
        var image = scanner.GetNode<TextureRect>("ScannerImage");
        Assert.That(image.Texture, Is.Null);
        Assert.That(image.Visible, Is.False);
        Assert.That(scanner.GetNode<Label>("Stats").Visible, Is.False);
        Assert.That(scanner.Visible, Is.False);
        Assert.That(scanner.IsProcessing(), Is.False);
        Assert.That(scanner.GetParent<Control>().MouseFilter, Is.EqualTo(Control.MouseFilterEnum.Ignore));
        Assert.That(scanner.GetNode<PanelContainer>("DetailsPanel").Visible, Is.False);
        Assert.That(scanner.GetNode<Label>("DetailsPanel/Scroll/Details").AutowrapMode,
            Is.EqualTo(TextServer.AutowrapMode.WordSmart));
        Assert.That(context.SceneWorld.GetViewport().GetCamera2D(), Is.Not.SameAs(viewport.GetCamera2D()));
        Assert.That(context.Failures, Is.Empty);
        context.Dispose();
        Assert.That(context.Errors, Is.Empty);
    }
}
