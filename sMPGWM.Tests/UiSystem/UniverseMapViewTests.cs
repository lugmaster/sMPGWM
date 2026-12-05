using Godot;
using System.Reflection;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class UniverseMapViewTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void MapTooltipIdentifiesTheAuthoredPresetName(bool preview)
    {
        var originalReveal = GameConfig.UseDevMapReveal;
        try
        {
            GameConfig.UseDevMapReveal = false;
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
            foreach (var resource in universe.Resources.GetResources(celestial.GameType))
                Assert.That(tooltip, Does.Contain(universe.Resources.ResourceDisplayName(resource)));
            if (!preview)
            {
                Array.Clear(world.DiscoveredCelestials);
                Assert.That(plot._GetTooltip(Projection(plot).Project(universe.SpawnPosition)), Is.Empty);
            }
        }
        finally { GameConfig.UseDevMapReveal = originalReveal; }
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

    [TestCase(false)]
    [TestCase(true)]
    public void MapMarksDistantPlanetOrPositionWithoutChangingCombatSelection(bool bindBeforeReady)
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        world.ApproveSpawn(2, new("fighter"));
        var observer = world.Players[1].ControlledShip!;
        var target = world.Players[2].ControlledShip!;
        observer.Position = Vector2.Zero;
        target.Position = new Vector2(500, 0);
        var universe = UniverseGenerator.GenerateDefault();
        var planet = universe.Bodies[universe.SpawnBodyId] with { Id = 0, Position = new Vector2(750000, 500000), Radius = 60 };
        universe = universe with { Bounds = new Vector2(1000000, 1000000), Bodies = [planet], SpawnBodyId = 0, SpawnPosition = Vector2.Zero };
        world.InstallUniverse(universe);
        Array.Clear(world.DiscoveredCelestials);
        using var sensors = new ShipSensorController(world);
        sensors.Bind(observer);
        Assert.That(sensors.IsAvailable, Is.True);
        sensors.SelectAt(target.DisplayedPosition);
        var selection = sensors.SelectedTarget;
        Assert.That(selection?.Ship, Is.SameAs(target));
        var view = new UniverseMapView();
        if (bindBeforeReady) { view.Bind(world); view.BindSensors(sensors); }
        world.AddChild(view);
        try
        {
            if (!bindBeforeReady) { view.Bind(world); view.BindSensors(sensors); }
            var plot = view.GetNode<UniverseMapPlot>("Plot");
            plot.Size = new Vector2(900, 600);
            Click(plot, Projection(plot).Project(planet.Position) + new Vector2(3, 0));
            Assert.That(sensors.Waypoint?.CelestialIndex, Is.EqualTo(0), "Tiny distant bodies remain pickable while undiscovered.");
            Assert.That(sensors.Waypoint?.Position, Is.EqualTo(planet.Position));
            Assert.That(sensors.SelectedTarget, Is.SameAs(selection));
            var cursor = new Vector2(250, 150);
            var destination = Projection(plot).Unproject(cursor);
            Click(plot, cursor);
            Assert.That(sensors.Waypoint?.CelestialIndex, Is.EqualTo(-1));
            Assert.That(sensors.Waypoint!.Value.Position.DistanceTo(destination), Is.LessThan(.1));
            Assert.That(sensors.SelectedTarget, Is.SameAs(selection));
            view.BindSensors(null);
            Click(plot, new Vector2(300, 250));
            Assert.That(sensors.Waypoint!.Value.Position.DistanceTo(destination), Is.LessThan(.1));
        }
        finally { view.Free(); }
    }

    [Test]
    public void MapDragAndZoomDoNotMarkUntilClickAndRightClickClearsOnlyWaypoint()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        var universe = UniverseGenerator.GenerateDefault();
        world.InstallUniverse(universe with { Bodies = [] });
        using var sensors = new ShipSensorController(world);
        sensors.Bind(world.Players[1].ControlledShip!);
        var plot = new UniverseMapPlot { Size = new Vector2(900, 600) };
        plot.Bind(world);
        plot.BindSensors(sensors);
        world.AddChild(plot);
        var cursor = new Vector2(350, 240);
        Click(plot, cursor);
        var original = sensors.Waypoint;
        Assert.That(original, Is.Not.Null);
        using var press = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = cursor };
        plot._GuiInput(press);
        using var motion = new InputEventMouseMotion
        {
            Position = cursor + new Vector2(30, 20), Relative = new Vector2(30, 20), ButtonMask = MouseButtonMask.Left
        };
        plot._GuiInput(motion);
        press.Pressed = false;
        press.Position = motion.Position;
        plot._GuiInput(press);
        Assert.That(sensors.Waypoint, Is.EqualTo(original), "Panning must not accidentally replace a waypoint.");
        using var wheel = new InputEventMouseButton { ButtonIndex = MouseButton.WheelUp, Pressed = true, Position = cursor, Factor = 2 };
        plot._GuiInput(wheel);
        Assert.That(sensors.Waypoint, Is.EqualTo(original));
        var projected = Projection(plot);
        var destination = projected.Unproject(cursor);
        Click(plot, cursor);
        Assert.That(sensors.Waypoint!.Value.Position.DistanceTo(destination), Is.LessThan(.1));
        using var clear = new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = cursor };
        plot._GuiInput(clear);
        Assert.That(sensors.Waypoint, Is.Null);
    }

    [Test]
    public void PreviewAndUnboundMapCannotChangeSessionWaypoint()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        var universe = UniverseGenerator.GenerateDefault();
        world.InstallUniverse(universe);
        using var sensors = new ShipSensorController(world);
        sensors.Bind(world.Players[1].ControlledShip!);
        Assert.That(sensors.SetWaypoint(new Vector2(10000000, 20000000)), Is.True);
        var waypoint = sensors.Waypoint;
        var plot = new UniverseMapPlot { Size = new Vector2(900, 600) };
        plot.Bind(world);
        plot.BindSensors(sensors);
        plot.SetPreview(universe);
        world.AddChild(plot);
        Click(plot, new Vector2(400, 300));
        using var clear = new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = new Vector2(400, 300) };
        plot._GuiInput(clear);
        Assert.That(sensors.Waypoint, Is.EqualTo(waypoint));
        plot.SetPreview(null);
        plot.Bind(null);
        Click(plot, new Vector2(400, 300));
        plot._GuiInput(clear);
        Assert.That(sensors.Waypoint, Is.EqualTo(waypoint));
        plot.Bind(world);
        sensors.Bind(null);
        Click(plot, new Vector2(400, 300));
        Assert.That(sensors.Waypoint, Is.EqualTo(waypoint));
        plot._GuiInput(clear);
        Assert.That(sensors.Waypoint, Is.Null, "A retained waypoint can be cleared even while the scanner is offline.");
    }

    private static void Click(UniverseMapPlot plot, Vector2 position)
    {
        using var button = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = position };
        plot._GuiInput(button);
        button.Pressed = false;
        plot._GuiInput(button);
    }

    private static UniverseMapProjection Projection(UniverseMapPlot plot)
    {
        var method = typeof(UniverseMapPlot).GetMethod("TryGetProjection", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var arguments = new object?[] { null };
        Assert.That(method.Invoke(plot, arguments), Is.True);
        return (UniverseMapProjection)arguments[0]!;
    }
}
