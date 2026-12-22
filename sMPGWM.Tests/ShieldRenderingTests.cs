using System.Xml.Linq;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests;

public static class ShieldRenderingTests
{
    public static async Task<int> Run(string reportPath)
    {
        var result = new XElement("test-case", new XAttribute("name", "ShieldSweepHoldAndImpactsRenderIndependently"));
        var tree = (SceneTree)Engine.GetMainLoop();
        const int panel = 384;
        var viewport = new SubViewport { Size = new(panel * 4, panel), World2D = new World2D(),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        var exit = 1;
        try
        {
            viewport.AddChild(new ColorRect { Color = new Color("070c1b"), Size = viewport.Size });
            var definition = GameplayDefinitions.Current.Ships.GetById("fighter_m");
            for (var i = 0; i < 4; i++)
            {
                var ship = ShipFactory.Create(definition, "shield" + i, new((i + .5f) * panel, panel / 2), 0, Vector2.Zero);
                viewport.AddChild(ship);
                ship.ShipPresentation.Visuals.Scale = Vector2.One * 2;
                var shield = ship.ShipPresentation.Shield;
                shield.ProcessMode = Node.ProcessModeEnum.Disabled;
                if (i < 2)
                {
                    shield.SetOnline(true);
                    shield._Process(i == 0 ? .24 : .75);
                }
                else if (i == 3)
                {
                    shield.SetBlocking(true);
                    shield._Process(2);
                    Assert.That(shield.Visible, Is.True);
                }
                else
                {
                    ship.ShipPresentation.RippleShield(new(58, 0));
                    shield._Process(.065);
                    ship.ShipPresentation.RippleShield(new(-41, -48));
                    shield._Process(.06);
                }
            }
            tree.Root.GetNode("Tests").AddChild(viewport);
            await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = viewport.GetTexture().GetImage();
            var capture = System.Environment.GetEnvironmentVariable("SMPGWM_SHIELD_CAPTURE");
            if (!string.IsNullOrWhiteSpace(capture)) image.SavePng(capture);
            var cyan = new int[4];
            for (var y = 0; y < panel; y++)
                for (var x = 0; x < panel * 4; x++)
                {
                    var c = image.GetPixel(x, y);
                    if (c.B > .7f && c.G > .45f && c.B - c.R > .35f) cyan[x / panel]++;
                }
            Assert.That(cyan, Has.All.GreaterThan(150), "Each effect must draw a blue shield.");
            Assert.That(cyan[1], Is.GreaterThan(cyan[0]), "The sweep must brighten the remaining outline.");
            Assert.That(cyan[3], Is.LessThan(cyan[1]), "Held shield should settle below peak brightness.");
            exit = 0;
            result.SetAttributeValue("result", "Passed");
        }
        catch (Exception exception)
        {
            result.SetAttributeValue("result", "Failed");
            result.Add(new XElement("failure", new XElement("message", exception.ToString())));
        }
        finally { viewport.Free(); }
        var report = new XElement("test-run", new XAttribute("passed", 1 - exit), new XAttribute("failed", exit), result);
        File.WriteAllText(reportPath, report.ToString());
        return exit;
    }
}
