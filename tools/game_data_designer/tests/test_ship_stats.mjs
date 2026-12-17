import assert from 'node:assert/strict';
import test from 'node:test';
import {readFileSync} from 'node:fs';
import {execFileSync} from 'node:child_process';
import {previewShip, statCatalogue} from '../frontend/ship-stats.js';

// Read actual authored definitions, independent of the C# test's resolved values.
const records = JSON.parse(execFileSync(process.env.PYTHON || 'python', ['-c', `
import json
from pathlib import Path
import yaml
from tools.game_data_designer.catalog import describe_entities, value_at
root = Path("sMPGWM.Game/assets/game_data/entities")
documents = {str(path.relative_to(root).as_posix()): yaml.safe_load(path.read_text(encoding="utf-8-sig"))
             for path in [root / "ship_definitions.yml", root / "loadouts/loadouts.yml",
                          root / "projectile_definitions.yml", root / "mass_classes.yml", *root.glob("items/*.yml")]}
records = [{"kind": r.kind, "id": i, "value": value_at(documents[r.document], r.pointer)}
           for i, r in enumerate(describe_entities(documents)) if r.kind in ("ships", "items", "loadouts", "projectiles", "flights")]
records.append({"kind": "settings", "id": "document:mass_classes.yml", "document": "mass_classes.yml",
                "value": documents["mass_classes.yml"]})
print(json.dumps(records))
`], {cwd: new URL('../../../', import.meta.url)}));

const saved = statCatalogue(records);
const preview = (catalogue = saved, loadout = 'starter') => previewShip(catalogue, 'fighter', loadout);

test('all bundled ships and loadouts match the C# runtime', () => {
  const expected = JSON.parse(readFileSync(new URL('./ship_stats_expected.json', import.meta.url)));
  assert.deepEqual(Object.keys(expected).sort(), [...saved.ships.keys()].sort());
  for (const [ship, loadouts] of Object.entries(expected)) {
    assert.deepEqual(Object.keys(loadouts).sort(), [...saved.loadouts.keys()].sort());
    for (const [loadout, values] of Object.entries(loadouts)) {
      // C# stores movement as floats and writes the shortest round-tripping decimal.
      for (const key of ['Speed', 'AfterBurnerSpeed', 'Acceleration', 'AfterBurnerAcceleration', 'RotationSpeed'])
        values[key] = Math.fround(values[key]);
      assert.deepEqual(previewShip(saved, ship, loadout).stats, values, ship + ' + ' + loadout);
    }
  }
});

test('fixed turret mounts contribute weapon stats, mass and power after a draft rename', () => {
  const ship = records.find(r => r.value.Name === 'fighter');
  const turret = records.find(r => r.value.Id === 'laser_turret_mk1');
  const data = statCatalogue(records, new Map([
    [String(ship.id), {value: {...ship.value, TurretIds: [turret.value.Id, turret.value.Id]}}],
    [String(turret.id), {value: {...turret.value, Id: 'twin_laser'}}],
  ]));
  const base = preview(), armed = preview(data);
  assert.equal(armed.stats.Mass, base.stats.Mass + 6);
  assert.equal(armed.stats.EnergyConsumption, base.stats.EnergyConsumption + 10);
  assert.equal(armed.scenarios[2].demand, base.scenarios[2].demand + 30);
  assert.equal(armed.equipment[0].weapon.dps, 30);
});

test('radar range is zero without a scanner and follows the selected loadout', () => {
  const range = result => result.rows.find(row => row.name === 'Radar range').total;
  assert.equal(range(preview()), 0);
  assert.equal(range(preview(saved, 'development')), 1500);
});

test('preview includes ship, loadout and item drafts without changing saved values', () => {
  const drafts = new Map();
  function edit(name, fields) {
    const record = records.find(r => (r.value.Name ?? r.value.Id) === name);
    drafts.set(String(record.id), {value: {...record.value, ...fields}});
  }
  edit('fighter', {StatModifiers: {Speed: 123, ShieldCapacity: 25}, Mass: 10});
  edit('ion_thruster', {Id: 'draft_engine', Speed: 102, Mass: 20});
  edit('starter', {Equipment: [{Slot: 'engine', ItemId: 'ion_thruster'}], PrimaryWeapons: []});
  const result = preview(statCatalogue(records, drafts));
  assert.equal(result.stats.Speed, 225);
  assert.equal(result.equipment[0].item.Id, 'draft_engine');
  assert.equal(result.rows.find(row => row.name === 'Speed').base, 225);
  assert.equal(result.stats.Mass, 30);
  assert.equal(result.stats.ShieldCapacity, 0);
  assert.equal(result.rows.find(row => row.name === 'Shield capacity').total, null);
  assert.equal(result.movement.massClass.Id, 'light');
  assert.equal(preview().stats.Speed, 500);
});

