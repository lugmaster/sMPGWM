using System.Xml.Linq;
using Godot;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Tests;

public static class ThrusterRenderingTests
{
    public static async Task<int> Run(string reportPath)
    {
        var result = new XElement("test-case", new XAttribute("name", "TwinThrustersChangeColorAndReach"));
        var tree = (SceneTree)Engine.GetMainLoop();
        const int panel = 480;
        const int alienPanel = panel * 3;
        var viewport = new SubViewport { Size = new(alienPanel + 300, 300), World2D = new World2D(),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        var exit = 1;
        try
        {
            viewport.AddChild(new ColorRect { Color = new Color("070c1b"), Size = viewport.Size });
            var definition = GameplayDefinitions.Current.Ships.GetById(PlayerStartupData.Create().ShipId);
            FlightState[] states = [FlightState.Accelerating, FlightState.FlyingMaxSpeed, FlightState.Afterburning];
            for (var i = 0; i < states.Length; i++)
            {
                var ship = ShipFactory.Create(definition, "engine" + i, new(i * panel + 320, 150), 0, Vector2.Zero);
                viewport.AddChild(ship);
                var visuals = ship.ShipPresentation;
                visuals.Visuals.Scale = Vector2.One * 2;
                var jets = new ThrusterVisuals(visuals.Visuals, visuals.Sprite.Texture.GetSize(), definition.Presentation.Thrusters);
                jets.Update(states[i], .3);
                // Compare the three states at the same point in the flame's flicker.
                visuals.Visuals.GetNode<ColorRect>("Thruster0/Flame").SetInstanceShaderParameter("phase", 0f);
                visuals.Visuals.GetNode<ColorRect>("Thruster1/Flame").SetInstanceShaderParameter("phase", 1f);
            }
            var alien = ShipFactory.Create(GameplayDefinitions.Current.Ships.GetById("alien_fighter"),
                "alien", new(alienPanel + 170, 150), 0, Vector2.Right * 100);
            viewport.AddChild(alien);
            alien.ShipPresentation.Visuals.Scale = Vector2.One * 2;
            tree.Root.GetNode("Tests").AddChild(viewport);
            alien.ShipPresentation.UpdateEngine(.3);
            for (var i = 0; i < 10; i++)
                await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = viewport.GetTexture().GetImage();
            var capture = System.Environment.GetEnvironmentVariable("SMPGWM_THRUSTER_CAPTURE");
            if (!string.IsNullOrWhiteSpace(capture)) image.SavePng(capture);
            foreach (var center in new[] { 121, 179 })
            {
                var lit = new int[3];
                var light = new Color[3];
                for (var i = 0; i < states.Length; i++)
                    for (var x = 0; x < 205; x++)
                        for (var y = center - 16; y < center + 16; y++)
                        {
                            var pixel = image.GetPixel(i * panel + x, y);
                            light[i] += pixel;
                            if (i == 2 ? pixel.B - pixel.R > .28f : pixel.R - pixel.B > .28f) lit[i]++;
                        }
                Assert.That(lit[1], Is.GreaterThan(350), "Both cruising jets must glow orange.");
                Assert.That(lit[0], Is.GreaterThan(lit[1]), "Acceleration should produce more warm exhaust.");
                Assert.That(lit[2], Is.GreaterThan(lit[0]), "Afterburner should produce a longer blue jet.");
                Assert.That(light[1].Luminance, Is.LessThan(light[0].Luminance), "Cruising should be dimmer.");
                Assert.That(light[1].G / light[1].R, Is.LessThan(light[0].G / light[0].R), "Cruising should be less yellow.");
            }
            foreach (var center in new[] { 141, 159 })
            {
                var lit = 0;
                for (var x = 70; x < 120; x++)
                    for (var y = center - 7; y < center + 7; y++)
                    {
                        var pixel = image.GetPixel(alienPanel + x, y);
                        if (pixel.R - pixel.B > .28f) lit++;
                    }
                Assert.That(lit, Is.GreaterThan(100), "Both alien nozzles should emit warm exhaust while moving.");
            }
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
}
