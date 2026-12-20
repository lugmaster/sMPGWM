using System.Xml.Linq;
using Godot;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Tests;

internal static class DisruptiveExplosionRenderingTests
{
    internal static async Task<int> Run(string reportPath)
    {
        var result = new XElement("test-case", new XAttribute("name", "OrbTravelsFromStormToCircularDischarge"));
        var tree = (SceneTree)Engine.GetMainLoop();
        var viewport = new SubViewport
        {
            Size = new(960, 500), World2D = new World2D(), RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        var exit = 1;
        try
        {
            tree.Root.GetNode("Tests").AddChild(viewport);
            viewport.AddChild(new ColorRect { Color = new("080f1a"), Size = viewport.Size });
            var data = GameplayDefinitions.Current;
            var assets = VfxAssetProvider.Current;
            var origin = new Vector2(116, 222);
            var travel = origin + Vector2.Right * 160;
            var destination = new Vector2(698, 250);
            viewport.AddChild(ShipFactory.Create(data.Ships.GetById("fighter_m"), "caster", origin + Vector2.Down * 48,
                -Mathf.Pi / 2, Vector2.Zero));
            var effects = new DisruptiveExplosionPresentation();
            viewport.AddChild(effects);
            effects.Initialize(assets);
            var lightning = effects.GetNode<GpuParticles2D>("Lightning0");
            lightning.SpeedScale = 0;
            await Draw();
            using var before = viewport.GetTexture().GetImage();
            effects.UpdateFrame = () => effects.UpdateOrb(1, origin, travel, 12);
            await Draw();
            using var flight = viewport.GetTexture().GetImage();
            Assert.That(BluePixels(flight, origin, 0, 60), Is.GreaterThan(500));
            Assert.That(BluePixels(flight, travel, 0, 35), Is.GreaterThan(150));
            var cast = effects.GetNode<AudioStreamPlayer2D>("OrbVoice0");
            Assert.That(cast.Stream, Is.SameAs(assets.GetSound(data.SoundEffects.DisruptiveExplosionCast).Streams[0]));
            Assert.That(cast.Bus, Is.EqualTo(AudioSettings.AbilitiesBus));
            Assert.That(cast.GlobalPosition, Is.EqualTo(origin));

            effects.UpdateFrame = () => effects.UpdateOrb(1, origin, destination, 160);
            await Draw();
            using var held = viewport.GetTexture().GetImage();
            Assert.That(BluePixels(held, travel, 0, 35), Is.Zero);
            Assert.That(BluePixels(held, destination, 0, 35), Is.GreaterThan(150));
            Assert.That(effects.GetNode<MeshInstance2D>("Storm0").Visible, Is.False);

            effects.UpdateFrame = () =>
            {
                effects.Detonate(1, destination, 200, 11);
                effects.UpdateOrb(2, origin, travel, 12);
            };
            await Draw();
            using var blast = viewport.GetTexture().GetImage();
            var capture = System.Environment.GetEnvironmentVariable("SMPGWM_ORB_CAPTURE");
            if (!string.IsNullOrWhiteSpace(capture)) Assert.That(blast.SavePng(capture), Is.EqualTo(Error.Ok));
            var audio = effects.GetNode<AudioStreamPlayer2D>("OrbVoice1");
            Assert.That(audio.Stream, Is.SameAs(assets.GetSound(data.SoundEffects.DisruptiveExplosionBlast).Streams[0]));
            Assert.That(audio.Bus, Is.EqualTo(AudioSettings.ExplosionsBus));
            Assert.That(audio.GlobalPosition, Is.EqualTo(destination));
            Assert.That(effects.GetNode<AudioStreamPlayer2D>("OrbVoice3").Stream, Is.Null, "Replayed a sound on a repeated frame.");
            Assert.That(lightning.Visible && lightning.OneShot, Is.True);
            Assert.That(BluePixels(blast, destination, 178, 216), Is.GreaterThan(4800), "Missing EMP ring.");
            effects.UpdateFrame = null;
            await Draw();
            Assert.That(lightning.Visible, Is.False);
            using var after = viewport.GetTexture().GetImage();
            Assert.That(BluePixels(after, destination, 0, 230), Is.Zero);
            effects.UpdateFrame = () => effects.UpdateOrb(3, origin, travel, 12, baseline: true);
            await Draw();
            using var joined = viewport.GetTexture().GetImage();
            Assert.That(BluePixels(joined, origin, 0, 60), Is.LessThan(150), "Launch cloud replayed on join.");
            Assert.That(BluePixels(joined, travel, 0, 35), Is.GreaterThan(150));
            Assert.That(effects.GetNode<AudioStreamPlayer2D>("OrbVoice3").Stream, Is.Null);
            exit = 0;
            result.SetAttributeValue("result", "Passed");

            async Task Draw()
            {
                for (var frame = 0; frame < 3; frame++)
                    await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            }

            int BluePixels(Image image, Vector2 center, int inner, int outer)
            {
                var count = 0;
                for (var y = (int)center.Y - outer; y <= center.Y + outer; y++)
                for (var x = (int)center.X - outer; x <= center.X + outer; x++)
                {
                    var distance = center.DistanceSquaredTo(new(x, y));
                    if (distance < inner * inner || distance > outer * outer) continue;
                    var delta = image.GetPixel(x, y) - before.GetPixel(x, y);
                    if (delta.B > .24f && delta.B > delta.R + .14f) count++;
                }
                return count;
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
