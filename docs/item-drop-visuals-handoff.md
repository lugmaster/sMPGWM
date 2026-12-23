# Handoff for moddable item categories and pickup sprites

## What modders should be able to do

- **Replace one category’s sprite.** In Game Data Designer, open Materials, choose a PNG, preview it and export. Every material uses that image. Products and other categories keep their crate. **Use default** restores the crate for Materials alone.
- **Create a category.** Add Salvage, choose the existing Material gameplay kind, pick a sprite and assign an item to Salvage. The exported game should load it without a code change, Godot import or rebuild.
- **Add art incrementally.** Each of the 21 categories currently using only the crate can get its own sprite independently. Leave the field empty until art is ready. Keep inventory `Icon` separate.

## What failed verification

Audited `factions_update` at `1eaed777`. Commit `7bcc7cf6` introduced the pickup artwork without updating [item_category_definitions.yml](../sMPGWM.Game/assets/game_data/entities/items/item_category_definitions.yml) or Game Data Designer.

- None of the 24 categories defines a pickup sprite. All 17 [resources](../sMPGWM.Game/assets/game_data/entities/items/resources.yml) specify `DropSprite` and `DropColor`. Five [shards](../sMPGWM.Game/assets/game_data/entities/items/shard_definitions.yml) and four [stardust entries](../sMPGWM.Game/assets/game_data/entities/items/stardust_definition.yml) also specify `DropColor`. [PrepareLoot](../sMPGWM.Game/Scripts/VfxSystem/VfxAssetProvider.cs#L135) hardcodes paths and builds resource filenames from four allowed names.
- In a freshly seeded, isolated Designer database, changing iron to `soil` and editing its tint exported successfully. Copper stayed unchanged. A PNG path on iron failed validation. The [category schema](../sMPGWM.Game/assets/game_data/schemas/items/item_category_schema.yml) rejected both `DropSprite` and `DropTexturePath`.
- Designer accepted a new `salvage` category. Assigning `wreck_scrap` to it failed in the material, product and resource catalogues. Each schema requires a fixed `CategoryId`. [ItemDefinitionParser](../sMPGWM.Game/Scripts/ItemSystem/ItemDefinitionParser.cs#L70) also selects fields and constructs items by literal category ID.

## Proposed category data

Put one optional `DropTexturePath` directly on each category. Define the shared crate once in the same document. The following excerpt shows the proposed fields.

```yaml
DefaultDropTexturePath: res://assets/world/item_drops/crate_drop.png
Categories:
  - Id: salvage
    ItemKind: material
    TabCategoryId: crafting
    DisplayName: Salvage
    Description: Scrap recovered from wrecks.
    CanStack: true
    DropTexturePath: user://item_drops/scrapyard/scrap.png
```

An item in `materials.yml` selects `CategoryId: salvage`. It needs no pickup fields. A modder can use any valid PNG filename without registering a sprite ID or overwriting a shared file.

**Keep exceptions optional.** Give `shard` and `stardust` their own category paths. Keep `resource` as one category with optional `DropGroups` for its distinct shapes. A group has an optional `DropTexturePath` and `Members` with `ItemId` and optional RGB `Tint`. Resolve group path, then category path, then the document default. Show inherited artwork and group overrides in Designer. Allow tint-only groups for shards and stardust.

| Resource sprite | Members |
| --- | --- |
| Ore | Iron, copper, titanium, lithium, aluminum, uranium |
| Soil | Graphite regolith, organic regolith, rare earth ore, phosphate rock |
| Crystal | Quartz rock and the five crystals |
| Inherited crate | Mixed gases |

Preserve all 26 authored color values, including the asteroid-matched swatches. Keep the six-tone highlight correction for tinted artwork. Let modders disable tinting when replacing grayscale artwork with a full-color PNG. Untinted art should retain its original colors.

## Implementation plan

1. **Separate category identity from gameplay behavior.** Add `ItemKind` to [ItemCategoryDefinition](../sMPGWM.Game/Scripts/ItemSystem/ItemCategoryDefinition.cs). Use the chosen existing kind for parsing, equipment rules, abilities and resource checks. Keep the custom ID for inventory grouping, artwork and [recipe category matching](../sMPGWM.Game/Scripts/CraftingSystem/CraftingRecipeValidator.cs#L23). Update the individual schemas and [aggregate schema](../sMPGWM.Game/assets/game_data/schemas/items/item_schema.yml) together. Share the identical material and product schema branch to avoid ambiguous `oneOf` matches. Validate category existence and catalogue compatibility after resolving references.
2. **Move visual data into the category document.** Update [ItemCatalogueLoader](../sMPGWM.Game/Scripts/ItemSystem/ItemCatalogueLoader.cs), the category schema and bundled data. Remove the old item fields from YAML, schemas, models and parsers. Validate groups after items load. Reject duplicate members, missing or wrong-category items and invalid tints. Use only the new format.
3. **Implement Designer editing and export.** Add a kind picker and filter item category choices by compatible kind. Offer a bundled sprite browser, PNG upload, effective preview and reset. Keep group editing optional. Update [catalogue references](../tools/game_data_designer/catalog.py), [form metadata](../tools/game_data_designer/designer_metadata.py), [validation](../tools/game_data_designer/validation.py) and [document settings](../tools/game_data_designer/store.py). Give the [container](../tools/game_data_designer/compose.yml) read access to bundled art and stage uploaded PNGs separately. Export a mod bundle containing `config/items/` and referenced `item_drops/<pack>/` files for installation under `user://`. Avoid machine-specific paths.
4. **Load art in exported builds.** Use Godot’s resource loader for imported `res://assets/world/item_drops/` textures. Decode loose `user://item_drops/<pack>/` PNGs into textures at startup. Restrict paths to these roots, bound file size and dimensions, and report missing or invalid explicit paths with the category ID. Cache textures by path and resolve each item once. Document that multiplayer compatibility checks include category YAML but currently exclude loose PNG bytes.
5. **Keep installed edits across restarts.** [Development defaults](../sMPGWM.Game/config/config.cfg#L95) overwrite user YAML at startup. For mod-enabled builds, [disable forced reload](../sMPGWM.Game/README.md#L145) in packaged and existing user configs. Document installation and restart steps.

## Acceptance checks

- Use a fresh [Designer database](../tools/game_data_designer/store.py#L47) to pick up the revised schemas. Complete both workflows above, including category rename, export and reload. Verify a material-only replacement changes no item file, inventory icon or other category. Reset it and verify inheritance.
- Install a bundle in an exported build and restart twice. Check a custom resource category in live loot. Replace the ore group and verify all six metals change together. Check the other groups, mixed gases, shards and stardust. Test invalid paths, corrupt PNGs, incompatible kinds and bad memberships.
- Preserve [LootPresentation](../sMPGWM.Game/Scripts/VfxSystem/LootPresentation.cs) at 22×22 with nearest filtering and 36×36 glows. Keep orange for resources and red for other items regardless of source. Live spawning and [replication](../sMPGWM.Game/Scripts/NetworkSystem/WorldResourceCodec.cs#L100) currently accept resources only. Verify other categories through previews and rendering tests. Leave drop eligibility, pickup range and network payloads unchanged.
- Update [schema tests](../sMPGWM.Tests/ItemSystem/ItemDefinitionSchemaTests.cs), [asset tests](../sMPGWM.Tests/VfxAssetProviderTests.cs) and [Designer tests](../tools/game_data_designer/tests). Run `python -B tools/validate_gameplay_data.py`, the [Designer suite](../tools/game_data_designer/README.md#operations-and-tests) and affected .NET and Godot tests.
