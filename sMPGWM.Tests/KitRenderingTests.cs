using System.Xml.Linq;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Tests;

internal static class KitRenderingTests
{
    internal static async Task<int> Run(string reportPath)
    {
        var result = new XElement("test-case", new XAttribute("name", "AllKitColorsRiseAboveTheShip"));
        var tree = (SceneTree)Engine.GetMainLoop();
        string[] ids = ["health_kit", "shield_kit", "energy_kit", "weapon_kit", "mining_kit"];
        Vector3[] colors = [new(.12f, 1, .32f), new(.12f, .48f, 1), new(1, .85f, .04f),
            new(1, .09f, .06f), new(.68f, .16f, 1)];
        const int width = 360;
        var viewport = new SubViewport
        {
            Size = new(width * ids.Length, 530), World2D = new World2D(),
            CanvasTransform = Transform2D.Identity.Scaled(Vector2.One * 2),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        var exit = 1;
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
            var particles = new GpuParticles2D[ids.Length];
            for (var i = 0; i < ids.Length; i++)
            {
                var center = new Vector2((i + .5f) * width / 2, 185);
                var ship = ShipFactory.Create(data.Ships.GetById("fighter_m"), ids[i], center, -Mathf.Pi / 2, Vector2.Zero);
                viewport.AddChild(ship);
                var item = data.Items.GetIndexById(ids[i]);
                effects.Enqueue(new(session, 1, i + 1, i + 1, i + 1, item, center), ship, ship, true);
                particles[i] = effects.GetNode<GpuParticles2D>("KitParticles" + i);
                particles[i].SpeedScale = 0;
            }
            await Draw();
            using var before = viewport.GetTexture().GetImage();
            effects.Advance(1, 1, null);
            foreach (var emitter in particles) emitter.RequestParticlesProcess(.32f);
            await Draw();
            using var early = viewport.GetTexture().GetImage();
            foreach (var emitter in particles) emitter.RequestParticlesProcess(.4f);
            await Draw();
            using var late = viewport.GetTexture().GetImage();
            var capture = System.Environment.GetEnvironmentVariable("SMPGWM_KIT_CAPTURE");
            if (!string.IsNullOrWhiteSpace(capture)) late.SavePng(capture);
            for (var i = 0; i < ids.Length; i++)
                Assert.That(CenterY(late, i), Is.LessThan(CenterY(early, i) - 25), ids[i]);
            exit = 0;
            result.SetAttributeValue("result", "Passed");

            async Task Draw()
            {
                for (var frame = 0; frame < 3; frame++)
                    await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            }

            float CenterY(Image image, int panel)
            {
                var tint = colors[panel].Normalized();
                var pixels = 0;
                var sum = 0;
                for (var y = 0; y < image.GetHeight(); y++)
                for (var x = panel * width; x < (panel + 1) * width; x++)
                {
                    var diff = image.GetPixel(x, y) - before.GetPixel(x, y);
                    var light = new Vector3(diff.R, diff.G, diff.B);
                    if (light.LengthSquared() < .05f || light.Normalized().Dot(tint) < .96f) continue;
                    pixels++;
                    sum += y;
                }
                Assert.That(pixels, Is.GreaterThan(120), ids[panel] + " missing particles.");
                return (float)sum / pixels;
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
}
