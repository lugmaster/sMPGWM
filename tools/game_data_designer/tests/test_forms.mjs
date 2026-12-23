import assert from 'node:assert/strict';
import {execFileSync} from 'node:child_process';
import test from 'node:test';

import {defaultValue, schemaAtPointer, validateDocument} from '../frontend/forms.js';
import {relationChoices} from '../frontend/relations.js';
import {syncWeaponGroups} from '../frontend/equipment.js';
import {allowsProperty, effectiveSchema, effectVariants, variantIndex, variantValue} from '../frontend/schema.js';

const recipeSchema = {
    type: 'object', additionalProperties: false, required: ['Recipes'],
    properties: {Recipes: {type: 'array', items: {
        type: 'object', additionalProperties: false, required: ['Id', 'Output', 'Components'],
        properties: {
            Id: {type: 'string', pattern: '\\S'},
            Output: {$ref: '#/definitions/component'},
            Components: {type: 'array', minItems: 1, items: {$ref: '#/definitions/component'}},
        },
    }}},
    definitions: {component: {
        type: 'object', additionalProperties: false, required: ['ItemId', 'Quantity'],
        properties: {ItemId: {type: 'string', minLength: 1}, Quantity: {type: 'integer', minimum: 1}},
    }},
};

test('record forms resolve references against the full document schema', () => {
    const schema = schemaAtPointer(recipeSchema, ['Recipes', 0]);
    const value = {Id: 'recipe', Output: {ItemId: 'steel', Quantity: 1}, Components: [{ItemId: 'iron', Quantity: 2}]};
    assert.equal(validateDocument(schema, value, recipeSchema).valid, true);
    value.Components[0].Quantity = 0;
    const result = validateDocument(schema, value, recipeSchema);
    assert.equal(result.valid, false);
    assert.ok(result.errors.some(error => error.path === '/Components/0/Quantity'));
});

test('default creation includes nested required lists and fixed schema values', () => {
    const schema = schemaAtPointer(recipeSchema, ['Recipes', 0]);
    const value = defaultValue(schema, recipeSchema);
    assert.deepEqual(value, {Id: '', Output: {ItemId: '', Quantity: 1}, Components: [{ItemId: '', Quantity: 1}]});
    assert.equal(validateDocument(schema, value, recipeSchema).valid, false);
    assert.equal(defaultValue({const: 'engine'}), 'engine');
});

test('conditional requirements are applied when selecting a discriminator', () => {
    const schema = {
        type: 'object', required: ['ColliderType'],
        properties: {ColliderType: {type: 'string', enum: ['provided', 'generated']}, Points: {type: 'array', minItems: 3, items: {type: 'number'}}},
        if: {properties: {ColliderType: {const: 'provided'}}}, then: {required: ['Points']},
    };
    assert.deepEqual(defaultValue(schema), {ColliderType: 'provided', Points: [0, 0, 0]});
    assert.equal(validateDocument(schema, {ColliderType: 'provided'}).valid, false);
    assert.equal(validateDocument(schema, {ColliderType: 'generated'}).valid, true);
    assert.ok(effectiveSchema(schema, {ColliderType: 'provided'}).required.includes('Points'));
});

test('creation evaluates conditions with initialized fields and finite numeric defaults', () => {
    const schema = {
        type: 'object', required: ['DeliveryType', 'Offset'],
        properties: {
            DeliveryType: {enum: ['HitScan', 'Projectile']}, ProjectileId: {type: 'string'},
            Offset: {type: 'number', minimum: -Number.MAX_VALUE, maximum: Number.MAX_VALUE},
        },
        if: {properties: {DeliveryType: {const: 'Projectile'}}},
        then: {required: ['ProjectileId']}, else: {not: {required: ['ProjectileId']}},
    };
    assert.deepEqual(defaultValue(schema), {DeliveryType: 'HitScan', Offset: 0});
    for (const type of ['integer', 'number']) {
        for (const value of [Infinity, -Infinity, NaN]) assert.equal(validateDocument({type}, value).valid, false);
    }
});

test('optional fields respect simultaneous unconditional and conditional exclusions', () => {
    const schema = {
        not: {required: ['CanStack', 'StackLimit']},
        if: {properties: {DeliveryType: {const: 'HitScan'}}},
        then: {not: {anyOf: [{required: ['ProjectileId']}, {required: ['AffectedTargets']}]}},
    };
    const item = {DeliveryType: 'HitScan', CanStack: false};
    const active = effectiveSchema(schema, item);
    for (const key of ['StackLimit', 'ProjectileId', 'AffectedTargets'])
        assert.equal(allowsProperty(active, item, key), false);
    assert.equal(allowsProperty(active, item, 'Icon'), true);
});

