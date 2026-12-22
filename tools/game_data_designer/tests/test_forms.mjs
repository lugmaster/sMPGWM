import assert from 'node:assert/strict';
import test from 'node:test';

import {defaultValue, schemaAtPointer, validateDocument} from '../frontend/forms.js';
import {effectiveSchema, variantIndex} from '../frontend/schema.js';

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

test('variants remain selected while their required fields are incomplete', () => {
    const variants = [
        {type: 'object', required: ['Kind', 'Value'], properties: {Kind: {enum: ['Flat']}, Value: {type: 'number', minimum: 0}}},
        {type: 'object', required: ['Kind', 'Fraction'], properties: {Kind: {enum: ['Fraction']}, Fraction: {type: 'number', minimum: 0, maximum: 1}}},
    ];
    assert.equal(variantIndex(variants, {Kind: 'Fraction'}, {}), 1);
    assert.equal(validateDocument({oneOf: variants}, {Kind: 'Fraction', Fraction: 2}).valid, false);
    assert.equal(validateDocument({oneOf: variants}, {Kind: 'Fraction', Fraction: 0.5}).valid, true);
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

test('spawning definitions read enemy tiers from data and keep the reference key through draft renames', async () => {
    const {relationChoices} = await import('../frontend/relations.js');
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

test('equipment tier relation choices keep numeric values', async () => {
    const {relationChoices} = await import('../frontend/relations.js');
    const snapshot = {
        records: [{kind: 'equipment_tiers', key: 2, value: {Tier: 2, ShardSlots: 1}}],
        reference_rules: [{document: 'items.yml', path: ['Items', '*', 'Tier'], target_kind: 'equipment_tiers'}],
    };
    const choices = relationChoices(snapshot, 'items.yml', ['Items', 0])(['Items', 0, 'Tier'], {Tier: 2});
    assert.deepEqual(choices, [{value: 2, label: '2'}]);
    assert.equal(validateDocument({type: 'integer', minimum: 1}, choices[0].value).valid, true);
    assert.equal(relationChoices(snapshot, 'qualities.yml', [])(['ModifierSlots', 0, 'Tier'], {}), null);
});

test('quality choices follow the ingredient selected in each inventory slot', async () => {
    const {relationChoices} = await import('../frontend/relations.js');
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

test('ingredient modifier choices obey the operation constraint supplied by the catalogue', async () => {
    const {relationChoices} = await import('../frontend/relations.js');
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
