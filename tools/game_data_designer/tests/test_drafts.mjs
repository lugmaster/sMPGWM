import test from 'node:test';
import assert from 'node:assert/strict';
import {DraftWorkspace, equalValue} from '../frontend/drafts.js';
import {pathMatches, relationChoices} from '../frontend/relations.js';

const storage = () => {
  const data = new Map();
  return {getItem: key => data.get(key) ?? null, setItem: (key, value) => data.set(key, value)};
};
const record = (value = {Name: 'fighter', Health: 150}) => ({id: 1, key: 'fighter', document: 'ships.yml', value});

test('drafts survive reload and unrelated refresh', () => {
  const data = storage();
  const first = new DraftWorkspace('db1', data);
  first.edit(record(), {Name: 'fighter', Health: 200});
  const next = new DraftWorkspace('db1', data);
  next.reconcile([record(), {...record(), id: 2}]);
  assert.equal(next.drafts.get('1').value.Health, 200);
  assert.equal(next.blocked, false);
  assert.deepEqual(next.payload(), [{id: 1, value: {Name: 'fighter', Health: 200}}]);
});

test('reloading a one-weapon loadout draft drops the removed mount and preserves other edits', () => {
  const data = storage();
  const saved = {...record(), kind: 'loadouts', document: 'loadouts/loadouts.yml', key: 'development',
    value: {StartingCurrency: 10, Equipment: [{Slot: 'weapon_1', ItemId: 'vulcan_mk2'}, {Slot: 'weapon_2', ItemId: 'hercules_mk1'}],
      PrimaryWeapons: ['weapon_1'], SecondaryWeapons: ['weapon_2']}};
  const edited = {...saved.value, StartingCurrency: 20, Equipment: [{Slot: 'weapon_1', ItemId: 'vulcan_mk1'}]};
  new DraftWorkspace('db1', data).edit(saved, edited);
  const restored = new DraftWorkspace('db1', data);
  restored.reconcile([saved]);
  const expected = [{id: saved.id, value: {...edited, SecondaryWeapons: []}}];
  assert.deepEqual(restored.payload(), expected);
  assert.deepEqual(new DraftWorkspace('db1', data).payload(), expected);
  assert.deepEqual(restored.drafts.get('1').base.SecondaryWeapons, ['weapon_2']);
  assert.deepEqual(saved.value.SecondaryWeapons, ['weapon_2']);
});

test('external changes require explicit conflict resolution', () => {
  const drafts = new DraftWorkspace('db1', storage());
  drafts.edit(record(), {Name: 'fighter', Health: 200});
  drafts.reconcile([record({Name: 'fighter', Health: 175})]);
  assert.equal(drafts.blocked, true);
  assert.equal(drafts.drafts.get('1').base.Health, 150);
  assert.equal(drafts.drafts.get('1').conflict.Health, 175);
  drafts.keepDraft(1);
  assert.equal(drafts.blocked, false);
  assert.equal(drafts.drafts.get('1').base.Health, 175);
  assert.equal(drafts.drafts.get('1').value.Health, 200);
});

test('deleted records keep recoverable drafts but block commit', () => {
  const drafts = new DraftWorkspace('db1', storage());
  drafts.edit(record(), {Name: 'fighter', Health: 200});
  drafts.reconcile([]);
  assert.equal(drafts.blocked, true);
  drafts.keepDraft(1);
  assert.equal(drafts.blocked, true);
  drafts.discard(1);
  assert.equal(drafts.blocked, false);
});

test('database identities isolate drafts and all occurrences share one draft', () => {
  const data = storage();
  const first = new DraftWorkspace('db1', data);
  first.edit(record(), {Name: 'fighter', Health: 200});
  first.edit(record(), {Name: 'fighter', Health: 220});
  assert.equal(first.drafts.size, 1);
  assert.equal(first.drafts.get('1').base.Health, 150);
  assert.equal(new DraftWorkspace('db2', data).drafts.size, 0);
});

test('reverting or receiving an already-saved draft clears it', () => {
  const drafts = new DraftWorkspace('db1', storage());
  drafts.edit(record(), {Name: 'fighter', Health: 200});
  drafts.edit(record(), record().value);
  assert.equal(drafts.drafts.size, 0);
  drafts.edit(record(), {Name: 'fighter', Health: 200});
  drafts.reconcile([record({Name: 'fighter', Health: 200})]);
  assert.equal(drafts.drafts.size, 0);
  assert.equal(equalValue({a: 1, b: [2]}, {b: [2], a: 1}), true);
});

test('relation choices match nested wildcard paths and conditional references', () => {
  assert.equal(pathMatches(['**', 'ItemId'], ['Recipes', 0, 'Output', 'ItemId']), true);
  const choices = relationChoices({reference_rules: [
    {document: 'loadouts.yml', path: ['Loadouts', '*', 'SelectedAbilities', '*', 'Key'], target_kind: 'items', when: {sibling: 'Kind', equals: 'Consumable'}},
  ], records: [{kind: 'items', key: 'kit', value: {DisplayName: 'Kit'}}]}, 'loadouts.yml', ['Loadouts', 0]);
  assert.equal(choices(['Loadouts', 0, 'SelectedAbilities', 0, 'Key'], {SelectedAbilities: [{Kind: 'Equipment'}]}), null);
  assert.equal(choices(['Loadouts', 0, 'SelectedAbilities', 0, 'Key'], {SelectedAbilities: [{Kind: 'Consumable'}]})[0].value, 'kit');
});

test('commit clears only submitted drafts and retains another tab edits', () => {
  const data = storage();
  const first = new DraftWorkspace('db1', data);
  first.edit(record(), {Name: 'fighter', Health: 200});
  const submitted = first.payload();
  const other = new DraftWorkspace('db1', data);
  other.edit(record(), {Name: 'fighter', Health: 220});
  other.edit({...record(), id: 2}, {Name: 'second', Health: 300});
  first.clearCommitted(submitted);
  assert.equal(first.drafts.size, 2);
  assert.equal(first.drafts.get('1').value.Health, 220);
  first.edit({...record(), id: 3}, {Name: 'third', Health: 250});
  other.edit({...record(), id: 2}, {Name: 'second', Health: 350});
  assert.equal(other.drafts.size, 3);
});