test('variants remain selected while their required fields are incomplete', () => {
    const variants = [
        {type: 'object', required: ['Kind', 'Value'], properties: {Kind: {enum: ['Flat']}, Value: {type: 'number', minimum: 0}}},
        {type: 'object', required: ['Kind', 'Fraction'], properties: {Kind: {enum: ['Fraction']}, Fraction: {type: 'number', minimum: 0, maximum: 1}}},
    ];
    assert.equal(variantIndex(variants, {Kind: 'Fraction'}, {}), 1);
    const invalid = validateDocument({oneOf: variants}, {Kind: 'Fraction', Fraction: 2});
    assert.equal(invalid.valid, false);
    assert.deepEqual(invalid.errors.map(error => error.path), ['/Fraction', '']);
    assert.equal(validateDocument({oneOf: variants}, {Kind: 'Fraction', Fraction: 0.5}).valid, true);
});

test('every effect kind exposes its required fields and retains only compatible values when switching', () => {
    const root = JSON.parse(execFileSync(process.env.PYTHON || 'python', ['-c', `
import json, yaml
from pathlib import Path
print(json.dumps(yaml.safe_load(Path("effect_definition_schema.yml").read_text(encoding="utf-8-sig"))))
`], {cwd: new URL('../../../sMPGWM.Game/assets/game_data/schemas/', import.meta.url)}));
    const schema = schemaAtPointer(root, ['EffectDefinitions', 0]);
    const effects = effectVariants(schema, root);
    assert.equal(effects.size, schema.oneOf.length);
    const identity = {Id: 'testEffect', DisplayName: 'Test', Description: 'Test effect'};
    let value = identity;
    for (const [kind, fields] of effects) {
        value = variantValue(fields, value, root);
        assert.equal(value.Kind, kind);
        assert.equal(value.Id, identity.Id);
        for (const key of fields.required) assert.ok(Object.hasOwn(value, key), kind + '.' + key);
        for (const key of Object.keys(value)) assert.ok(Object.hasOwn(fields.properties, key), kind + '.' + key);
    }

    const shield = variantValue(effects.get('ShieldBlock'), value, root);
    assert.deepEqual(shield, {...identity, Kind: 'ShieldBlock', EnergyPerSec: 25, Reduction: 0.7,
        AccelerationFactor: 0.5, RotationFactor: 0.5});
    assert.equal(validateDocument(schema, shield, root).valid, true);
    for (const key of ['EnergyPerSec', 'Reduction', 'AccelerationFactor', 'RotationFactor']) {
        const invalid = validateDocument(schema, {...shield, [key]: 0}, root);
        assert.ok(invalid.errors.some(error => error.path === '/' + key));
    }
    shield.EnergyPerSec = 42;
    assert.deepEqual(variantValue(effects.get('Cloak'), shield, root), {...identity, Kind: 'Cloak', EnergyPerSec: 42});
    const damage = variantValue(effects.get('DealDamage'), {...identity, Amount: {Kind: 'Flat', Value: 5}}, root);
    assert.equal(typeof damage.Amount, 'number');
});

test('tuple values preserve individual item constraints', () => {
    const schema = {type: 'array', minItems: 4, maxItems: 4, additionalItems: false,
        items: [{type: 'integer', minimum: 0}, {type: 'integer', minimum: 0}, {enum: [64, 128]}, {enum: [64, 128]}]};
    assert.deepEqual(defaultValue(schema), [0, 0, 64, 64]);
    assert.equal(validateDocument(schema, [0, 0, 65, 64]).valid, false);
    assert.equal(validateDocument(schema, [0, 0, 128, 64]).valid, true);
});

test('optional nullable values differ from absent and invalid values', () => {
    const schema = {type: 'object', properties: {Icon: {type: ['string', 'null'], pattern: '^Icons\\.'}}, additionalProperties: false};
    for (const value of [{}, {Icon: null}, {Icon: 'Icons.Test'}]) assert.equal(validateDocument(schema, value).valid, true);
    assert.equal(validateDocument(schema, {Icon: ''}).valid, false);
    assert.equal(validateDocument(schema, {Extra: true}).valid, false);
});

