using System.Xml.Linq;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Tests;

public static class AsteroidRenderingTests
{
    public static async Task<int> Run(string reportPath)
    {
        var result = new XElement("test-case", new XAttribute("name", "AsteroidFieldPublicationIsAtomicAcrossReuseAndTreeReentry"));
        var tree = (SceneTree)Engine.GetMainLoop();
        var viewport = new SubViewport { Size = new(128, 64), TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always, World2D = new World2D() };
        var definitions = AsteroidCatalogueLoader.Load(source => GameplayTestData.Read(
            source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName), _ => new Vector2I(4096, 4096));
        using var sourceImage = Image.CreateEmpty(16, 16, false, Image.Format.Rgba8);
        sourceImage.Fill(Colors.White);
        Vector2[][] polygons = [[new(-8, -8), new(8, -8), new(8, 8), new(-8, 8)]];
        using var assets = new PreparedAsteroidCatalogue(definitions, [new PreparedAsteroidAppearance(sourceImage, polygons)],
            "render-fixture", new(0, 0, 512, 512, 0, 1, 4), 0.3f);
        var parent = new Node2D();
        viewport.AddChild(parent);
        var pool = new AsteroidPool(parent, assets, 2, 2);
        var first = new AsteroidInstanceRecord(1, 1, 0, new(32, 32), 0);
        var second = first with { InstanceId = 2, Position = new(96, 32) };
        var exit = 1;
        try
        {
            pool.Prepare(first, 1, 0, 17);
            pool.Commit(first.InstanceId);
            tree.Root.GetNode("Tests").AddChild(viewport);
            var root = parent.GetChild<Node2D>(0);
            var bodies = new[] { root.GetChild<AsteroidBody>(0), root.GetChild<AsteroidBody>(1) };
            var nativeBodies = new[] { bodies[0].GetRid(), bodies[1].GetRid() };
            await VerifyPixels(false, false);
            pool.Prepare(second, 1, 1, 17);
            pool.Commit(second.InstanceId);
            await VerifyPixels(false, false);
            pool.PublishField(1);
            await VerifyPixels(true, true);
            pool.Suppress(first.InstanceId);
            await VerifyPixels(false, true);
            pool.HideField(1);
            await VerifyPixels(false, false);
            pool.ReleaseAll();
            pool.Prepare(first, 2, 0, 18);
            pool.Commit(first.InstanceId);
            pool.Prepare(second, 2, 1, 18);
            pool.Commit(second.InstanceId);
            await VerifyPixels(false, false);
            pool.PublishField(1);
            await VerifyPixels(true, true);
            var owner = viewport.GetParent();
            owner.RemoveChild(viewport);
            owner.AddChild(viewport);
            await VerifyPixels(true, true);
            Assert.That(root.GetChildCount(), Is.EqualTo(2));
            for (var i = 0; i < bodies.Length; i++)
            {
                Assert.That(root.GetChild(i), Is.SameAs(bodies[i]));
                Assert.That(bodies[i].GetRid(), Is.EqualTo(nativeBodies[i]));
            }
            exit = 0;
            result.SetAttributeValue("result", "Passed");
        }
        catch (Exception exception)
        {
            result.SetAttributeValue("result", "Failed");
            result.Add(new XElement("failure", new XElement("message", exception.ToString())));
        }
        finally { pool.Dispose(); viewport.Free(); }
        var report = new XElement("test-run", new XAttribute("passed", exit == 0 ? 1 : 0),
            new XAttribute("failed", exit == 0 ? 0 : 1), new XAttribute("skipped", 0), result);
        File.WriteAllText(reportPath, report.ToString());
        return exit;

        async Task VerifyPixels(bool firstVisible, bool secondVisible)
        {
            for (var i = 0; i < 2; i++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = viewport.GetTexture().GetImage();
            Assert.That(image.GetPixel(32, 32).A > .9f, Is.EqualTo(firstVisible), "First asteroid visibility.");
            Assert.That(image.GetPixel(96, 32).A > .9f, Is.EqualTo(secondVisible), "Second asteroid visibility.");
        }
    }
}
