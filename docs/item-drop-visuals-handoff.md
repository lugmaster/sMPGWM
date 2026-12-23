# Pickup sprites

Open [item category definitions](../sMPGWM.Game/assets/game_data/entities/items/item_category_definitions.yml) in [Game Data Designer](../tools/game_data_designer/README.md#edit-item-categories-and-pickup-sprites). Category IDs are fixed. To change the pickup sprite for Materials, choose a PNG on that category. Products keep their own sprite. **Use default** restores inheritance. Inventory icons are configured separately.

[Sprite selection](../sMPGWM.Game/Scripts/VfxSystem/VfxAssetProvider.cs) uses a group's `DropTexturePath`, then the category path, then `DefaultDropTexturePath` from the category document. Each item can belong to at most one group in its category. A group can supply member tints without a texture override, as in Shards and Stardust.

| Resource sprite | Members |
| --- | --- |
| Ore | Iron, copper, titanium, lithium, aluminum, uranium |
| Soil | Graphite regolith, organic regolith, rare earth ore, phosphate rock |
| Crystal | Quartz rock and the five crystals |
| Inherited crate | Mixed gases |

Preserve all 26 authored color values, including the asteroid-matched swatches. Keep the six-tone highlight correction for tinted artwork. Let modders disable tinting when replacing grayscale artwork with a full-color PNG. Untinted art should retain its original colors.

## Acceptance checks

- Use a fresh [Designer database](../tools/game_data_designer/store.py#L47) to pick up the revised schemas. Export and reload a replacement sprite. Verify a material-only replacement changes no item file, inventory icon or other category. Reset it and verify inheritance.
- Install a bundle in an exported build and restart twice. Check the resource category in live loot. Replace the ore group and verify all six metals change together. Check the other groups, mixed gases, shards and stardust. Test invalid paths, corrupt PNGs, unknown categories and bad memberships.
- Preserve [LootPresentation](../sMPGWM.Game/Scripts/VfxSystem/LootPresentation.cs) at 22×22 with nearest filtering and 36×36 glows. Keep orange for resources and red for other items regardless of source. Live spawning and [replication](../sMPGWM.Game/Scripts/NetworkSystem/WorldResourceCodec.cs#L100) currently accept resources only. Verify other categories through previews and rendering tests. Leave drop eligibility, pickup range and network payloads unchanged.
- Update [schema tests](../sMPGWM.Tests/ItemSystem/ItemDefinitionSchemaTests.cs), [asset tests](../sMPGWM.Tests/VfxAssetProviderTests.cs) and [Designer tests](../tools/game_data_designer/tests). Run `python -B tools/validate_gameplay_data.py`, the [Designer suite](../tools/game_data_designer/README.md#operations-and-tests) and affected .NET and Godot tests.