test('dependencies and mutually exclusive properties use the actual schema rules', () => {
    const schema = {type: 'object', properties: {CanStack: {type: 'boolean'}, StackLimit: {type: 'integer', minimum: 2}},
        not: {required: ['CanStack', 'StackLimit']}};
    assert.equal(validateDocument(schema, {CanStack: true, StackLimit: 2}).valid, false);
    assert.equal(validateDocument(schema, {StackLimit: 2}).valid, true);
});

test('spawning definitions read enemy tiers from data and keep the reference key through draft renames', () => {
    const document = 'spawning_definition.yml';
    const prefix = ['SpawningDefinitions', 0];
    const snapshot = {
        records: [
            {id: 1, kind: 'enemies', key: 'scout', value: {Name: 'scout', Tier: 4}},
            {id: 2, kind: 'enemies', key: 'raider', value: {Name: 'raider', Tier: 4}},
            {id: 3, kind: 'ships', key: 'player', value: {Name: 'player'}},
        ],
        reference_rules: [{document, path: ['**', 'ShipId'], target_kind: 'enemies'}],
    };
    const drafts = new Map();
    const options = relationChoices(snapshot, document, prefix, id => drafts.get(id));
    const choices = options([...prefix, 'Spawnings', 1, 'ShipId'], {});
    assert.equal(options([...prefix, 'Spawnings', 1, 'SpawningId'], {}), null);
    assert.deepEqual(choices, [{value: 'scout', label: 'Tier 4 · scout'}, {value: 'raider', label: 'Tier 4 · raider'}]);
    drafts.set(2, {Name: 'corsair', Tier: 3});
    assert.deepEqual(choices[1], {value: 'raider', label: 'Tier 3 · corsair'});
});

function loadoutPicker(records, equipment, drafts = new Map()) {
    const document = 'loadouts/loadouts.yml';
    const prefix = ['Loadouts', 1];
    const reference_rules = [{document, path: ['**', 'ItemId'], target_kind: 'items'}];
    const options = relationChoices({reference_rules, records}, document, prefix, id => drafts.get(id));
    return (index, field = 'ItemId') => options([...prefix, 'Equipment', index, field], {Equipment: equipment});
}

test('loadout slots use existing equipment definitions and keep the runtime slot keys', () => {
    const equipment = [{Slot: 'radar_scanner'}, {Slot: ''}];
    const options = loadoutPicker([
        {kind: 'equipment_categories', key: 'radar_system', value: {DisplayName: 'Scanners'}},
        {kind: 'equipment_categories', key: 'repairing_tool', value: {DisplayName: 'Repairing Tools'}},
        {kind: 'categories', key: 'salvaged_radar', value: {ItemKind: 'radar_scanner', EquipmentCategoryId: 'radar_system'}},
        {kind: 'categories', key: 'repairing_lasers', value: {ItemKind: 'repairing_lasers', EquipmentCategoryId: 'repairing_tool'}},
        {kind: 'categories', key: 'engine', value: {ItemKind: 'engine', EquipmentCategoryId: 'missing'}},
        {kind: 'items', key: 'scanner', value: {CategoryId: 'salvaged_radar', DisplayName: 'Scanner', Tier: 1}},
        {kind: 'items', key: 'laser', value: {CategoryId: 'repairing_lasers', DisplayName: 'Laser', Tier: 2}},
        {kind: 'items', key: 'thruster', value: {CategoryId: 'engine', DisplayName: 'Thruster', Tier: 1}},
    ], equipment);
    const repair = {value: 'tool_2', label: 'Repairing Tools (tool_2)'};
    assert.deepEqual(options(0, 'Slot'), [{value: 'radar_scanner', label: 'Scanners (radar_scanner)'}, repair]);
    assert.deepEqual(options(1, 'Slot'), [repair]);
    assert.deepEqual(options(0), [{value: 'scanner', label: 'Tier 1 · Scanner (scanner)'}]);
    assert.deepEqual(options(1), []);
    equipment[1].Slot = 'tool_2';
    assert.deepEqual(options(1), [{value: 'laser', label: 'Tier 2 · Laser (laser)'}]);
    equipment[1].Slot = 'engine';
    assert.deepEqual(options(1), []);
});

