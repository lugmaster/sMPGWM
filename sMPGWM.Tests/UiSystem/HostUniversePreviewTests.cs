using System.Reflection;
using Godot;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class HostUniversePreviewTests
{
    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void PreviewDiscoveryMatchesSpawnedGameAndDevelopmentReveal(bool development, bool reveal)
    {
        var developmentProperty = typeof(GameConfig).GetProperty(nameof(GameConfig.Development))!;
        var revealProperty = typeof(GameConfig).GetProperty(nameof(GameConfig.UseDevMapReveal))!;
        var originalDevelopment = GameConfig.Development;
        var originalReveal = GameConfig.UseDevMapReveal;
        using var context = new TestWorldContext();
        var plot = new UniverseMapPlot { Size = new Vector2(900, 600) };
        try
        {
            developmentProperty.SetValue(null, development);
            revealProperty.SetValue(null, reveal);
            var universe = UniverseGenerator.GenerateDefault();
            var world = context.GameWorld;
            world.InstallUniverse(universe);
            world.ApproveSpawn(1, new("fighter"));
            world.Players[1].ControlledShip!.Position = universe.SpawnPosition;
            world.UpdateCelestialDiscovery();
            plot.SetPreview(universe);
            world.AddChild(plot);

            var discovered = (bool[])typeof(UniverseMapPlot)
                .GetField("_previewDiscovered", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(plot)!;
            for (var i = 0; i < discovered.Length; i++)
                Assert.That(discovered[i], Is.EqualTo(development && reveal || world.DiscoveredCelestials[i]));
            var hidden = 0;
            for (var i = 0; i < discovered.Length; i++)
                if (!discovered[i]) hidden++;
            Assert.That(hidden, development && reveal ? Is.Zero : Is.GreaterThan(0));

            var presenter = plot.GetNode<CelestialPresenter>("PreviewPresentation");
            Assert.That(presenter.MapOnly, Is.True);
            Assert.That(presenter.HasNode("CelestialBackground"), Is.False);
            Assert.That(presenter.MapTextures, Has.Length.EqualTo(universe.Bodies.Length));

            plot.SetPreview(null);
            Assert.That(plot.GetNodeOrNull("PreviewPresentation"), Is.Null);
            Assert.That(plot.IsProcessing(), Is.False);
        }
        finally
        {
            plot.Free();
            developmentProperty.SetValue(null, originalDevelopment);
            revealProperty.SetValue(null, originalReveal);
        }
    }
}
