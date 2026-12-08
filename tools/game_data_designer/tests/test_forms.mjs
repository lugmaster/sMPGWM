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