test('loadout hulls sort by numeric tier then name and preserve reference keys across drafts', () => {
    const drafts = new Map();
    const options = loadoutPicker([
        {kind: 'equipment_categories', key: 'hull', value: {DisplayName: 'Hulls'}},
        ...['light_hull', 'medium_hull', 'heavy_hull'].map(key =>
            ({kind: 'categories', key, value: {ItemKind: key, EquipmentCategoryId: 'hull'}})),
        {id: 1, kind: 'items', key: 'heavy', value: {CategoryId: 'heavy_hull', DisplayName: 'Alloy', Tier: 5}},
        {id: 2, kind: 'items', key: 'medium', value: {CategoryId: 'medium_hull', DisplayName: 'Titanium', Tier: 2}},
        {id: 3, kind: 'items', key: 'light', value: {CategoryId: 'light_hull', DisplayName: 'Aluminum', Tier: 2}},
        {id: 4, kind: 'items', key: 'kit', value: {CategoryId: 'kit', DisplayName: 'Kit'}},
    ], [{Slot: 'hull'}], drafts);
    assert.deepEqual(options(0).map(option => option.value), ['light', 'medium', 'heavy']);
    drafts.set(1, {Id: 'renamed', CategoryId: 'heavy_hull', DisplayName: 'Steel', Tier: 1});
    assert.deepEqual(options(0)[0], {value: 'heavy', label: 'Tier 1 · Steel (heavy)'});
});

test('loadout weapon choices follow both high-tech slots and the current upgrade', () => {
    const equipment = [{Slot: 'weapon_1'}, {Slot: 'weapon_2'}, {Slot: 'hightech_slot_2', ItemId: ''}];
    const records = [
        {kind: 'equipment_categories', key: 'weapon', value: {DisplayName: 'Weapons'}},
        {kind: 'items', key: 'upgrade', value: {CategoryId: 'hightech_slot', HeavyWeaponUpgrade: true}},
    ];
    for (const [index, key] of ['light_weapon', 'medium_weapon', 'heavy_weapon'].entries()) {
        records.push({kind: 'categories', key, value: {ItemKind: key, EquipmentCategoryId: 'weapon'}},
            {kind: 'items', key, value: {CategoryId: key, DisplayName: key, Tier: index + 1}});
    }
    const options = loadoutPicker(records, equipment);
    const weapons = index => options(index).map(option => option.value);
    assert.deepEqual(weapons(1), ['light_weapon']);
    equipment[2].ItemId = 'upgrade';
    for (const slot of ['hightech_slot_1', 'hightech_slot_2']) {
        equipment[2].Slot = slot;
        assert.deepEqual(weapons(0), ['light_weapon', 'medium_weapon']);
        assert.deepEqual(weapons(1), ['light_weapon', 'medium_weapon', 'heavy_weapon']);
    }
});

test('firing group checkboxes allow pairs with matching light or medium archetypes only', () => {
    const records = [
        ...['light_weapon', 'medium_weapon', 'heavy_weapon'].map(key =>
            ({kind: 'categories', key, value: {ItemKind: key}})),
        {id: 1, kind: 'items', key: 'first', value: {Archetype: 'Laser', CategoryId: 'light_weapon'}},
        {id: 2, kind: 'items', key: 'second', value: {Archetype: 'SMG', CategoryId: 'light_weapon'}},
    ];
    const loadout = {Equipment: [{Slot: 'weapon_1', ItemId: 'first'}, {Slot: 'weapon_2', ItemId: 'second'}],
        PrimaryWeapons: ['weapon_1'], SecondaryWeapons: []};
    const drafts = new Map();
    const options = relationChoices({reference_rules: [], records}, 'loadouts/loadouts.yml', ['Loadouts', 0], id => drafts.get(id));
    const primary = options(['Loadouts', 0, 'PrimaryWeapons'], loadout);
    assert.equal(primary[1].incompatible, true);
    assert.equal(options(['Loadouts', 0, 'SecondaryWeapons'], loadout)[1].incompatible, false);
    drafts.set(2, {CategoryId: 'medium_weapon', Archetype: 'Laser'});
    assert.equal(primary[1].incompatible, false);
    drafts.set(2, {CategoryId: 'heavy_weapon', Archetype: 'Laser'});
    assert.equal(primary[1].incompatible, true);
});

