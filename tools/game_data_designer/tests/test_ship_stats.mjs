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
                          root / "projectile_definitions.yml", root / "damage_sources.yml",
                          root / "mass_classes.yml", root / "weapon_archetypes.yml", *root.glob("items/*.yml")]}
records = [{"kind": r.kind, "id": i, "value": value_at(documents[r.document], r.pointer)}
           for i, r in enumerate(describe_entities(documents)) if r.kind in ("ships", "items", "categories", "loadouts", "projectiles", "damage", "weapon_archetypes")]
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

test('a pair uses the slower weapon and one bonus even on both triggers, excluding turrets', () => {
  const {id, value} = saved.weapon_archetypes.get('Laser');
  const drafts = new Map([[id, {value: {...value, Id: 'PulseLaser', SetBonusPercent: 25}}]]);
  const data = statCatalogue(structuredClone(records), drafts);
  const loadout = data.loadouts.get('starter').value;
  data.ships.get('fighter').value.TurretIds = ['laser_turret_mk1'];
  loadout.Equipment.find(entry => entry.Slot === 'weapon_1').ItemId = 'laser_mk2';
  loadout.Equipment.push({Slot: 'weapon_2', ItemId: 'laser_mk1'});
  loadout.SecondaryWeapons = ['weapon_2'];
  const weapons = () => preview(data).equipment.filter(entry => entry.weapon).map(entry => entry.weapon);
  assert.deepEqual(weapons().map(w => w.dps), [30, 48, 4.15 * 8]);
  loadout.SecondaryWeapons.push('weapon_1');
  assert.deepEqual(weapons().map(w => w.dps), [30, 60, 4.15 * 1.25 * 6]);
  loadout.PrimaryWeapons.push('weapon_2');
  assert.deepEqual(weapons().map(w => [w.damage, w.rate, w.active]), [[6, 5, 10], [10, 6, 12], [4.15 * 1.25, 6, 12]]);
  assert.equal(preview(data).scenarios[2].extra, 34);
  loadout.Equipment.at(-1).ItemId = 'vulcan_mk1';
  assert.throws(weapons, /same archetype/);
});

test('paired DPS waits for both magazines and counts simultaneous reloads once', () => {
  const data = structuredClone(saved);
  const loadout = data.loadouts.get('starter').value;
  loadout.Equipment.push({Slot: 'weapon_2', ItemId: 'vulcan_mk2'});
  loadout.PrimaryWeapons.push('weapon_2');
  function check(rate, shots, ticks) {
    const pair = preview(data).equipment.filter(entry => entry.weapon);
    for (const {item, weapon} of pair) {
      assert.equal(weapon.rate, rate);
      assert.ok(Math.abs(weapon.dps - shots * 60 / ticks * (item.Damage * 1.1)) < 1e-9);
    }
  }
  check(15, 80, 316 + 90);
  const first = data.items.get('vulcan_mk1').value;
  const second = data.items.get('vulcan_mk2').value;
  Object.assign(first.Supply, {AmmoCapacity: 4, ReloadDuration: 100});
  Object.assign(second.Supply, {AmmoCapacity: 6, ReloadDuration: 150});
  // Twelve volleys include two 6-tick waits, two 9-tick waits and eight standard intervals.
  check(15, 12, 2 * 6 + 2 * 9 + 8 * 4);
  loadout.PrimaryWeapons.reverse();
  check(15, 12, 62);
  first.AttackSpeed = 17;
  check(17, 12, 2 * 6 + 2 * 9 + 8 * 60 / 17);
  second.Supply.AmmoCapacity = 4;
  check(17, 4, 11 + 9);
  second.Supply.AmmoCapacity = 6;
  first.Supply.ReloadDuration = 50;
  check(17, 6, 18 + 9);
  first.Supply = {Mode: 'Energy', EnergyPerShot: 1};
  check(17, 6, 18 + 9);
});

test('radar range is zero without a scanner and follows the selected loadout', () => {
  const data = structuredClone(saved);
  const starter = data.loadouts.get('starter').value;
  starter.Equipment = starter.Equipment.filter(entry => entry.Slot !== 'radar_scanner');
  const range = result => result.rows.find(row => row.name === 'Radar range').total;
  assert.equal(range(preview(data)), 0);
  assert.equal(range(preview(data, 'development')), 3850);
});