test('mass thresholds are inclusive at movement precision, with constant handling inside a class', () => {
  const data = structuredClone(saved);
  const ship = data.ships.get('fighter').value;
  const equipped = preview().stats.Mass - ship.Mass;
  const movement = mass => {
    ship.Mass = mass - equipped;
    return preview(data).movement;
  };
  for (const [minimum, current, previous] of [[500, 'medium', 'light'], [540, 'heavy', 'medium'], [580, 'very_heavy', 'heavy']]) {
    assert.equal(movement(minimum - .001).massClass.Id, previous);
    assert.equal(movement(minimum - .001).nextClass.MinMass, minimum);
    assert.equal(movement(minimum).massClass.Id, current);
    assert.deepEqual(movement(minimum - .000001), movement(minimum));
    assert.deepEqual(movement(minimum + 10), movement(minimum));
  }
  assert.equal(movement(1000).nextClass, undefined);
});

test('mass class drafts scale turning, both accelerations and the full brake rate without changing engine stats', () => {
  const {id, value} = saved.settings.get('mass_classes.yml');
  const custom = {Id: 'custom', MinMass: 453, RotationFactor: .5, AccelerationFactor: .25, BrakingFactor: .75};
  const drafts = new Map([[id, {value: {...value, MassClasses: [value.MassClasses[0], custom]}}]]);
  const result = preview(statCatalogue(records, drafts));
  assert.deepEqual(result.stats, preview().stats);
  assert.equal(result.movement.massClass.Id, 'custom');
  assert.equal(result.movement.nextClass, undefined);
  const effective = name => result.movement.rows.find(row => row.name === name).effective;
  assert.equal(effective('Rotation speed'), 16);
  assert.equal(effective('Acceleration'), Math.fround(1.3 / 4));
  assert.equal(effective('Afterburner acceleration'), Math.fround(1.8 / 4));
  assert.equal(effective('Braking rate at top speed'), Math.fround(Math.fround(.05 + .005 * 500) * .75));
  assert.equal(preview().movement.massClass.Id, 'light');
  custom.MinMass = 0;
  assert.throws(() => preview(statCatalogue(records, drafts)), /MinMass/);
  assert.throws(() => preview(statCatalogue(records, drafts, new Map([[id, []]]))), /Invalid draft/);
});

test('energy budget distinguishes firing demand, boost and battery exhaustion', () => {
  const data = structuredClone(saved);
  data.loadouts.get('development').value.Equipment.find(entry => entry.Slot === 'weapon_1').ItemId = 'laser_mk2';
  data.items.get('fusion_reactor').value.EnergyProduction = 229;
  const result = preview(data, 'development');
  const [idle, boost, firing, combined] = result.scenarios;
  assert.equal(idle.balance, 0);
  assert.equal(idle.duration, null);
  assert.equal(boost.extra, 4);
  const laserDemand = 6 * 2;
  assert.equal(firing.extra, laserDemand);
  assert.equal(combined.balance, -(laserDemand + 4));
  assert.equal(combined.duration, 100 / (laserDemand + 4));
  assert.equal(preview().scenarios[0].duration, 100 / 79);
  assert.equal(preview().equipment.find(entry => entry.weapon).weapon.dps, 2.8 * (60 * 60 / (236 + 90)));
});

test('area damage and reload come from the launcher', () => {
  const data = structuredClone(saved);
  data.loadouts.get('starter').value.Equipment.find(entry => entry.Slot === 'weapon_1').ItemId = 'rocket_launcher_mk1';
  const weapon = () => preview(data).equipment.find(entry => entry.weapon).weapon;
  assert.equal(weapon().damage, 120);
  assert.equal(weapon().dps, 60);
  data.items.get('rocket_launcher_mk1').value.Damage = 140;
  assert.equal(weapon().dps, 70);
  for (const [tier, damage] of [90, 142.5, 207, 283.5, 372].entries()) {
    const slot = data.loadouts.get('starter').value.Equipment.find(entry => entry.Slot === 'weapon_1');
    slot.ItemId = 'hazardous_rocket_launcher_mk' + (tier + 1);
    assert.equal(weapon().damage, damage);
    assert.equal(weapon().dps, damage / 2);
    assert.equal(weapon().maxLifetimeMs, 3000);
  }
});

test('a renamed runtime keeps its slot and contributes mass once', () => {
  const data = structuredClone(records);
  const starter = data.find(record => record.kind === 'loadouts' && record.value.Id === 'starter');
  const amp = {Slot: 'hightech_slot_1', ItemId: 'psionic_amplifier', RuntimeIds: [null, 'psionic_runtime_infection']};
  starter.value.Equipment.push(amp);
  const runtime = data.find(record => record.kind === 'items' && record.value.Id === amp.RuntimeIds[1]);
  const drafts = new Map([[String(runtime.id), {value: {...runtime.value, Id: 'custom_infection', Mass: 7}}]]);
  const result = () => preview(statCatalogue(data, drafts));
  assert.equal(result().stats.Mass, preview().stats.Mass + 15 + 7);
  amp.RuntimeIds[0] = amp.RuntimeIds[1];
  assert.throws(result, /Duplicate runtime ability/);
});

