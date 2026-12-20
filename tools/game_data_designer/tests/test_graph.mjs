import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import test from 'node:test';
import {relationChoices} from '../frontend/relations.js';

const source = await readFile(new URL('../frontend/graph.js', import.meta.url), 'utf8');
const {matchesPath, buildGraphIndex, buildForest, expansionKey, layoutForest, pruneExpanded} =
    await import(`data:text/javascript;base64,${Buffer.from(source).toString('base64')}`);

function fixture() {
    return {
        records: [
            {id: 1, kind: 'recipes', key: 'widget_recipe', key_field: 'Id', document: 'recipes.yml', pointer: ['Recipes', 0],
                value: {Id: 'widget_recipe', Output: {ItemId: 'widget'}, RequiredComponents: [{ItemId: 'steel'}]}},
            {id: 2, kind: 'recipes', key: 'steel_recipe', key_field: 'Id', document: 'recipes.yml', pointer: ['Recipes', 1],
                value: {Id: 'steel_recipe', Output: {ItemId: 'steel'}, RequiredComponents: [{ItemId: 'iron_ore'}]}},
            {id: 3, kind: 'items', key: 'widget', key_field: 'Id', document: 'products.yml', pointer: ['Items', 0], value: {Id: 'widget'}},
            {id: 4, kind: 'items', key: 'steel', key_field: 'Id', document: 'materials.yml', pointer: ['Items', 0], value: {Id: 'steel'}},
            {id: 5, kind: 'items', key: 'iron_ore', key_field: 'Id', document: 'resources.yml', pointer: ['Items', 0], value: {Id: 'iron_ore'}},
        ],
        reference_rules: [{document: 'recipes.yml', path: ['**', 'ItemId'], target_kind: 'items'}],
    };
}

test('relationship patterns support wildcards without matching sibling names', () => {
    assert.equal(matchesPath(['**', 'ItemId'], ['Recipes', 0, 'Output', 'ItemId']), true);
    assert.equal(matchesPath(['Loadouts', '*', 'Items', '*'], ['Loadouts', 3, 'Items', 2]), true);
    assert.equal(matchesPath(['**', 'ItemId'], ['Recipes', 0, 'NotItemId']), false);
    assert.equal(matchesPath(['Items', '*'], ['Items', 0, 'Id']), false);
});

test('a shared GameType is one choice with one link per definition, including draft renames', () => {
    const snapshot = {
        records: [
            {id: 1, kind: 'celestials', key: 'sun_one', value: {GameType: 'sun'}, pointer: ['Celestials', 0]},
            {id: 2, kind: 'celestials', key: 'sun_two', value: {GameType: 'sun'}, pointer: ['Celestials', 1]},
            {id: 3, kind: 'celestial_resources', key: 'sun', document: 'resources.yml',
                value: {GameType: 'sun'}, pointer: ['Celestials', 0]},
        ],
        reference_rules: [{document: 'resources.yml', path: ['Celestials', '*', 'GameType'],
            target_kind: 'celestials', target_field: 'GameType'}],
    };
    const choices = relationChoices(snapshot, 'resources.yml', ['Celestials', 0]);
    assert.deepEqual(choices(['Celestials', 0, 'GameType']), [{value: 'sun', label: 'sun'}]);
    const draft = id => id === 1 ? {GameType: 'star'} : undefined;
    const edges = buildGraphIndex(snapshot, draft).edges.get('3');
    assert.deepEqual(edges.map(edge => edge.targetId), ['1', '2']);
    assert.notEqual(expansionKey(['3'], edges[0]), expansionKey(['3'], edges[1]));
    snapshot.records[2].value.GameType = 'star';
    assert.deepEqual(buildGraphIndex(snapshot, draft).edges.get('3').map(edge => edge.targetId), ['1']);
});

test('recipe components can expand through producing recipes down to resources', () => {
    const index = buildGraphIndex(fixture());
    const expanded = new Set();
    const component = index.edges.get('1').find(edge => edge.targetId === '4');
    const materialPath = JSON.parse(expansionKey(['1'], component));
    expanded.add(JSON.stringify(materialPath));
    const producer = index.edges.get('4').find(edge => edge.reverse);
    assert.equal(producer.targetId, '2');
    const producerPath = JSON.parse(expansionKey(materialPath, producer));
    expanded.add(JSON.stringify(producerPath));
    const resource = index.edges.get('2').find(edge => edge.targetId === '5');
    expanded.add(expansionKey(producerPath, resource));
    const roots = buildForest(index, 'recipes.yml', expanded);
    assert.equal(roots.length, 2);
    assert.equal(roots[0].children[0].record.id, 4);
    assert.equal(roots[0].children[0].children[0].record.id, 2);
    assert.equal(roots[0].children[0].children[0].children[0].record.id, 5);
});

