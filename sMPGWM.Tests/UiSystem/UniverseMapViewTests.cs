using Godot;
using System.Reflection;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class UniverseMapViewTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void MapTooltipIdentifiesTheAuthoredPresetName(bool preview)
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        var universe = UniverseGenerator.GenerateDefault();
        var plot = new UniverseMapPlot { Size = new Vector2(900, 600) };
        if (preview) plot.SetPreview(universe);
        else
        {
            world.InstallUniverse(universe);
            Array.Fill(world.DiscoveredCelestials, true);
            plot.Bind(world);
        }
        world.AddChild(plot);
        var celestial = universe.Celestials[universe.Bodies[universe.SpawnBodyId].CelestialIndex];
        var tooltip = plot._GetTooltip(Projection(plot).Project(universe.SpawnPosition));
        Assert.That(tooltip, Does.StartWith(celestial.Name + " (Planet)"));
        Assert.That(tooltip, Does.Not.StartWith(celestial.SceneType + " ("));
        foreach (var resource in universe.Resources.GetResources(celestial.Id))
            Assert.That(tooltip, Does.Contain(universe.Resources.ResourceDisplayName(resource)));
        if (!preview)
        {
            Array.Clear(world.DiscoveredCelestials);
            Assert.That(plot._GetTooltip(Projection(plot).Project(universe.SpawnPosition)), Is.Empty);
        }
    }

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
            var first = view.GetNode<Label>("CrewScroll/Players/Player0");
            var second = view.GetNode<Label>("CrewScroll/Players/Player1");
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

    [Test]
    public void MouseWheelZoomsAroundCursorConsumesInputAndReturnsToOverview()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        world.InstallUniverse(UniverseGenerator.GenerateDefault());
        var viewport = new SubViewport { Size = new Vector2I(900, 600) };
        world.AddChild(viewport);
        var plot = new UniverseMapPlot { Size = new Vector2(900, 600) };
        plot.Bind(world);
        viewport.AddChild(plot);
        viewport.NotifyMouseEntered();
        try
        {
            var overview = Projection(plot);
            var cursor = new Vector2(360, 240);
            var anchor = overview.Unproject(cursor);
            using var wheel = new InputEventMouseButton
            {
                Position = cursor, GlobalPosition = cursor,
                ButtonIndex = MouseButton.WheelUp, Pressed = true, Factor = 1
            };
            viewport.PushInput(wheel, true);
            var zoomed = Projection(plot);
            Assert.That(zoomed.Scale, Is.EqualTo(overview.Scale * 1.2f).Within(.000001));
            Assert.That(zoomed.Project(anchor).DistanceTo(cursor), Is.LessThan(.01));
            Assert.That(viewport.IsInputHandled(), Is.True);
            Assert.That(plot.ClipContents, Is.True);
            Assert.That(plot.MouseForcePassScrollEvents, Is.False);

            wheel.Pressed = false;
            viewport.PushInput(wheel, true);
            Assert.That(Projection(plot).Scale, Is.EqualTo(zoomed.Scale));
            wheel.Pressed = true;
            wheel.Factor = 32;
            viewport.PushInput(wheel, true);
            Assert.That(Projection(plot).Scale, Is.EqualTo(overview.Scale * 32).Within(.000001));

            wheel.ButtonIndex = MouseButton.WheelDown;
            viewport.PushInput(wheel, true);
            viewport.PushInput(wheel, true);
            Assert.That(Projection(plot).Scale, Is.EqualTo(overview.Scale));
            Assert.That(Projection(plot).Project(Vector2.Zero), Is.EqualTo(overview.Project(Vector2.Zero)));

            wheel.ButtonIndex = MouseButton.WheelUp;
            wheel.Factor = 1;
            viewport.PushInput(wheel, true);
            var center = Projection(plot).Unproject(plot.Size * .5f);
            plot.Size = new Vector2(1100, 700);
            Assert.That(Projection(plot).Unproject(plot.Size * .5f).DistanceTo(center), Is.LessThan(.01));
            plot.Bind(null);
            plot.Bind(world);
            Assert.That(Projection(plot).Scale,
                Is.EqualTo(new UniverseMapProjection(new Rect2(Vector2.Zero, world.Universe!.Bounds), plot.Size, 18).Scale));
        }
        finally { viewport.Free(); }
    }

    private static UniverseMapProjection Projection(UniverseMapPlot plot)
    {
        var method = typeof(UniverseMapPlot).GetMethod("TryGetProjection", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var arguments = new object?[] { null };
        Assert.That(method.Invoke(plot, arguments), Is.True);
        return (UniverseMapProjection)arguments[0]!;
    }
}