test('only hitscan weapons have a range and projectile weapons use flight time', () => {
  const data = structuredClone(saved);
  const slot = data.loadouts.get('starter').value.Equipment.find(entry => entry.Slot === 'weapon_1');
  const equipped = () => preview(data).equipment.find(entry => entry.weapon);
  slot.ItemId = 'plasma_mk1';
  assert.equal(equipped().item.Range, 800);
  assert.equal(equipped().weapon.maxLifetimeMs, undefined);
  for (const [id, lifetime] of [['rocket_launcher_mk1', 3000], ['hercules_mk1', 5000]]) {
    if (id === 'hercules_mk1') {
      const loadout = data.loadouts.get('starter').value;
      loadout.Equipment.push({Slot: 'hightech_slot_1', ItemId: 'heavy_weapon_upgrade'});
      slot.Slot = 'weapon_2';
      loadout.PrimaryWeapons = ['weapon_2'];
    }
    slot.ItemId = id;
    const {item, weapon} = equipped();
    assert.equal(item.Range, undefined);
    assert.equal(weapon.maxLifetimeMs, lifetime);
  }
});

test('lasers and consumable types share tool capacity', () => {
  const data = structuredClone(saved);
  const loadout = data.loadouts.get('starter').value;
  data.items.get('basic_tool_fixture').value.ToolSlots = 1;
  loadout.SelectedAbilities.push({Kind: 'Consumable', Key: 'repair_drone', AbilityId: 'raiseHealth'});
  assert.doesNotThrow(() => preview(data));
  loadout.Equipment.push({Slot: 'tool_1', ItemId: 'mining_laser_mk1'});
  assert.throws(() => preview(data), /Insufficient tool slots/);
});

test('tool demand is additional to installed passive demand', () => {
  const data = structuredClone(saved);
  data.loadouts.get('starter').value.Equipment.push({Slot: 'tool_1', ItemId: 'mining_laser_mk1'});
  const result = preview(data);
  assert.equal(result.stats.EnergyConsumption, preview().stats.EnergyConsumption + 5);
  assert.equal(result.scenarios[4].extra, 2);
  assert.equal(result.scenarios[5].extra, 6);
});

test('rejects invalid resolved recharge, clamps movement and rounds reload to simulation steps', () => {
  const data = structuredClone(saved);
  const initial = data.ships.get('fighter').value.StatModifiers;
  initial.RechargeTime = -5000;
  assert.throws(() => preview(data), /recharge time/);
  initial.RechargeTime = -4999;
  initial.Speed = -500;
  data.items.get('vulcan_mk1').value.Supply.ReloadDuration = 1;
  const result = preview(data);
  assert.equal(result.stats.Speed, 0);
  assert.equal(result.movement.rows.find(row => row.name === 'Braking rate at top speed').effective, null);
  assert.equal(result.stats.RechargeTime, 1);
  assert.equal(result.equipment.find(entry => entry.weapon).weapon.reloadMs, 1000 / 60);
});

test('errors identify incompatible slots, unknown references and exceeded capacity', () => {
  const data = structuredClone(saved);
  const loadout = data.loadouts.get('starter').value;
  loadout.Equipment.push({Slot: 'weapon_2', ItemId: 'invalid'});
  assert.throws(() => preview(data), /Missing item for weapon_2/);
  loadout.Equipment.at(-1).ItemId = 'ion_thruster';
  assert.throws(() => preview(data), /does not fit/);
  loadout.Equipment.at(-1).ItemId = 'hercules_mk1';
  assert.throws(() => preview(data), /requires a heavy weapon upgrade/);
});

test('high-tech modules apply flat bonuses before percentages and require distinct types', () => {
  const data = structuredClone(saved);
  const equipment = data.loadouts.get('starter').value.Equipment;
  equipment.push({Slot: 'hightech_slot_1', ItemId: 'energy_balancer'},
    {Slot: 'hightech_slot_2', ItemId: 'armore_reinforcement'});
  const result = preview(data);
  assert.equal(result.stats.EnergyProduction, (225 + 10) * 1.1);
  assert.equal(result.stats.EnergyStorage, (100 + 20) * 1.1);
  assert.equal(result.stats.Armor, (10 + 5) * 1.2);
  assert.equal(result.stats.EnergyConsumption, 151);
  equipment.at(-1).ItemId = 'energy_balancer';
  assert.throws(() => preview(data), /Duplicate high-tech module/);
});
