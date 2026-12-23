using System.Xml.Linq;
using Godot;
using sMPGWM.Scripts.ToolSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class MiningBeamRenderingTests
{
    internal static async Task<int> Run(string reportPath)
    {
        var result = new XElement("test-case", new XAttribute("name", "MiningStrokesPulseAndLightTheContact"));
        var tree = (SceneTree)Engine.GetMainLoop();
        float[] phases = [.065f, .20f, .34f, .96f];
        const int width = 216, height = 80, scale = 3;
        var viewport = new SubViewport
        {
            Size = new(width * scale, height * phases.Length * scale), World2D = new World2D(),
            CanvasTransform = Transform2D.Identity.Scaled(Vector2.One * scale),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        var exit = 1;
        try
        {
            tree.Root.GetNode("Tests").AddChild(viewport);
            viewport.AddChild(new ColorRect { Color = new("080f1a"), Size = viewport.Size });
            var profile = VfxAssetProvider.Current.GetToolProfile(0);
            for (var i = 0; i < phases.Length; i++)
            {
                var beam = profile.Beam.Instantiate<ToolBeamEffect>();
                viewport.AddChild(beam);
                beam.Initialize(profile);
                var y = height * i + height / 2;
                beam.SetPulse(new(Guid.NewGuid(), 1, 1, 1, 1, ToolKind.Mining, 0, 30,
                    new(15, y), new(165, y), new(175, y + 10)));
                beam.SetPhase(phases[i]);
            }
            await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = viewport.GetTexture().GetImage();
            var capture = System.Environment.GetEnvironmentVariable("SMPGWM_MINING_CAPTURE");
            if (!string.IsNullOrWhiteSpace(capture)) Assert.That(image.SavePng(capture), Is.EqualTo(Error.Ok));
            var cores = new int[phases.Length];
            var contacts = new int[phases.Length];
            for (var y = 0; y < viewport.Size.Y; y++)
            for (var x = 0; x < width * scale; x++)
            {
                var row = y / (height * scale);
                var c = image.GetPixel(x, y);
                if (x < 135 * scale && c.B > .75f && c.G > .55f) cores[row]++;
                if (x > 145 * scale && y % (height * scale) < (height / 2 - 7) * scale &&
                    c.B > .55f && c.B - c.R > .28f) contacts[row]++;
            }
            Assert.That(cores[0], Is.GreaterThan(300));
            Assert.That(cores[1], Is.LessThan(cores[0] / 3), "The pulse should dim before the next peak.");
            Assert.That(cores[2], Is.GreaterThan(300));
            Assert.That(contacts[2], Is.GreaterThan(60), "A blue ripple should spread beyond the beam width.");
            Assert.That(cores[3] + contacts[3], Is.Zero, "A stroke must go dark before the next one.");
            exit = 0;
            result.SetAttributeValue("result", "Passed");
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

    [Test]
    public void ContactFollowsTheCutAndDisappearsWhenTheBeamIsReusedForRepair()
    {
        var profile = VfxAssetProvider.Current.GetToolProfile(0);
        var effect = profile.Beam.Instantiate<ToolBeamEffect>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(effect);
        try
        {
            effect.Initialize(profile);
            var pulse = new AcceptedToolPulse(Guid.NewGuid(), 1, 1, 1, 1, ToolKind.Mining, 0, 30,
                new(17, 26), new(-113, 90), new(-102, 98));
            effect.SetPulse(pulse);
            var beam = effect.GetNode<Polygon2D>("Beam");
            var impact = effect.GetNode<Polygon2D>("MiningImpact");
            Assert.That(impact.Visible, Is.True);
            Assert.That(impact.Material, Is.SameAs(beam.Material));
            Assert.That(impact.Modulate, Is.EqualTo(profile.Definition.MiningColor));
            Assert.That(impact.GetInstanceShaderParameter("impact").AsBool(), Is.True);
            Assert.That(beam.GetInstanceShaderParameter("mining").AsBool(), Is.True);
            for (var frame = 0; frame < pulse.DurationTicks; frame++)
            {
                var phase = frame / (float)pulse.DurationTicks;
                effect.SetPhase(phase);
                var tip = beam.ToGlobal(Vector2.Right);
                var closest = Geometry2D.GetClosestPointToSegment(tip, pulse.Endpoint, pulse.StrokeEnd);
                Assert.That(beam.GlobalPosition.DistanceTo(pulse.Origin), Is.LessThan(.001f));
                Assert.That(tip.DistanceTo(closest), Is.LessThan(.001f));
                Assert.That(tip.DistanceTo(impact.GlobalPosition), Is.LessThan(.001f));
                var offset = impact.GetInstanceShaderParameter("cut_start").AsVector2();
                Assert.That(impact.ToGlobal(offset).DistanceTo(pulse.Endpoint), Is.LessThan(.001f));
                Assert.That(impact.GetInstanceShaderParameter("phase").AsSingle(), Is.EqualTo(phase));
                if (frame == 0) Assert.That(tip.DistanceTo(pulse.Endpoint), Is.LessThan(.001f));
                if (frame == 15) Assert.That(tip.DistanceTo(pulse.Endpoint), Is.InRange(2f, 12f));
            }
            Assert.That(impact.GlobalPosition.DistanceTo(pulse.StrokeEnd), Is.LessThan(.001f));

            effect.SetPulse(pulse with { Kind = ToolKind.Repairing, StrokeEnd = pulse.Endpoint });
            effect.SetPhase(.5f);
            Assert.That(impact.Visible, Is.False);
            Assert.That(beam.GetInstanceShaderParameter("mining").AsBool(), Is.False);
            Assert.That(beam.ToGlobal(Vector2.Right).DistanceTo(pulse.Endpoint), Is.LessThan(.001f));
            Assert.That(beam.Modulate, Is.EqualTo(profile.Definition.RepairingColor));
        }
        finally { effect.Free(); }
    }
}
