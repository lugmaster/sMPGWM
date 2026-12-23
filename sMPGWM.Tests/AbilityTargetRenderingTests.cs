using System.Xml.Linq;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests;

internal static class AbilityTargetRenderingTests
{
    internal static async Task<int> Run(string reportPath)
    {
        var result = new XElement("test-case", new XAttribute("name", "OrbAndMiningAimHighlightTheirTargetsUntilCancelled"));
        var tree = (SceneTree)Engine.GetMainLoop();
        var viewport = new SubViewport
        {
            Size = new(1440, 1280), World2D = new World2D(), RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        var exit = 1;
        try
        {
            tree.Root.GetNode("Tests").AddChild(viewport);
            viewport.AddChild(new ColorRect { Color = new("080f1a"), Size = viewport.Size });
            var world = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
            viewport.AddChild(world);
            var origin = new Vector2(640, 640);
            var point = new Vector2(1150, 600);
            var caster = Spawn(1, origin, 1);
            var enemy = Spawn(2, point + new Vector2(-80, -85), 2);
            var farEnemy = Spawn(3, point + new Vector2(137, 25), 2);
            var ally = Spawn(4, point + new Vector2(-80, 85), 1);
            var outside = Spawn(5, point + new Vector2(-280, 0), 2);
            var data = GameplayDefinitions.Current;
            Assert.That(data.AbilityDefinitions.TryGetPlan("disruptiveExplosion", out var plan), Is.True);
            var aim = new AbilityTargetPreview(data, plan, null, 0);
            await Draw();
            using var before = viewport.GetTexture().GetImage();
            var overlay = new AbilityTargetOverlay(world, caster, aim);
            world.AddChild(overlay);
            var cursor = overlay.UpdatePointer(null, point, 0);
            Assert.That(cursor, Is.EqualTo(CursorKind.RedCrosshair));
            await Draw();
            using var active = viewport.GetTexture().GetImage();
            var capture = System.Environment.GetEnvironmentVariable("SMPGWM_TARGET_CAPTURE");
            if (!string.IsNullOrWhiteSpace(capture))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(capture))!);
                Assert.That(active.SavePng(capture), Is.EqualTo(Error.Ok));
            }

            Assert.That(RangePixels(active), Is.GreaterThan(60), "Missing grey 600-unit casting range.");
            Assert.That(AreaEdgePixels(active), Is.GreaterThan(40), "Missing green 200-unit area edge.");
            var fill = active.GetPixelv((Vector2I)point) - before.GetPixelv((Vector2I)point);
            Assert.That(fill.G, Is.GreaterThan(.08f).And.GreaterThan(fill.R + .025f));
            Assert.That(active.GetPixelv((Vector2I)point + Vector2I.Up * 212),
                Is.EqualTo(before.GetPixelv((Vector2I)point + Vector2I.Up * 212)));
            Assert.That(OutlinePixels(active, enemy), Is.GreaterThan(16));
            Assert.That(OutlinePixels(active, farEnemy), Is.GreaterThan(16), "In the blast but beyond casting range.");
            Assert.That(OutlinePixels(active, ally), Is.Zero);
            Assert.That(OutlinePixels(active, outside), Is.Zero);

            overlay.ClearPointer();
            overlay.QueueFree();
            await Draw();
            using var cancelled = viewport.GetTexture().GetImage();
            Assert.That(RangePixels(cancelled) + AreaEdgePixels(cancelled), Is.Zero);
            Assert.That(cancelled.GetPixelv((Vector2I)point), Is.EqualTo(before.GetPixelv((Vector2I)point)));
            Assert.That(OutlinePixels(cancelled, enemy) + OutlinePixels(cancelled, farEnemy), Is.Zero);
            for (var peer = 2; peer <= 5; peer++) world.Despawn(peer);
            await CheckMiningHover(world, caster, viewport, Draw);
            exit = 0;
            result.SetAttributeValue("result", "Passed");

            ShipController Spawn(int id, Vector2 position, int faction)
            {
                var ship = world.Entities[world.ApproveSpawn(id, new(id == 1 ? "fighter_m" : "fighter")).EntityId];
                ship.ShipRuntime.SetFaction(faction);
                ship.Teleport(position, faction == 1 ? 0 : Mathf.Pi, Vector2.Zero);
                // The spawn shield sweep also brightens the hull edge between captures.
                ship.ShipPresentation.Shield.Clear();
                return ship;
            }

            async Task Draw()
            {
                for (var frame = 0; frame < 3; frame++)
                    await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            }

