using Godot;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class UniverseMapViewTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void ShowsSeparatedPlayersAndUpdatesAfterMovementDepartureAndUnbind(bool bindBeforeReady)
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        world.ApproveSpawn(25, new("fighter"));
        world.Players[1].ControlledShip!.Position = new Vector2(1000, 2000);
        world.Players[25].ControlledShip!.Position = new Vector2(200000, 300000);
        var view = new UniverseMapView();
        if (bindBeforeReady) view.Bind(world);
        world.AddChild(view);
        try
        {
            if (!bindBeforeReady) view.Bind(world);
            var first = view.GetNode<Label>("Players/Player0");
            var second = view.GetNode<Label>("Players/Player1");
            Assert.That(first.Text, Does.Contain("Pilot 1"));
            Assert.That(second.Text, Does.Contain("Pilot 25"));
            Assert.That(second.Text, Does.Contain(200000.ToString("N0")));
            Assert.That(second.Visible, Is.True);

            world.Players[25].ControlledShip!.Position = new Vector2(-5000, 330000);
            view._Process(.1);
            Assert.That(second.Text, Does.Contain((-5000).ToString("N0")));
            world.Despawn(25);
            view._Process(.1);
            Assert.That(second.Visible, Is.False);
            Assert.That(first.Visible, Is.True);

            view.Bind(null);
            Assert.That(first.Visible, Is.False);
        }
        finally { view.Free(); }
    }
}
