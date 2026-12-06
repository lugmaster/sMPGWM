using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System.Xml.Linq;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests;

public static class SpaceStationRenderingTests
{
    public static async Task<int> Run(string reportPath)
    {
        var result = new XElement("test-case", new XAttribute("name", "PooledStationRendersAfterDeferredActivation"));
        var tree = (SceneTree)Engine.GetMainLoop();
        var viewport = new SubViewport { Size = new Vector2I(1024, 768), TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always, World2D = new World2D() };
        var world = new GameWorld { AuthoritativeItems = true };
        var exit = 1;
        Action? activate = null;
        try
        {
            SpaceStationPreparation.Prepare(GameplayDefinitions.Current.SpaceStations.All);
            var universe = UniverseGenerator.GenerateDefault();
            world.InstallUniverse(universe);
            var planetId = -1;
            foreach (var body in universe.Bodies)
                if (body.Role == UniverseBodyRole.Planet) { planetId = body.Id; break; }
            var observer = new Vector2(44342, 389179);
            var position = observer + new Vector2(-233, 200);
            var definition = GameplayDefinitions.Current.SpaceStations.All[0];
            Assert.That(world.ApplySpaceStations([new SpaceStationSnapshot(1, 0, planetId, position,
                definition.Health, definition.ShieldCapacity, 0, 0, false, false, 1)], true), Is.True);
            world.Spawn(new ShipSpawnRecord(1, Guid.NewGuid().ToString("N"), "fighter", observer, 0, Vector2.Zero));
            viewport.AddChild(world);
            var camera = new Camera2D { Position = observer };
            viewport.AddChild(camera);
            tree.Root.GetNode("Tests").AddChild(viewport);
            camera.MakeCurrent();
            async Task PhysicsStep(long tick, Action? after = null)
            {
                var inPhysics = false;
                activate = () =>
                {
                    inPhysics = Engine.IsInPhysicsFrame();
                    world.StepSpaceStations(new SimulationStep(tick));
                    after?.Invoke();
                    tree.PhysicsFrame -= activate;
                    activate = null;
                };
                tree.PhysicsFrame += activate;
                for (var i = 0; i < 5; i++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                Assert.That(inPhysics, Is.True, "Station activation must exercise deferred reconciliation.");
            }
            await PhysicsStep(1);
            var pool = world.GetNode<Node2D>("SpaceStationPool");
            SpaceStationBody? bodyNode = null;
            foreach (var child in pool.GetChildren())
                if (child is SpaceStationBody { StationInstanceId: 1 } station) bodyNode = station;
            Assert.That(bodyNode, Is.Not.Null);
            var sprite = bodyNode!.GetNode<Sprite2D>("StationSprite");
            Assert.That(sprite.IsVisibleInTree(), Is.True);
            Assert.That(sprite.GetCanvas(), Is.EqualTo(viewport.World2D.Canvas));
            var projected = sprite.GetGlobalTransformWithCanvas().Origin;
            Assert.That(projected.DistanceTo(new Vector2(279, 584)), Is.LessThan(1));
            using var image = viewport.GetTexture().GetImage();
            var capture = System.Environment.GetEnvironmentVariable("SMPGWM_STATION_CAPTURE");
            if (!string.IsNullOrWhiteSpace(capture)) image.SavePng(capture);
            var visible = 0;
            for (var y = 456; y < 712; y++)
                for (var x = 151; x < 407; x++)
                    if (image.GetPixel(x, y).A > .1f) visible++;
            LogManager.Info($"STATION_RENDER visiblePixels={visible}, projected={projected}, canvas={sprite.GetCanvas()}, viewport={viewport.World2D.Canvas}", channel: "SpaceStationRenderingTests");
            Assert.That(visible, Is.GreaterThan(5000), "The visible station must contribute pixels where its radar coordinates project.");
            var ship = world.Players[1].ControlledShip!;
            ship.Position = observer + new Vector2(100000, 0);
            await PhysicsStep(2);
            Assert.That(bodyNode.StationInstanceId, Is.Zero);
            Assert.That(sprite.IsVisibleInTree(), Is.False);
            ship.Position = observer;
            await PhysicsStep(3);
            Assert.That(bodyNode.StationInstanceId, Is.EqualTo(1));
            Assert.That(sprite.IsVisibleInTree(), Is.True);
            ship.Position = observer + new Vector2(100000, 0);
            await PhysicsStep(4, world.Clear);
            Assert.That(world.SpaceStations, Is.Empty);
            Assert.That(world.GetNodeOrNull<Node2D>("SpaceStationPool"), Is.Null,
                "Teardown must cancel the pending process-frame reconciliation.");
            await StationUiRenderingTests.Verify(tree);
            exit = 0;
            result.SetAttributeValue("result", "Passed");
        }
        catch (Exception exception)
        {
            result.SetAttributeValue("result", "Failed");
            result.Add(new XElement("failure", new XElement("message", exception.ToString())));
        }
        finally
        {
            if (activate != null) tree.PhysicsFrame -= activate;
            world.Clear();
            viewport.Free();
        }
        var report = new XElement("test-run", new XAttribute("passed", exit == 0 ? 1 : 0),
            new XAttribute("failed", exit == 0 ? 0 : 1), new XAttribute("skipped", 0), result);
        File.WriteAllText(reportPath, report.ToString());
        return exit;
    }
}
