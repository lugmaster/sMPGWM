using System.Reflection;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class MapRevealTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void MapSwitchesRespectDevelopmentAndPreserveEarnedDiscovery(bool development)
    {
        var developmentProperty = typeof(GameConfig).GetProperty(nameof(GameConfig.Development))!;
        var originalDevelopment = GameConfig.Development;
        var originalMapReveal = GameConfig.UseDevMapReveal;
        var originalAsteroidReveal = GameConfig.UseDevAsteroidReveal;
        using var context = new TestWorldContext(authoritative: false);
        var world = context.GameWorld;
        var view = new UniverseMapView();
        try
        {
            developmentProperty.SetValue(null, development);
            GameConfig.UseDevMapReveal = true;
            GameConfig.UseDevAsteroidReveal = true;
            var universe = UniverseGenerator.GenerateDefault();
            var body = universe.Bodies[universe.SpawnBodyId] with { Id = 0, Position = new Vector2(10000, 10000) };
            universe = universe with { Bodies = [body], Bounds = new Vector2(100000, 100000), SpawnBodyId = 0 };
            world.InstallUniverse(universe);
            world.SetAsteroidFieldDescriptors([
                new AsteroidFieldRecord(1, 0, new Vector2(80000, 80000), 1) { Radius = 1000 },
                new AsteroidFieldRecord(2, 0, new Vector2(90000, 90000), 1) { Radius = 1000 }
            ]);
            Assert.That(world.ApplyAsteroidDiscoveries([2]), Is.True);
            view.Bind(world);
            world.AddChild(view);
            var plot = view.GetNode<UniverseMapPlot>("Plot");
            plot.Size = new Vector2(900, 600);
            var mapReveal = view.GetNodeOrNull<CheckButton>("CrewScroll/Players/DevMapReveal");
            var asteroidReveal = view.GetNodeOrNull<CheckButton>("CrewScroll/Players/DevAsteroidReveal");
            Assert.That(mapReveal != null, Is.EqualTo(development));
            Assert.That(asteroidReveal != null, Is.EqualTo(development));
            Assert.That(world.DiscoveredCelestials[0], Is.False);
            Assert.That(world.IsAsteroidFieldDiscovered(1), Is.EqualTo(development));
            Assert.That(world.IsAsteroidFieldDiscovered(2), Is.True);
            Assert.That(TooltipAt(plot, body.Position).Length > 0, Is.EqualTo(development));
            Assert.That(TooltipAt(plot, new Vector2(80000, 80000)), Is.EqualTo(development ? "Asteroid field" : ""));
            if (!development) return;

            Assert.That(mapReveal!.ButtonPressed, Is.True);
            Assert.That(asteroidReveal!.ButtonPressed, Is.True);
            mapReveal.ButtonPressed = false;
            Assert.That(TooltipAt(plot, body.Position), Is.Empty);
            Assert.That(TooltipAt(plot, new Vector2(80000, 80000)), Is.EqualTo("Asteroid field"));
            asteroidReveal.ButtonPressed = false;
            Assert.That(TooltipAt(plot, new Vector2(80000, 80000)), Is.Empty);
            Assert.That(world.IsAsteroidFieldDiscovered(2), Is.True);
            mapReveal.ButtonPressed = true;
            asteroidReveal.ButtonPressed = true;
            Assert.That(TooltipAt(plot, body.Position), Is.Not.Empty);
            Assert.That(world.DiscoveredCelestials[0], Is.False);
            mapReveal.ButtonPressed = false;
            asteroidReveal.ButtonPressed = false;
            world.DiscoveredCelestials[0] = true;
            Assert.That(TooltipAt(plot, body.Position), Is.Not.Empty);
            Assert.That(world.IsAsteroidFieldDiscovered(1), Is.False);
            Assert.That(world.IsAsteroidFieldDiscovered(2), Is.True);
        }
        finally
        {
            view.Free();
            developmentProperty.SetValue(null, originalDevelopment);
            GameConfig.UseDevMapReveal = originalMapReveal;
            GameConfig.UseDevAsteroidReveal = originalAsteroidReveal;
        }
    }

    private static string TooltipAt(UniverseMapPlot plot, Vector2 position)
    {
        var method = typeof(UniverseMapPlot).GetMethod("TryGetProjection", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var arguments = new object?[] { null };
        Assert.That(method.Invoke(plot, arguments), Is.True);
        return plot._GetTooltip(((UniverseMapProjection)arguments[0]!).Project(position));
    }
}
