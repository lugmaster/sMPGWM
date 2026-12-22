using System.Xml.Linq;
using Godot;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Tests;

internal static class TracerRenderingTests
{
    internal static async Task<int> Run(string reportPath)
    {
        var result = new XElement("test-case", new XAttribute("name", "WeaponGlowsKeepBrightCoresAndImproveVisibilityAtMinimumZoom"));
        var tree = (SceneTree)Engine.GetMainLoop();
        string[] ids = ["laser_standard", "plasma_standard", "smg_standard", "heavy_canon_standard"];
        const int width = 90, height = 40, scale = 5;
        var viewport = new SubViewport
        {
            Size = new(width * 2 * scale, height * ids.Length * scale), World2D = new World2D(),
            CanvasTransform = Transform2D.Identity.Scaled(Vector2.One * scale),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        var exit = 1;
        try
        {
            tree.Root.GetNode("Tests").AddChild(viewport);
            viewport.AddChild(new ColorRect { Color = new("080f1a"), Size = viewport.Size });
            var warmup = PresentationWarmup.Start(viewport, null);
            var samples = warmup.FindChildren("*", "Sprite2D", true, false);
            for (var row = 0; row < ids.Length; row++)
            {
                var index = GameplayDefinitions.Current.WeaponPresentations.GetById(ids[row]).Index;
                var profile = VfxAssetProvider.Current.GetWeaponProfile(index);
                var art = profile.Tracer ?? profile.Projectile!;
                var frame = art.GetFrameRegion(0);
                var halfSize = (Vector2)frame.Size * .5f;
                var center = new Vector2(width / 2, row * height + height / 2);
                var position = (center - halfSize).Round() + halfSize - art.Definition.Offset;
                viewport.AddChild(new Sprite2D
                {
                    Texture = art.Texture, Offset = art.Definition.Offset, Position = position,
                    RegionEnabled = true, RegionRect = frame,
                    TextureFilter = CanvasItem.TextureFilterEnum.Nearest
                });
                var kind = profile.Tracer == null ? VfxEffectKind.Projectile : VfxEffectKind.Tracer;
                var duration = profile.Tracer == null ? art.Duration : profile.TracerDuration;
                var pool = new VfxEffectPool(viewport, 1, kind, duration, art);
                var glowing = (Sprite2D)pool.Acquire(0, 0, true, position + Vector2.Right * width, 0)!.Node;
                var warmed = false;
                foreach (Sprite2D sample in samples)
                    if (sample.Texture == glowing.Texture && sample.Material == glowing.Material) warmed = true;
                Assert.That(warmed, Is.True, ids[row] + " must reuse the warmup texture and material.");
            }
            await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = viewport.GetTexture().GetImage();
            var capture = System.Environment.GetEnvironmentVariable("SMPGWM_TRACER_CAPTURE");
            if (!string.IsNullOrWhiteSpace(capture)) Assert.That(image.SavePng(capture), Is.EqualTo(Error.Ok));
            for (var row = 0; row < ids.Length; row++)
            {
                var core = 0;
                var halo = 0;
                for (var y = 1; y < height - 1; y++)
                for (var x = 0; x < width; x++)
                {
                    var px = x * scale + scale / 2;
                    var py = (row * height + y) * scale + scale / 2;
                    var source = image.GetPixel(px, py);
                    var lit = image.GetPixel(px + width * scale, py);
                    if (source.Luminance > .7f && lit.Luminance > .7f) core++;
                    if (source.R > .14f || source.B > .14f) continue;
                    var colored = ids[row] switch
                    {
                        "laser_standard" => lit.B > .24f && lit.R > lit.G + .03f,
                        "plasma_standard" => lit.B > .24f && lit.G > lit.R + .03f,
                        "smg_standard" => lit.R > .18f && lit.G > lit.B && lit.R > lit.G,
                        "heavy_canon_standard" => lit.R > .24f && lit.R > 1.6f * lit.G,
                        _ => false
                    };
                    if (colored) halo++;
                }
                Assert.That(core, Is.GreaterThanOrEqualTo(4), ids[row] + " lost its bright core.");
                Assert.That(halo, Is.GreaterThanOrEqualTo(16), ids[row] + " needs a visible colored halo.");
            }

            var zoom = GameConfig.MinCameraZoom;
            viewport.CanvasTransform = Transform2D.Identity.Scaled(Vector2.One * zoom);
            await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var distant = viewport.GetTexture().GetImage();
            var panelWidth = Mathf.RoundToInt(width * zoom);
            for (var row = 0; row < ids.Length; row++)
            {
                var original = 0;
                var glowing = 0;
                for (var y = Mathf.RoundToInt(row * height * zoom); y < Mathf.RoundToInt((row + 1) * height * zoom); y++)
                for (var x = 0; x < panelWidth; x++)
                {
                    if (distant.GetPixel(x, y).Luminance > .22f) original++;
                    if (distant.GetPixel(x + panelWidth, y).Luminance > .22f) glowing++;
                }
                Assert.That(glowing, Is.GreaterThan(Math.Max(8, original * 2)),
                    $"{ids[row]} at minimum zoom had {original} bright pixels before and {glowing} after.");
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
