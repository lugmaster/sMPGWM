import assert from 'node:assert/strict';
import test from 'node:test';
import {dropTint} from '../frontend/drop-textures.js';
import {relationChoices} from '../frontend/relations.js';

test('pickup preview preserves original colors or lifts a presentation tint', () => {
    assert.deepEqual(dropTint(), [1, 1, 1]);
    assert.deepEqual(dropTint([1, 1, 1]), Array(3).fill(255 / 189));
    const [red, green, blue] = dropTint([.3, .15, 0]);
    assert.ok(Math.abs(red * 189 / 255 - .65) < 1e-6);
    assert.equal(green, red / 2);
    assert.equal(blue, 0);
});

test('items use their category’s subcategories and may share presentation IDs', () => {
    const categories = 'items/item_category_definitions.yml';
    const items = 'items/resources.yml';
    const resource = {Id: 'resource', Subcategories: [{Id: 'metal', DropPresentationId: 'iron_ore'}]};
    const snapshot = {
        records: [
            {id: 1, kind: 'categories', key: 'resource', value: resource},
            {id: 2, kind: 'categories', key: 'shard', value: {Id: 'shard', Subcategories: [{Id: 'cyan'}]}},
            {id: 3, kind: 'item_drop_presentations', key: 'iron_ore', value: {Id: 'iron_ore'}},
        ],
        reference_rules: [
            {document: items, path: ['Items', '*', 'CategoryId'], target_kind: 'categories',
                target_where: {field: 'Id', in: ['resource']}},
            {document: categories, path: ['**', 'DropPresentationId'], target_kind: 'item_drop_presentations'},
        ],
    };
    const drafts = new Map();
    const choices = relationChoices(snapshot, items, ['Items', 0], id => drafts.get(id));
    assert.deepEqual(choices(['Items', 0, 'CategoryId'], {}).map(o => o.value), ['resource']);
    const subcategories = () => choices(['Items', 0, 'SubcategoryId'], {CategoryId: 'resource'});
    assert.deepEqual(subcategories().map(o => o.value), ['metal']);
    drafts.set(1, {...resource, Subcategories: [...resource.Subcategories, {Id: 'alloy', DropPresentationId: 'iron_ore'}]});
    assert.deepEqual(subcategories().map(o => [o.value, o.presentationId]), [['metal', 'iron_ore'], ['alloy', 'iron_ore']]);
    const presentations = relationChoices(snapshot, categories, ['Categories', 0]);
    assert.deepEqual(presentations(['Categories', 0, 'Subcategories', 0, 'DropPresentationId'], resource)
        .map(o => o.value), ['iron_ore']);
});
