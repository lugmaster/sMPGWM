using System.Net;
using System.Net.Sockets;
using System.Xml.Linq;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Tests;

internal static class DroneRenderingTests
{
    internal static async Task<int> Run(string reportPath)
    {
        var result = new XElement("test-case", new XAttribute("name", "AllDroneSwarmsCrossAndIlluminateTheHull"));
        var tree = (SceneTree)Engine.GetMainLoop();
        const int cell = 260;
        const int zoom = 2;
        var offset = new Vector2(144000, 322000);
        var viewport = new SubViewport
        {
            Size = new(3 * cell * zoom, 2 * cell * zoom), World2D = new World2D(),
            CanvasTransform = Transform2D.Identity.Translated(-offset).Scaled(Vector2.One * zoom),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        var exit = 1;
        try
        {
            tree.Root.GetNode("Tests").AddChild(viewport);
            viewport.AddChild(new ColorRect { Color = new("080f1a"), Position = offset, Size = viewport.Size });
            var data = GameplayDefinitions.Current;
            var session = Guid.NewGuid();
            var effects = new ConsumablePresentationController();
            viewport.AddChild(effects);
            effects.Initialize(VfxAssetProvider.Current);
            effects.Clear(0, session);
            string[] ids = ["salvage_drones", "repair_drone", "shield_stabilizing_drone", "battery_drones",
                "disrupter_drone", "sabotage_drone"];
            for (var i = 0; i < ids.Length; i++)
            {
                var center = offset + new Vector2(i % 3 + .5f, i / 3 + .5f) * cell;
                var ship = ShipFactory.Create(data.Ships.GetById("fighter_m"), ids[i], center, -Mathf.Pi / 2, Vector2.Zero);
                viewport.AddChild(ship);
                var item = data.Items.GetIndexById(ids[i]);
                effects.Enqueue(new(session, 1, i + 1, i + 1, i + 1, item, center), ship, ship, true);
            }
            await Draw();
            using var before = viewport.GetTexture().GetImage();
            effects.Advance(1, 1, null);
            effects.Advance(51, 51, null);
            await Draw();
            using var image = viewport.GetTexture().GetImage();
            var capture = System.Environment.GetEnvironmentVariable("SMPGWM_DRONE_CAPTURE");
            if (!string.IsNullOrWhiteSpace(capture)) image.SavePng(capture);
            for (var i = 0; i < ids.Length; i++)
            {
                var center = new Vector2I((2 * (i % 3) + 1) * cell, (2 * (i / 3) + 1) * cell);
                var tint = VfxAssetProvider.Current.GetDroneProfile(data.Items.GetIndexById(ids[i]))!.Tint;
                var expected = new Vector3(tint.R, tint.G, tint.B).Normalized();
                var contacts = 0;
                var beams = 0;
                for (var y = -cell; y < cell; y++)
                for (var x = -cell; x < cell; x++)
                {
                    var original = before.GetPixel(center.X + x, center.Y + y);
                    var diff = image.GetPixel(center.X + x, center.Y + y) - original;
                    var light = new Vector3(diff.R, diff.G, diff.B);
                    if (light.LengthSquared() < .05f || light.Normalized().Dot(expected) < .96f) continue;
                    if (original.Luminance > .12f) contacts++;
                    else beams++;
                }
                Assert.That(contacts, Is.GreaterThan(35), ids[i] + " failed to light the hull.");
                Assert.That(beams, Is.GreaterThan(120), ids[i] + " missing beams or emitters.");
            }
            CheckHullPasses(effects, before, ids.Length);
            effects.Clear(0, session);
            var frames = System.Environment.GetEnvironmentVariable("SMPGWM_DRONE_FRAMES");
            if (!string.IsNullOrWhiteSpace(frames)) await CaptureFlight(tree, frames);
            exit = 0;
            result.SetAttributeValue("result", "Passed");

            async Task Draw()
            {
                for (var frame = 0; frame < 3; frame++)
                    await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            }
        }
        catch (Exception exception)
        {
            result.SetAttributeValue("result", "Failed");
            result.Add(new XElement("failure", new XElement("message", exception.ToString())));
        }
        finally { viewport.Free(); }
        File.WriteAllText(reportPath, new XElement("test-run", new XAttribute("passed", 1 - exit),
            new XAttribute("failed", exit), result).ToString());
        return exit;
    }

    private static void CheckHullPasses(ConsumablePresentationController effects, Image before, int swarms)
    {
        var renderer = effects.GetNode<MultiMeshInstance2D>("Drones");
        var mesh = renderer.Multimesh;
        var canvas = renderer.GetGlobalTransformWithCanvas();
        var paths = new (bool Hull, bool Space)[swarms * DroneSwarm.Count];
        for (var tick = 51; tick <= 87; tick += 3)
        {
            effects.Advance(tick, tick, null);
            Assert.That(mesh.VisibleInstanceCount, Is.EqualTo(paths.Length));
            for (var i = 0; i < paths.Length; i++)
            {
                var transform = mesh.GetInstanceTransform2D(i);
                var length = mesh.GetInstanceCustomData(i).R;
                var body = transform.Origin + transform.X.Normalized() * (length * .5f);
                var pixel = before.GetPixelv((Vector2I)(canvas * body));
                if (pixel.Luminance > .12f) paths[i].Hull = true;
                else paths[i].Space = true;
            }
        }
        for (var start = 0; start < paths.Length; start += DroneSwarm.Count)
        {
            var crossings = 0;
            for (var i = start; i < start + DroneSwarm.Count; i++)
                if (paths[i].Hull && paths[i].Space) crossings++;
            Assert.That(crossings, Is.AtLeast(3), "Expected several drones in each swarm to cross the hull.");
        }
    }

    internal static async Task<int> RunHost(Node host, string reportPath)
    {
        var result = new XElement("test-case", new XAttribute("name", "HostRepairRendersAndPlaysAtSpawn"));
        var report = new XElement("test-run", result);
        var exit = 1;
        try
        {
            var measurements = await CheckHostRepair(host);
            report.Add(new XElement("measurements", measurements));
            result.SetAttributeValue("result", "Passed");
            exit = 0;
        }
        catch (Exception exception)
        {
            result.SetAttributeValue("result", "Failed");
            result.Add(new XElement("failure", new XElement("message", exception.ToString())));
        }
        finally { AsteroidPreparation.Shutdown(); }
        report.SetAttributeValue("passed", 1 - exit);
        report.SetAttributeValue("failed", exit);
        File.WriteAllText(reportPath, report.ToString());
        return exit;
    }

    private static async Task<string> CheckHostRepair(Node host)
    {
        const string item = "repair_drone", ability = "raiseHealth";
        int port;
        using (var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            port = ((IPEndPoint)socket.Client.LocalEndPoint!).Port;
        using var session = await NetworkSystem.TradingTransportScenario.Session.Start(host, false, port);
        var network = session.Network;
        var game = network.GameWorld;
        var world = game.GetParent();
        var view = (SubViewport)world.GetViewport();
        view.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        view.TransparentBg = true;
        view.AudioListenerEnable2D = true;
        var ship = game.LocalParticipant!.ControlledShip!;
        ship.Teleport(game.Universe!.SpawnPosition, 0, Vector2.Zero);
        await session.Frame();
        var sync = network.SynchronizationCoordinator!;
        var effects = world.GetNode<ConsumablePresentationController>("ConsumableEffects");
        var mesh = effects.GetNode<MultiMeshInstance2D>("Drones");
        var voice = effects.GetNode<AudioStreamPlayer2D>("DroneVoice0");
        var equipment = ship.EquipmentController;
        Assert.That(equipment.SetConsumable(item, true, equipment.Revision), Is.EqualTo(TransferResult.Success));
        ship.AbilitySelection.Replace([new(ability, AbilitySourceKind.Consumable, item)]);
        Assert.That(ship.AbilitySelection.TryGetSource(ability, out var source), Is.True);
        ship.ShipRuntime.SetHealthCurrent(50);
        var launches = 0;
        network.ConsumableUseReceived += launch => launches++;
        var start = sync.CompletedTick;
        network.ActivateAbility(ability, ship.EntityId, source);
        var bus = AudioServer.GetBusIndex(AudioSettings.AbilitiesBus);
        var peak = -200f;
        await session.Until(() =>
        {
            peak = Mathf.Max(peak, AudioServer.GetBusPeakVolumeLeftDb(bus, 0));
            peak = Mathf.Max(peak, AudioServer.GetBusPeakVolumeRightDb(bus, 0));
            return sync.CompletedTick >= start + 40;
        }, "host repair");
        await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = view.GetTexture().GetImage();
        var capture = System.Environment.GetEnvironmentVariable("SMPGWM_DRONE_HOST_CAPTURE");
        if (!string.IsNullOrWhiteSpace(capture)) image.SavePng(capture);
        Assert.That(launches, Is.EqualTo(1));
        Assert.That(ship.ShipRuntime.Health.Current, Is.GreaterThan(50));
        Assert.That(voice.Playing, Is.True);
        Assert.That(mesh.Multimesh.VisibleInstanceCount, Is.EqualTo(6));
        var green = 0;
        var center = (Vector2I)(view.CanvasTransform * ship.DisplayedPosition);
        for (var y = center.Y - 150; y < center.Y + 150; y++)
        for (var x = center.X - 150; x < center.X + 150; x++)
        {
            var pixel = image.GetPixel(x, y);
            if (pixel.G > .64f && pixel.G > pixel.R + .26f && pixel.G > pixel.B + .22f) green++;
        }
        var info = $"Host repair at {ship.DisplayedPosition}, {green} green pixels, Abilities peak {peak:F1} dB.";
        Assert.That(green, Is.GreaterThan(80), info);
        Assert.That(peak, Is.GreaterThan(-25f), info);
        await session.Until(() => sync.CompletedTick >= start + 130, "host repair expiry");
        Assert.That(voice.Playing, Is.False);
        Assert.That(mesh.Multimesh.VisibleInstanceCount, Is.Zero);
        return info;
    }

    private static async Task CaptureFlight(SceneTree tree, string frames)
    {
        Directory.CreateDirectory(frames);
        var viewport = new SubViewport
        {
            Size = new(1080, 520), World2D = new World2D(),
            CanvasTransform = Transform2D.Identity.Scaled(Vector2.One * 1.8f),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        try
        {
            tree.Root.GetNode("Tests").AddChild(viewport);
            viewport.AddChild(new ColorRect { Color = new("080f1a"), Size = viewport.Size });
            var data = GameplayDefinitions.Current;
            var session = Guid.NewGuid();
            var effects = new ConsumablePresentationController();
            viewport.AddChild(effects);
            effects.Initialize(VfxAssetProvider.Current);
            effects.Clear(0, session);
            var caster = ShipFactory.Create(data.Ships.GetById("fighter_m"), "caster", new(108, 173), -.12f, Vector2.Zero);
            var target = ShipFactory.Create(data.Ships.GetById("fighter_m"), "target", new(434, 145), -1.6f, Vector2.Zero);
            viewport.AddChild(caster);
            viewport.AddChild(target);
            var item = data.Items.GetIndexById("repair_drone");
            effects.Enqueue(new(session, 13, 1, 1, 2, item, caster.DisplayedPosition), caster, target, true);
            for (var frame = 0; frame < 72; frame++)
            {
                var angle = frame * Mathf.Tau / 72;
                target.ShipPresentation.Present(new(434 + 16 * Mathf.Sin(angle), 145 + 6 * Mathf.Cos(angle)),
                    -1.6f + .56f * Mathf.Sin(angle));
                effects.Advance(1 + frame * 2, 0, null);
                await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = viewport.GetTexture().GetImage();
                image.SavePng(Path.Combine(frames, $"{frame:000}.png"));
            }
        }
        finally { viewport.Free(); }
    }
}