test('reverse producer cycles end at a visible terminal occurrence', () => {
    const index = buildGraphIndex(fixture());
    const output = index.edges.get('1').find(edge => edge.targetId === '3');
    const productPath = JSON.parse(expansionKey(['1'], output));
    const producer = index.edges.get('3')[0];
    const expanded = new Set([JSON.stringify(productPath), expansionKey(productPath, producer)]);
    const roots = buildForest(index, 'recipes.yml', expanded);
    const cycle = roots[0].children[0].children[0];
    assert.equal(cycle.cycle, true);
    assert.equal(cycle.ancestorKey, '["1"]');
    assert.equal(cycle.children.length, 0);
});

test('edited and newly added relationships resolve against current draft values', () => {
    const snapshot = fixture();
    const draft = structuredClone(snapshot.records[0].value);
    draft.RequiredComponents[0].ItemId = 'iron_ore';
    draft.RequiredComponents.push({ItemId: 'widget'});
    const index = buildGraphIndex(snapshot, id => id === 1 ? draft : undefined);
    const components = index.edges.get('1').filter(edge => edge.pointer[0] === 'RequiredComponents');
    assert.deepEqual(components.map(edge => edge.targetId), ['5', '3']);
});

test('conditional consumable keys are only relationships for the matching kind', () => {
    const snapshot = fixture();
    snapshot.records.push({id: 6, kind: 'loadouts', key: 'starter', key_field: 'Id', document: 'loadouts.yml', pointer: ['Loadouts', 0],
        value: {Id: 'starter', SelectedAbilities: [{Kind: 'Equipment', Key: 'widget'}, {Kind: 'Consumable', Key: 'widget'}]}});
    snapshot.reference_rules.push({document: 'loadouts.yml', path: ['Loadouts', '*', 'SelectedAbilities', '*', 'Key'],
        target_kind: 'items', when: {sibling: 'Kind', equals: 'Consumable'}});
    const index = buildGraphIndex(snapshot);
    assert.equal(index.edges.get('6').length, 1);
    assert.deepEqual(index.edges.get('6')[0].pointer, ['SelectedAbilities', 1, 'Key']);
});

test('refresh keeps expansion paths until one of their records was deleted', () => {
    const snapshot = fixture();
    const index = buildGraphIndex(snapshot);
    const edge = index.edges.get('1')[0];
    const key = expansionKey(['1'], edge);
    const expanded = new Set([key]);
    snapshot.records[0].key = 'new_name';
    const refreshed = buildGraphIndex(snapshot);
    assert.deepEqual([...pruneExpanded(expanded, refreshed.records)], [key]);
    refreshed.records.delete(edge.targetId);
    assert.equal(pruneExpanded(expanded, refreshed.records).size, 0);
});

test('variable height branches do not overlap and all roots share the top row', () => {
    const index = buildGraphIndex(fixture());
    const expanded = new Set(index.edges.get('1').map(edge => expansionKey(['1'], edge)));
    const roots = buildForest(index, 'recipes.yml', expanded);
    const heights = new Map([[roots[0].key, 700], [roots[1].key, 900]]);
    for (const child of roots[0].children) heights.set(child.key, 400);
    const layout = layoutForest(roots, heights);
    const first = layout.positions.get(roots[0].key);
    const second = layout.positions.get(roots[1].key);
    assert.equal(first.y, second.y);
    assert.ok(second.x >= first.x + first.width);
    const children = roots[0].children.map(node => layout.positions.get(node.key));
    assert.ok(children[0].y >= 1000);
    assert.ok(children[1].x >= children[0].x + children[0].width);
});

test('integer equipment tiers resolve graph edges and draft identities', () => {
    const snapshot = {
        records: [
            {id: 1, kind: 'items', key: 'laser', key_field: 'Id', document: 'weapons.yml', pointer: ['Items', 0], value: {Id: 'laser', Tier: 2}},
            {id: 2, kind: 'equipment_tiers', key: 2, key_field: 'Tier', document: 'tiers.yml', pointer: ['EquipmentTierDefinitions', 0], value: {Tier: 2, ShardSlots: 1}},
        ],
        reference_rules: [{document: 'weapons.yml', path: ['Items', '*', 'Tier'], target_kind: 'equipment_tiers'}],
    };
    assert.equal(buildGraphIndex(snapshot).edges.get('1')[0].targetId, '2');
    snapshot.records[0].value.Tier = 3;
    const index = buildGraphIndex(snapshot, id => id === 2 ? {Tier: 3, ShardSlots: 1} : undefined);
    assert.equal(index.edges.get('1')[0].targetId, '2');
});
