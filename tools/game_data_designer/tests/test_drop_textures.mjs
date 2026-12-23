import assert from 'node:assert/strict';
import test from 'node:test';
import {effectiveTexture, dropTint} from '../frontend/drop-textures.js';
import {relationChoices} from '../frontend/relations.js';

test('pickup preview inherits through groups, categories and the shared crate', () => {
    const crate = 'res://assets/world/item_drops/crate_drop.png';
    const scrap = 'user://item_drops/pack/scrap.png';
    const ore = 'res://assets/world/item_drops/ore_drop.png';
    const category = {DropTexturePath: scrap};
    assert.equal(effectiveTexture(crate, category, {DropTexturePath: ore}), ore);
    assert.equal(effectiveTexture(crate, category, {}), scrap);
    assert.equal(effectiveTexture(crate, {}), crate);
    assert.deepEqual(dropTint(), [1, 1, 1]);
    assert.deepEqual(dropTint([1, 1, 1]), Array(3).fill(255 / 189));
    const [red, green, blue] = dropTint([.3, .15, 0]);
    assert.ok(Math.abs(red * 189 / 255 - .65) < 1e-6);
    assert.equal(green, red / 2);
    assert.equal(blue, 0);
});

test('item files and pickup groups restrict choices to matching category IDs', () => {
    const categories = 'items/item_category_definitions.yml';
    const items = 'items/materials.yml';
    const category = key => ({kind: 'categories', key, value: {Id: key}});
    const snapshot = {
        records: [category('material'), category('product'),
            {kind: 'items', key: 'water', value: {CategoryId: 'material'}},
            {kind: 'items', key: 'silicon_conductor', value: {CategoryId: 'product'}}],
        reference_rules: [
            {document: items, path: ['Items', '*', 'CategoryId'], target_kind: 'categories',
                target_where: {field: 'Id', in: ['material']}},
            {document: categories, path: ['**', 'ItemId'], target_kind: 'items'},
        ],
    };
    const choices = relationChoices(snapshot, items, ['Items', 0]);
    assert.deepEqual(choices(['Items', 0, 'CategoryId'], {}).map(o => o.value), ['material']);
    const members = relationChoices(snapshot, categories, ['Categories', 0]);
    const options = members(['Categories', 0, 'DropGroups', 0, 'Members', 0, 'ItemId'], {Id: 'material'});
    assert.deepEqual(options.map(o => o.value), ['water']);
});
