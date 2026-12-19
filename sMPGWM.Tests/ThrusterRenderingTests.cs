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
        var result = new XElement("test-case", new XAttribute("name", "DirectionalThrustersFollowFlightAndRespectHullOcclusion"));
        var tree = (SceneTree)Engine.GetMainLoop();
        const int panel = 480;
        const int reverseCenter = panel * 4 + 150;
        const int turnLeftCenter = reverseCenter + 300;
        const int turnRightCenter = turnLeftCenter + 300;
        const int alienPanel = turnRightCenter + 150;
        var viewport = new SubViewport { Size = new(alienPanel + 300, 300), World2D = new World2D(),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        var exit = 1;
        try
        {
            viewport.AddChild(new ColorRect { Color = new Color("070c1b"), Size = viewport.Size });
            tree.Root.GetNode("Tests").AddChild(viewport);
            var definition = GameplayDefinitions.Current.Ships.GetById(PlayerStartupData.Create().ShipId);
            FlightState[] states = [FlightState.Accelerating, FlightState.FlyingMaxSpeed, FlightState.Afterburning, FlightState.Afterburning];
            void AddFighter(int center, FlightState state, ShipManeuver maneuver)
            {
                var ship = ShipFactory.Create(definition, "engine" + center, new(center, 150), 0, Vector2.Zero);
                viewport.AddChild(ship);
                var visuals = ship.ShipPresentation;
                visuals.Visuals.Scale = Vector2.One * 2;
                var engine = new EngineFeedback(visuals.Visuals, visuals.Sprite.Texture.GetSize(), definition);
                engine.Update(state, maneuver, .3, true);
                // Compare the states at the same point in the flame's flicker.
                visuals.Visuals.GetNode<ColorRect>("Thruster0/Flame").SetInstanceShaderParameter("phase", 0f);
                visuals.Visuals.GetNode<ColorRect>("Thruster1/Flame").SetInstanceShaderParameter("phase", 1f);
            }
            AddFighter(320, states[0], ShipManeuver.Forward | ShipManeuver.StrafeRight);
            AddFighter(panel + 320, states[1], ShipManeuver.Forward | ShipManeuver.StrafeLeft);
            AddFighter(2 * panel + 320, states[2], ShipManeuver.Forward);
            AddFighter(3 * panel + 320, states[3], ShipManeuver.Forward | ShipManeuver.TurnLeft);
            AddFighter(reverseCenter, FlightState.Accelerating, ShipManeuver.Reverse);
            AddFighter(turnLeftCenter, FlightState.Idle, ShipManeuver.TurnLeft);
            AddFighter(turnRightCenter, FlightState.Floating, ShipManeuver.TurnRight);
            var alien = ShipFactory.Create(GameplayDefinitions.Current.Ships.GetById("alien_fighter"),
                "alien", new(alienPanel + 170, 150), 0, Vector2.Right * 100);
            viewport.AddChild(alien);
            alien.ShipPresentation.Visuals.Scale = Vector2.One * 2;
            alien.ShipPresentation.UpdateEngine(.3);
            for (var i = 0; i < 10; i++)
                await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = viewport.GetTexture().GetImage();
            var capture = System.Environment.GetEnvironmentVariable("SMPGWM_THRUSTER_CAPTURE");
            if (!string.IsNullOrWhiteSpace(capture)) image.SavePng(capture);
            foreach (var center in new[] { 121, 179 })
            {
                var lit = new int[states.Length];
                var light = new Color[states.Length];
                for (var i = 0; i < states.Length; i++)
                    for (var x = 0; x < 205; x++)
                        for (var y = center - 16; y < center + 16; y++)
                        {
                            var pixel = image.GetPixel(i * panel + x, y);
                            light[i] += pixel;
                            if (states[i] == FlightState.Afterburning ? pixel.B - pixel.R > .28f : pixel.R - pixel.B > .28f) lit[i]++;
                        }
                Assert.That(lit[1], Is.GreaterThan(350), "Both cruising jets must glow orange.");
                Assert.That(lit[0], Is.GreaterThan(lit[1]), "Acceleration should produce more warm exhaust.");
                Assert.That(lit[2], Is.GreaterThan(lit[0]), "Afterburner should produce a longer blue jet.");
                Assert.That(lit[3], Is.GreaterThan(lit[0]), "Turning under boost should retain both blue rear jets.");
                Assert.That(light[1].Luminance, Is.LessThan(light[0].Luminance), "Cruising should be dimmer.");
                Assert.That(light[1].G / light[1].R, Is.LessThan(light[0].G / light[0].R), "Cruising should be less yellow.");
            }
            void CheckJet(int center, int offset, int side, bool expected)
            {
                var lit = 0;
                for (var x = center - 5; x < center + 5; x++)
                    for (var distance = 4; distance < 20; distance++)
                    {
                        var pixel = image.GetPixel(x, 150 + side * (offset + distance));
                        if (pixel.R - pixel.B > .28f) lit++;
                    }
                if (expected) Assert.That(lit, Is.GreaterThan(25));
                else Assert.That(lit, Is.Zero);
            }
            foreach (var side in new[] { -1, 1 })
            {
                // At 2x scale, strafing lights both nozzles on one side. Turning lights just the yaw nozzle.
                foreach (var (x, offset) in new[] { (-5, 103), (-48, 81) })
                {
                    CheckJet(320 + x, offset, side, side < 0);
                    CheckJet(panel + 320 + x, offset, side, side > 0);
                    CheckJet(2 * panel + 320 + x, offset, side, false);
                    CheckJet(3 * panel + 320 + x, offset, side, x == -5 && side < 0);
                    CheckJet(reverseCenter + x, offset, side, false);
                    CheckJet(turnLeftCenter + x, offset, side, x == -5 && side < 0);
                    CheckJet(turnRightCenter + x, offset, side, x == -5 && side > 0);
                }
                var lit = 0;
                var center = 150 + side * 49;
                for (var x = reverseCenter + 21; x < reverseCenter + 37; x++)
                    for (var y = center - 5; y < center + 5; y++)
                    {
                        var pixel = image.GetPixel(x, y);
                        if (pixel.R - pixel.B > .28f) lit++;
                    }
                Assert.That(lit, Is.GreaterThan(25), "Reverse exhaust should extend toward the nose.");
                var wing = 150 + side * 54;
                Assert.That(image.GetPixel(reverseCenter + 17, wing), Is.EqualTo(image.GetPixel(320 + 17, wing)),
                    "The wing must cover the inner edge of the reverse jet.");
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
