using System.Xml.Linq;
using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests;

internal static class LootRenderingTests
{
    private const string Sprite = "res://assets/world/item_drops/crystal_drop.png";

    internal static void Stage(string staging)
    {
        var directory = Path.Combine(staging, "assets/game_data/entities/items");
        var definitions = GameplayTestData.Read("items/item_category_definitions.yml", "items/item_category_schema.yml");
        var categories = (JArray)definitions["Categories"]!;
        GameplayTestData.Find(categories, "material")["DropTexturePath"] = Sprite;
        var custom = (JObject)GameplayTestData.Find(categories, "resource").DeepClone();
        custom["Id"] = "salvage";
        custom["DisplayName"] = "Salvage";
        custom.Remove("DropGroups");
        custom["DropTexturePath"] = Sprite;
        categories.Add(custom);
        File.WriteAllText(Path.Combine(directory, "item_category_definitions.yml"), definitions.ToString());

        var resources = GameplayTestData.Read("items/resources.yml", "items/resources.schema.yml");
        var items = (JArray)resources["Items"]!;
        var item = (JObject)GameplayTestData.Find(items, "mixed_gases").DeepClone();
        item["Id"] = "wreck_scrap";
        item["CategoryId"] = "salvage";
        item["DisplayName"] = "Wreck scrap";
        items.Add(item);
        File.WriteAllText(Path.Combine(directory, "resources.yml"), resources.ToString());
    }

    internal static async Task<int> Run(string reportPath)
    {
        var result = new XElement("test-case", new XAttribute("name", "SharedDropTextureKeepsDistinctGameplayGlows"));
        var tree = (SceneTree)Engine.GetMainLoop();
        var viewport = new SubViewport { Size = new(96, 48), TransparentBg = true, World2D = new World2D(),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        var store = new ItemStore();
        using var loot = new WorldLootStore(store);
        var exit = 1;
        try
        {
            Assert.That(loot.Spawn("wreck_scrap", 1, new(24, 24), Vector2.Zero), Is.True);
            Assert.That(loot.Spawn("steel", 1, new(72, 24), Vector2.Zero), Is.False);
            // Preview the material by replacing a test stack after resource-only spawn.
            Assert.That(loot.Spawn("iron_ore", 1, new(72, 24), Vector2.Zero), Is.True);
            var preview = loot.Drops[1].Container;
            store.EvictReplica(preview);
            Assert.That(store.CreateItems(preview, "steel", 1), Is.EqualTo(InventoryResult.Success));
            var presentation = new LootPresentation { Loot = loot };
            viewport.AddChild(presentation);
            tree.Root.GetNode("Tests").AddChild(viewport);
            for (var frame = 0; frame < 3; frame++)
                await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            Assert.That(presentation.TextureFilter, Is.EqualTo(CanvasItem.TextureFilterEnum.Nearest));
            using var image = viewport.GetTexture().GetImage();
            using var source = ResourceLoader.Load<Texture2D>(Sprite).GetImage();
            foreach (var center in new[] { 24, 72 })
            {
                var glow = image.GetPixel(center + 13, 24);
                Assert.That(glow.R, Is.GreaterThan(.02f));
                Assert.That(glow.G > .01f, Is.EqualTo(center == 24));
                Assert.That(image.GetPixel(center + 18, 24).A, Is.Zero);
                using var region = image.GetRegion(new(center - 18, 6, 36, 36));
                for (var y = 0; y < 36; y++)
                for (var x = 0; x < 36; x++)
                    if (region.GetPixel(x, y).A < .5f) region.SetPixel(x, y, Colors.Transparent);
                Assert.That(region.GetUsedRect(), Is.EqualTo(new Rect2I(7, 7, 22, 22)));
                var pixel = image.GetPixel(center, 24);
                Assert.That(pixel.R, Is.EqualTo(source.GetPixel(source.GetWidth() / 2, source.GetHeight() / 2).R).Within(.01f));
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
