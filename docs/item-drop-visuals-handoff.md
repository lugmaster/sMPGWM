# Pickup sprites

## Titanium ore

In [resources.yml](../sMPGWM.Game/assets/game_data/entities/items/resources.yml), titanium ore has `CategoryId: resource` and `SubcategoryId: titanium_ore`. The [resource category](../sMPGWM.Game/assets/game_data/entities/items/item_category_definitions.yml) maps that subcategory to a presentation.

```yaml
Subcategories:
- Id: titanium_ore
  DropPresentationId: titanium_ore
```

The referenced entry in [item_drop_presentations.yml](../sMPGWM.Game/assets/game_data/entities/item_drop_presentations.yml) supplies both the sprite and color.

```yaml
ItemDropPresentations:
- Id: titanium_ore
  TexturePath: res://assets/world/item_drops/ore_drop.png
  Tint: [0.5569, 0.9137, 0.9765]
```

The three IDs can differ. Several items can select one subcategory. Several subcategories can reference one presentation. Shards and stardust use their own subcategory lists. Other categories reference a presentation directly.

## Bundled artwork

| Texture | Items |
| --- | --- |
| Ore | Iron, copper, titanium, lithium, aluminum, uranium |
| Soil | Graphite regolith, organic regolith, rare earth ore, phosphate rock |
| Crystal | Quartz rock and the five crystals |
| Shard | Five shard colors |
| Stardust | Red, orange, yellow and purple stardust |
| Crate | Mixed gases with a white tint, other categories untinted |

[Game Data Designer](../tools/game_data_designer/README.md#edit-item-categories-and-pickup-sprites) previews the same highlight correction as the game for tinted grayscale art. Omit `Tint` for full-color artwork.

[Startup](../sMPGWM.Game/Scripts/VfxSystem/VfxAssetProvider.cs) loads each PNG once and prepares the texture and tint for each presentation. [LootPresentation](../sMPGWM.Game/Scripts/VfxSystem/LootPresentation.cs) draws a 22×22 sprite with nearest filtering and a 36×36 glow. Resources glow orange. Other categories glow red in previews. Only resources currently spawn and replicate as pickups.