test('preview includes ship, loadout and item drafts without changing saved values', () => {
  const drafts = new Map();
  function edit(name, fields) {
    const record = records.find(r => (r.value.Name ?? r.value.Id) === name);
    drafts.set(String(record.id), {value: {...record.value, ...fields}});
  }
  edit('fighter', {StatModifiers: {Speed: 123, ShieldCapacity: 25}, Mass: 10});
  edit('ion_thruster', {Id: 'draft_engine', Speed: 102, Mass: 20});
  edit('starter', {Equipment: [{Slot: 'engine', ItemId: 'ion_thruster'}], PrimaryWeapons: [], SecondaryWeapons: []});
  const result = preview(statCatalogue(records, drafts));
  assert.equal(result.stats.Speed, 225);
  assert.equal(result.equipment[0].item.Id, 'draft_engine');
  assert.equal(result.rows.find(row => row.name === 'Speed').base, 225);
  assert.equal(result.stats.Mass, 30);
  assert.equal(result.stats.ShieldCapacity, 0);
  assert.equal(result.stats.ShieldRegenerationPerSecond, 0);
  assert.equal(result.stats.ShieldRecoveryPerSecond, 0);
  assert.equal(result.stats.EnergyPerShieldPoint, 0);
  assert.equal(result.scenarios.some(s => s.label.startsWith('Shield')), false);
  assert.equal(result.rows.find(row => row.name === 'Shield capacity').total, null);
  assert.equal(result.movement.massClass.Id, 'very_light');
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
  for (const [minimum, current, previous] of [
    [460, 'light', 'very_light'], [500, 'medium', 'light'], [540, 'heavy', 'medium'], [580, 'very_heavy', 'heavy'],
  ]) {
    assert.equal(movement(minimum - .001).massClass.Id, previous);
    assert.equal(movement(minimum - .001).nextClass.MinMass, minimum);
    assert.equal(movement(minimum).massClass.Id, current);
    assert.deepEqual(movement(minimum - .000001), movement(minimum));
    assert.deepEqual(movement(minimum + 10), movement(minimum));
  }
  assert.equal(movement(1000).nextClass, undefined);
});

test('fighter_m mass classes follow the equipped hull and tier', () => {
  const data = structuredClone(saved);
  const loadout = data.loadouts.get('starter').value;
  const items = [...data.items.values()].map(record => record.value);
  for (let tier = 1; tier <= 5; tier++) {
    function item(category, select = () => true) {
      const matches = items.filter(i => i.Tier === tier && i.CategoryId === category && select(i));
      assert.equal(matches.length, 1, `Tier ${tier} ${category}`);
      return matches[0].Id;
    }
    const core = {
      engine: item('engine'), shield_generator: item('shield_generator', i => i.Abilities[0].AbilityId === 'shieldBlock'),
      reactor: item('reactor'),
      battery: item('battery'), radar_scanner: item('radar_scanner'), tool_fixture: item('tool_fixture'),
      tool_1: item('mining_lasers'), tool_2: item('repairing_lasers'), weapon_1: 'plasma_mk' + tier,
    };
    for (const [hull, upgraded, standardClass, lighterClass] of [
      ['light_hull', false, 'light', 'very_light'],
      ['medium_hull', false, 'medium', 'light'],
      ['heavy_hull', false, 'heavy', 'medium'],
      ['heavy_hull', true, 'very_heavy', 'heavy'],
    ]) {
      const gear = {...core, hull: item(hull), weapon_2: (upgraded ? 'hercules_mk' : 'vulcan_mk') + tier};
      if (upgraded) {
        gear.hightech_slot_1 = item('hightech_slot', i => i.Archetype === 'ArmorReinforcement');
        gear.hightech_slot_2 = item('hightech_slot', i => i.Archetype === 'HeavyWeaponUpgrade');
      }
      loadout.Equipment = Object.entries(gear).map(([Slot, ItemId]) => ({Slot, ItemId}));
      const {movement, stats} = previewShip(data, 'fighter_m', 'starter');
      assert.equal(movement.massClass.Id, tier === 1 || (upgraded && tier < 5) ? standardClass : lighterClass,
        `Tier ${tier} ${hull} with ${gear.weapon_2} weighs ${stats.Mass}`);
    }
  }
});

test('mass class drafts scale turning, both accelerations and the full brake rate without changing engine stats', () => {
  const {id, value} = saved.settings.get('mass_classes.yml');
  const custom = {Id: 'custom', MinMass: preview().stats.Mass, RotationFactor: .5, AccelerationFactor: .25, BrakingFactor: .75};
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
  assert.equal(preview().movement.massClass.Id, 'medium');
  custom.MinMass = 0;
  assert.throws(() => preview(statCatalogue(records, drafts)), /MinMass/);
  assert.throws(() => preview(statCatalogue(records, drafts, new Map([[id, []]]))), /Invalid draft/);
});