            int RangePixels(Image image)
            {
                var count = 0;
                var left = (Vector2I)origin + Vector2I.Left * 600;
                for (var y = left.Y - 65; y <= left.Y + 65; y++)
                for (var x = left.X - 3; x <= left.X + 8; x++)
                {
                    var c = image.GetPixel(x, y);
                    if (c.R > .13f && Mathf.Abs(c.R - c.B) < .09f) count++;
                }
                return count;
            }

            int AreaEdgePixels(Image image)
            {
                var count = 0;
                var top = (Vector2I)point + Vector2I.Up * 200;
                for (var y = top.Y - 3; y <= top.Y + 7; y++)
                for (var x = top.X - 40; x <= top.X + 40; x++)
                {
                    var c = image.GetPixel(x, y);
                    if (c.G > .45f && c.G > c.R + .12f && c.G > c.B + .07f) count++;
                }
                return count;
            }

            int OutlinePixels(Image image, ShipController ship) =>
                CountWhiteEdge(before, image, (Vector2I)ship.DisplayedPosition, 34);
        }
        catch (Exception exception)
        {
            result.SetAttributeValue("result", "Failed");
            result.Add(new XElement("failure", new XElement("message", exception.ToString())));
        }
        finally
        {
            viewport.Free();
            AsteroidPreparation.Shutdown();
        }
        File.WriteAllText(reportPath, new XElement("test-run", new XAttribute("passed", 1 - exit),
            new XAttribute("failed", exit), result).ToString());
        return exit;
    }

    private static async Task CheckMiningHover(GameWorld world, ShipController caster, SubViewport viewport, Func<Task> draw)
    {
        await AsteroidPreparation.PrepareAsync(() => Task.CompletedTask, (_, _) => { });
        var assets = AsteroidRuntimeTestData.Assets();
        var index = AsteroidRuntimeTestData.IronAppearance(assets);
        var origin = caster.GlobalPosition;
        var first = new AsteroidInstanceRecord(1, 1, index, origin + new Vector2(192, -63), .61f);
        var second = new AsteroidInstanceRecord(2, 1, index, origin + new Vector2(230, 67), -.36f);
        viewport.Size = new(1024, 600);
        viewport.CanvasTransform = new Transform2D(0, Vector2.One * 2, 0, new Vector2(210, 300) - origin * 2);
        world.InstallAsteroids(assets, new AsteroidFieldLayout(1, 3,
            [new AsteroidFieldRecord(1, 0, origin, 2) { Radius = 1500 }], [first, second]));
        var laser = (MiningLaserItemDefinition)GameplayDefinitions.Current.Items.GetById("mining_laser_mk1");
        var overlay = AbilityTargetOverlay.ForMining(world, caster, laser);
        world.AddChild(overlay);
        await draw();
        Assert.That(world.IsAsteroidFieldReady(1), Is.True);
        using var baseline = viewport.GetTexture().GetImage();
        var polygon = assets.Appearances[index].Polygons[0];
        var local = Vector2.Zero;
        foreach (var vertex in polygon) local += vertex;
        local /= polygon.Length;

        await Hover(second);
        await Hover(first);
        await Hover(null);
        await Hover(second);
        overlay.ClearPointer();
        await draw();
        using var cleared = viewport.GetTexture().GetImage();
        Assert.That(WhitePixels(cleared, second), Is.Zero);

        async Task Hover(AsteroidInstanceRecord? rock)
        {
            overlay.UpdatePointer(null, rock == null ? origin : rock.Position + local.Rotated(rock.Rotation), 0);
            await draw();
            using var image = viewport.GetTexture().GetImage();
            var capture = System.Environment.GetEnvironmentVariable("SMPGWM_MINING_HOVER_CAPTURE");
            if (rock == first && !string.IsNullOrWhiteSpace(capture))
                Assert.That(image.SavePng(capture), Is.EqualTo(Error.Ok));
            Assert.That(WhitePixels(image, first), rock == first ? Is.GreaterThan(30) : Is.Zero);
            Assert.That(WhitePixels(image, second), rock == second ? Is.GreaterThan(30) : Is.Zero);
        }

        int WhitePixels(Image image, AsteroidInstanceRecord rock) =>
            CountWhiteEdge(baseline, image, (Vector2I)(viewport.CanvasTransform * rock.Position), 86);
    }

    private static int CountWhiteEdge(Image baseline, Image image, Vector2I center, int radius)
    {
        var count = 0;
        for (var y = center.Y - radius; y <= center.Y + radius; y++)
        for (var x = center.X - radius; x <= center.X + radius; x++)
        {
            var c = image.GetPixel(x, y);
            if (c.R > .68f && c.G > .68f && c.B > .68f && c.R > baseline.GetPixel(x, y).R + .35f) count++;
        }
        return count;
    }
}