test('firing groups follow a moved weapon, stay independent and allow no weapons', () => {
    const first = {Slot: 'weapon_1', ItemId: 'vulcan_mk1'};
    const loadout = {Equipment: [first, {Slot: 'weapon_2', ItemId: first.ItemId}],
        PrimaryWeapons: ['weapon_1', 'weapon_2'], SecondaryWeapons: ['weapon_1']};
    loadout.Equipment.pop();
    syncWeaponGroups(loadout);
    assert.deepEqual(loadout.PrimaryWeapons, ['weapon_1']);
    assert.deepEqual(loadout.SecondaryWeapons, ['weapon_1']);
    first.Slot = 'weapon_2';
    syncWeaponGroups(loadout, 'weapon_1', 'weapon_2');
    assert.deepEqual(loadout.PrimaryWeapons, ['weapon_2']);
    assert.deepEqual(loadout.SecondaryWeapons, ['weapon_2']);
    first.Slot = 'engine';
    first.ItemId = '';
    syncWeaponGroups(loadout, 'weapon_2', 'engine');
    assert.deepEqual(loadout.PrimaryWeapons, []);
    assert.deepEqual(loadout.SecondaryWeapons, []);
});

test('equipment tier relation choices keep numeric values', () => {
    const snapshot = {
        records: [{kind: 'equipment_tiers', key: 2, value: {Tier: 2, ShardSlots: 1}}],
        reference_rules: [{document: 'items.yml', path: ['Items', '*', 'Tier'], target_kind: 'equipment_tiers'}],
    };
    const choices = relationChoices(snapshot, 'items.yml', ['Items', 0])(['Items', 0, 'Tier'], {Tier: 2});
    assert.deepEqual(choices, [{value: 2, label: '2'}]);
    assert.equal(validateDocument({type: 'integer', minimum: 1}, choices[0].value).valid, true);
    assert.equal(relationChoices(snapshot, 'qualities.yml', [])(['ModifierSlots', 0, 'Tier'], {}), null);
});

test('quality choices follow the ingredient selected in each inventory slot', () => {
    const document = 'loadouts/starting_inventories.yml';
    const path = ['StartingInventories', '*', 'Items', '*', 'QualityId'];
    const snapshot = {
        records: [
            {kind: 'shard_qualities', key: 'pristine', value: {}},
            {kind: 'stardust_qualities', key: 'pure', value: {}},
        ],
        reference_rules: [
            {document, path, target_kind: 'shard_qualities', when: {sibling: 'ItemId', equals: 'shard'}, only_when: true},
            {document, path, target_kind: 'stardust_qualities', when: {sibling: 'ItemId', equals: 'dust'}, only_when: true},
        ],
    };
    const prefix = ['StartingInventories', 1];
    const options = relationChoices(snapshot, document, prefix);
    const value = {Items: [{ItemId: 'dust'}, {ItemId: 'shard'}, {ItemId: 'engine'}]};
    const qualities = index => options([...prefix, 'Items', index, 'QualityId'], value).map(option => option.value);
    assert.deepEqual(qualities(0), ['pure']);
    assert.deepEqual(qualities(1), ['pristine']);
    assert.deepEqual(qualities(2), []);
    value.Items[0].ItemId = 'shard';
    assert.deepEqual(qualities(0), ['pristine']);
});

test('ingredient modifier choices obey the operation constraint supplied by the catalogue', () => {
    const snapshot = {
        records: [
            {kind: 'modifiers', key: 'flat_health', value: {Operation: 'Flat'}},
            {kind: 'modifiers', key: 'increased_health', value: {Operation: 'Increased'}},
        ],
        reference_rules: [
            {document: 'shards.yml', path: ['ShardDefinitions', '*', 'OfferedModifierIds', '*'], target_kind: 'modifiers',
                target_where: {field: 'Operation', equals: 'Flat'}},
            {document: 'stardust.yml', path: ['StardustDefinitions', '*', 'OfferedModifierIds', '*'], target_kind: 'modifiers',
                target_where: {field: 'Operation', equals: 'Increased'}},
        ],
    };
    assert.deepEqual(relationChoices(snapshot, 'shards.yml', ['ShardDefinitions', 0])(
        ['ShardDefinitions', 0, 'OfferedModifierIds', 0], {}), [{value: 'flat_health', label: 'flat_health'}]);
    assert.deepEqual(relationChoices(snapshot, 'stardust.yml', ['StardustDefinitions', 0])(
        ['StardustDefinitions', 0, 'OfferedModifierIds', 0], {}), [{value: 'increased_health', label: 'increased_health'}]);
});