test('energy budget distinguishes firing demand, boost and battery exhaustion', () => {
  const data = structuredClone(saved);
  const equipment = data.loadouts.get('development').value.Equipment;
  equipment.find(entry => entry.Slot === 'engine').ItemId = 'impuls_thruster';
  equipment.find(entry => entry.Slot === 'weapon_1').ItemId = 'laser_mk2';
  data.items.get('neutron_reactor').value.EnergyProduction = preview(data, 'development').stats.EnergyConsumption;
  const result = preview(data, 'development');
  const [idle, boost, firing, combined] = result.scenarios;
  assert.equal(idle.balance, 0);
  assert.equal(idle.duration, null);
  assert.equal(boost.extra, 9);
  const laserDemand = 6 * 2;
  assert.equal(firing.extra, laserDemand);
  assert.equal(combined.balance, -(laserDemand + 9));
  assert.equal(combined.duration, 100 / (laserDemand + 9));
  assert.equal(preview().scenarios[0].duration, 100 / 12);
  assert.equal(preview().equipment.find(entry => entry.weapon).weapon.dps, 2.8 * (80 * 60 / (316 + 90)));
});

test('afterburner demand is a flat extra cost independent of passive engine draw', () => {
  const data = structuredClone(saved);
  const engine = data.items.get('ion_thruster').value;
  const passive = preview().stats.EnergyConsumption;
  for (const cost of [0, 7.1, 21]) {
    engine.AfterBurnerEnergyConsumption = cost;
    const {equipment, scenarios, stats} = preview(data);
    assert.equal(stats.EnergyConsumption, passive);
    assert.equal(equipment.find(entry => entry.slot === 'engine').active, cost);
    assert.equal(scenarios[1].extra, cost);
    assert.equal(scenarios[1].demand, passive + cost);
  }
  engine.EnergyConsumption = Number.MAX_VALUE;
  engine.AfterBurnerEnergyConsumption = Number.MAX_VALUE;
  assert.throws(() => preview(data), /Afterburner energy demand/);
});

test('area damage and reload come from the launcher', () => {
  const data = structuredClone(saved);
  data.loadouts.get('starter').value.Equipment.find(entry => entry.Slot === 'weapon_1').ItemId = 'rocket_launcher_mk1';
  const weapon = () => preview(data).equipment.find(entry => entry.weapon).weapon;
  assert.equal(weapon().damage, 120);
  assert.equal(weapon().dps, 60);
  assert.equal(weapon().shieldDps, 48);
  assert.equal(weapon().hullDps, 60);
  assert.equal(weapon().source.ArmorPenetrationPercent, 0);
  assert.equal(weapon().source.AllowArmorPenetrationModifiers, false);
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

test('damage source and projectile drafts independently change DPS and blast radius', () => {
  const source = saved.damage.get('explosive');
  const rocket = saved.projectiles.get('standard_rocket');
  const drafts = new Map([
    [source.id, {value: {...source.value, Id: 'custom_explosive', ShieldDamageMultiplier: 1.5,
      HullDamageMultiplier: .5, ArmorPenetrationPercent: 12, AllowArmorPenetrationModifiers: true}}],
    [rocket.id, {value: {...rocket.value, Id: 'custom_rocket', BlastRadius: 175}}],
  ]);
  const data = statCatalogue(structuredClone(records), drafts);
  const slot = data.loadouts.get('starter').value.Equipment.find(entry => entry.Slot === 'weapon_1');
  slot.ItemId = 'rocket_launcher_mk1';
  const weapon = () => preview(data).equipment.find(entry => entry.slot === 'weapon_1').weapon;
  const shot = weapon();
  assert.equal(shot.shieldDps, shot.dps * 1.5);
  assert.equal(shot.hullDps, shot.dps * .5);
  assert.equal(shot.source.ArmorPenetrationPercent, 12);
  assert.equal(shot.source.AllowArmorPenetrationModifiers, true);
  assert.equal(shot.blastRadius, 175);
  data.items.get(slot.ItemId).value.DamageSource = 'armor_piercing';
  assert.equal(weapon().source.ArmorPenetrationPercent, 15);
  assert.equal(weapon().blastRadius, 175);
  assert.equal(saved.items.get(slot.ItemId).value.DamageSource, 'explosive');
});

test('all hull sizes contribute armor through the same slot', () => {
  const data = structuredClone(saved);
  const slot = data.loadouts.get('starter').value.Equipment.find(entry => entry.Slot === 'hull');
  for (const category of ['light_hull', 'medium_hull', 'heavy_hull']) {
    const hull = records.find(record => record.value.CategoryId === category).value;
    slot.ItemId = hull.Id;
    assert.equal(preview(data).stats.Armor, hull.Armor);
  }
  slot.ItemId = 'ion_thruster';
  assert.throws(() => preview(data), /does not fit hull/);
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
  const equipment = data.loadouts.get('starter').value.Equipment;
  const primary = equipment.find(entry => entry.Slot === 'weapon_1');
  primary.ItemId = 'plasma_mk1';
  data.items.get('plasma_mk1').value.Range = 1000;
  const plasma = preview(data).equipment.find(entry => entry.slot === 'weapon_1');
  assert.equal(plasma.item.Range, 1000);
  assert.equal(plasma.weapon.maxLifetimeMs, undefined);
  equipment.push({Slot: 'hightech_slot_1', ItemId: 'heavy_weapon_upgrade'});
  primary.ItemId = 'rocket_launcher_mk1';
  equipment.push({Slot: 'weapon_2', ItemId: 'hercules_mk1'});
  const result = preview(data);
  for (const [slot, lifetime] of [['weapon_1', 3000], ['weapon_2', 5000]]) {
    const {item, weapon} = result.equipment.find(entry => entry.slot === slot);
    assert.equal(item.Range, undefined);
    assert.equal(weapon.maxLifetimeMs, lifetime);
  }
});

test('a renamed projectile draft changes flight time only for weapons that fire it', () => {
  const {id, value} = saved.projectiles.get('standard_rocket');
  const drafts = new Map([[id, {value: {...value, Id: 'custom_rocket', MaxLifetimeMs: 1250}}]]);
  const data = statCatalogue(structuredClone(records), drafts);
  const slot = data.loadouts.get('starter').value.Equipment.find(entry => entry.Slot === 'weapon_1');
  const weapon = () => preview(data).equipment.find(entry => entry.slot === 'weapon_1').weapon;
  slot.ItemId = 'rocket_launcher_mk1';
  assert.equal(weapon().maxLifetimeMs, 1250);
  slot.ItemId = 'hazardous_rocket_launcher_mk1';
  assert.equal(weapon().maxLifetimeMs, saved.projectiles.get('hazardous_rocket').value.MaxLifetimeMs);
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
  assert.equal(result.stats.EnergyConsumption, preview().stats.EnergyConsumption + 2);
  assert.equal(result.scenarios[4].extra, 2);
  assert.equal(result.scenarios[5].extra, 2 + result.stats.AfterBurnerEnergyConsumption);
});

test('only normal shield regeneration adds to passive and firing demand', () => {
  const data = structuredClone(saved);
  const generator = data.items.get('electromagnetic_deflector').value;
  generator.ShieldRegenerationPerSecond = 5;
  generator.ShieldRecoveryPerSecond = 12.5;
  data.loadouts.get('starter').value.Equipment.find(entry => entry.Slot === 'weapon_1').ItemId = 'laser_mk2';
  const passive = preview(data).stats.EnergyConsumption;
  for (const cost of [1, 0.25, 0]) {
    generator.EnergyPerShieldPoint = cost;
    const {stats, scenarios, equipment} = preview(data);
    const idle = scenarios[0];
    assert.equal(stats.ShieldRegenerationPerSecond, 5);
    assert.equal(stats.ShieldRecoveryPerSecond, 12.5);
    assert.equal(idle.demand, passive);
    assert.equal(equipment.find(e => e.slot === 'shield_generator').active, 5 * cost);
    assert.equal(scenarios.find(s => s.label === 'Shield regeneration').demand, idle.demand + 5 * cost);
    const recovery = scenarios.find(s => s.label === 'Free shield recovery');
    assert.equal(recovery.extra, 0);
    assert.equal(recovery.balance, idle.balance);
    assert.equal(recovery.duration, idle.duration);
    const firing = scenarios.find(s => s.label === 'Firing');
    assert.equal(scenarios.find(s => s.label === 'Firing + shield regeneration').demand, firing.demand + 5 * cost);
    const firingRecovery = scenarios.find(s => s.label === 'Firing + free shield recovery');
    assert.equal(firingRecovery.demand, firing.demand);
    assert.equal(firingRecovery.duration, firing.duration);
  }
  generator.EnergyPerShieldPoint = 1;
  for (const balance of [0, -1]) {
    data.items.get('neutron_reactor').value.EnergyProduction = passive + balance;
    const recovery = preview(data).scenarios.find(s => s.label === 'Free shield recovery');
    assert.equal(recovery.balance, balance);
  }
});

test('shield budgets validate recovery and normal cost independently', () => {
  const data = structuredClone(saved);
  const generator = data.items.get('electromagnetic_deflector').value;
  generator.EnergyPerShieldPoint = Number.MAX_VALUE / 8;
  assert.doesNotThrow(() => preview(data));
  generator.EnergyPerShieldPoint = Number.MAX_VALUE;
  assert.throws(() => preview(data), /Shield energy demand/);
  generator.EnergyPerShieldPoint = 0;
  generator.ShieldRegenerationPerSecond = Number.MAX_VALUE;
  assert.doesNotThrow(() => preview(data));
  generator.ShieldRecoveryPerSecond = Infinity;
  assert.throws(() => preview(data), /Shield recovery exceeds/);
});

test('rejects invalid resolved regeneration, clamps movement and rounds reload to simulation steps', () => {
  const data = structuredClone(saved);
  const initial = data.ships.get('fighter').value.StatModifiers;
  initial.ShieldRegenerationPerSecond = -4;
  assert.throws(() => preview(data), /regeneration must be above zero/);
  initial.ShieldRegenerationPerSecond = -3;
  initial.ShieldRecoveryPerSecond = -12;
  assert.throws(() => preview(data), /recovery must be above zero/);
  initial.ShieldRecoveryPerSecond = -1;
  initial.Speed = -500;
  data.items.get('vulcan_mk1').value.Supply.ReloadDuration = 1;
  const result = preview(data);
  assert.equal(result.stats.Speed, 0);
  assert.equal(result.movement.rows.find(row => row.name === 'Braking rate at top speed').effective, null);
  assert.equal(result.stats.ShieldRegenerationPerSecond, 1);
  assert.equal(result.stats.ShieldRecoveryPerSecond, 11);
  assert.equal(result.equipment.find(entry => entry.weapon).weapon.reloadMs, 1000 / 60);
});

test('errors identify incompatible slots, unknown references and exceeded capacity', () => {
  const data = structuredClone(saved);
  const slot = {Slot: 'weapon_2', ItemId: 'invalid'};
  data.loadouts.get('starter').value.Equipment.push(slot);
  assert.throws(() => preview(data), /Missing item for weapon_2/);
  slot.ItemId = 'ion_thruster';
  assert.throws(() => preview(data), /does not fit/);
  slot.ItemId = 'hercules_mk1';
  assert.throws(() => preview(data), /requires a heavy weapon upgrade/);
});

test('high-tech modules apply flat bonuses before percentages and require distinct types', () => {
  const data = structuredClone(saved);
  const equipment = data.loadouts.get('starter').value.Equipment;
  equipment.push({Slot: 'hightech_slot_1', ItemId: 'energy_balancer'},
    {Slot: 'hightech_slot_2', ItemId: 'armor_reinforcement'});
  const result = preview(data);
  const base = preview().stats;
  assert.equal(result.stats.EnergyProduction, (base.EnergyProduction + 10) * 1.1);
  assert.equal(result.stats.EnergyStorage, (base.EnergyStorage + 20) * 1.1);
  assert.equal(result.stats.Armor, (base.Armor + 5) * 1.2);
  assert.equal(result.stats.EnergyConsumption, base.EnergyConsumption + 5);
  equipment.at(-1).ItemId = 'energy_balancer';
  assert.throws(() => preview(data), /Duplicate high-tech module/);
  equipment.at(-2).ItemId = 'armor_reinforcement';
  equipment.at(-1).ItemId = 'armor_reinforcement_mk2';
  assert.throws(() => preview(data), /Duplicate high-tech module/);
});

test('changing category labels preserves the ship stat preview', () => {
  const drafts = new Map(records.filter(r => r.kind === 'categories').map(record =>
    [String(record.id), {value: {...record.value, DisplayName: 'Custom ' + record.value.DisplayName}}]));
  const renamed = preview(statCatalogue(records, drafts));
  assert.deepEqual(renamed.stats, preview().stats);
  assert.deepEqual(renamed.scenarios, preview().scenarios);
});
