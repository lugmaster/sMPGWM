const steps = 60;
export const armorReduction = armor => 100 * (1 - 100 / (100 + Math.max(0, armor)));
const weaponCost = new Map([['light_weapon', 1], ['medium_weapon', 2], ['heavy_weapon', 3]]);
const toolCategories = new Set(['mining_lasers', 'repairing_lasers']);
const slots = ['engine', 'hull', 'shield_generator', 'reactor', 'battery', 'weapon_fixture',
  ...Array.from({length: 9}, (_, i) => 'weapon_' + (i + 1)), 'radar_scanner', 'tool_fixture',
  ...Array.from({length: 9}, (_, i) => 'tool_' + (i + 1))];

export function statCatalogue(records, drafts = new Map(), invalid = new Map()) {
  const catalogue = {ships: new Map(), loadouts: new Map(), items: new Map(), projectiles: new Map(), settings: new Map()};
  const renamedItems = new Map();
  for (const record of records) {
    if (!Object.hasOwn(catalogue, record.kind)) continue;
    const id = String(record.id);
    const draft = drafts.get(id);
    const value = draft ? draft.value : record.value;
    const key = record.kind === 'settings' ? record.document : record.kind === 'ships' ? value.Name : value.Id;
    const group = catalogue[record.kind];
    if (group.has(key)) throw new Error(`Duplicate ${record.kind} identifier “${key}”. Check the drafts.`);
    const error = draft?.conflict ? 'Conflicting draft' : draft && invalid.has(id) ? 'Invalid draft' : '';
    group.set(key, {id, value, error});
    if (record.kind === 'items' && record.value.Id !== key) renamedItems.set(record.value.Id, key);
  }
  // Apply the same reference rewrites as Store._draft_documents without editing the board.
  if (renamedItems.size) {
    for (const loadout of catalogue.loadouts.values()) {
      if (loadout.error) continue;
      const equipment = loadout.value.Equipment.map(entry => renamedItems.has(entry.ItemId)
        ? {...entry, ItemId: renamedItems.get(entry.ItemId)} : entry);
      loadout.value = {...loadout.value, Equipment: equipment};
    }
  }
  return catalogue;
}

function read(group, key, kind) {
  const record = group.get(key);
  if (!record) throw new Error(`Missing ${kind} “${key}”.`);
  if (record.error) throw new Error(`${record.error} for ${kind} “${key}”. Review the Drafts dialog.`);
  return record.value;
}

function equipmentFor(loadout, items) {
  const equipment = new Map();
  let usedWeapons = 0, usedTools = 0;
  for (const {Slot: slot, ItemId: id} of loadout.Equipment) {
    if (!slots.includes(slot)) throw new Error(`Unknown slot “${slot}”.`);
    if (equipment.has(slot)) throw new Error(`Duplicate slot “${slot}”.`);
    const item = read(items, id, `item for ${slot}`);
    const category = item.CategoryId;
    const weapon = weaponCost.has(category);
    const tool = toolCategories.has(category);
    const accepts = /^weapon_\d$/.test(slot) ? weapon : /^tool_\d$/.test(slot) ? tool : slot === category;
    if (!accepts) throw new Error(`${item.DisplayName} does not fit ${slot}.`);
    if (weapon) usedWeapons += weaponCost.get(category);
    if (tool) usedTools += item.ToolSlots;
    equipment.set(slot, item);
  }
  for (const [type, used, capacity] of [
    ['weapon', usedWeapons, equipment.get('weapon_fixture')?.WeaponSlots ?? 0],
    ['tool', usedTools, equipment.get('tool_fixture')?.ToolSlots ?? 0],
  ]) {
    if (used > capacity) throw new Error(`Insufficient ${type} slots. Need ${used}, fixture supplies ${capacity}.`);
    for (const side of ['Primary', 'Secondary']) {
      const field = side + (type === 'weapon' ? 'Weapons' : 'Tools');
      const group = new Set();
      for (const slot of loadout[field] ?? []) {
        if (!equipment.has(slot) || !slot.startsWith(type + '_') || slot.endsWith('_fixture') || group.has(slot))
          throw new Error(`Invalid or repeated slot “${slot}” in ${field}.`);
        group.add(slot);
      }
    }
  }
  // Match EquipmentStatCalculator's summation order, even after reordering the loadout.
  return slots.filter(slot => equipment.has(slot)).map(slot => ({slot, item: equipment.get(slot)}));
}

function weaponStats(item, projectiles) {
  const projectile = item.ProjectileId && read(projectiles, item.ProjectileId, 'projectile');
  const damage = projectile?.AreaDamage?.Damage ?? item.Damage;
  const rate = Math.min(steps, item.AttackSpeed);
  const supply = item.Supply;
  const magazine = supply.AmmoCapacity ?? 0;
  const ticks = magazine ? Math.max(1, Math.ceil(supply.ReloadDuration * steps / 1000)) : 0;
  const period = steps / rate;
  let shots = rate;
  // WeaponSustainedDps resets the cadence only when reloading exceeds one shot interval.
  if (magazine && ticks > Math.floor(period)) {
    const lastShot = Math.ceil((magazine - 1) * period - 1e-9);
    shots = magazine * steps / (lastShot + ticks);
  }
  return {rate, damage, maxLifetimeMs: projectile?.MaxLifetimeMs, reloadMs: ticks ? ticks * 1000 / steps : null,
    dps: shots * damage, active: rate * (supply.EnergyPerShot ?? 0)};
}

function movementStats(stats, classes) {
  // Match the single-precision movement configuration while keeping the summed stat intact.
  const mass = Math.fround(stats.Mass);
  if (stats.Mass > 1.7014117331926443e38) throw new Error('Mass exceeds the game’s numeric range.');
  if (!classes.length || classes[0].MinMass !== 0)
    throw new Error('The first mass class must start at zero.');
  const ids = new Set();
  let index = 0;
  for (const [i, entry] of classes.entries()) {
    const minimum = Math.fround(entry.MinMass);
    if (ids.has(entry.Id)) throw new Error(`Duplicate mass class “${entry.Id}”.`);
    ids.add(entry.Id);
    if (!Number.isFinite(minimum) || (i && minimum <= Math.fround(classes[i - 1].MinMass)))
      throw new Error(`Mass class “${entry.Id}” needs a higher MinMass than the previous class.`);
    for (const field of ['RotationFactor', 'AccelerationFactor', 'BrakingFactor']) {
      if (!(Math.fround(entry[field]) > 0 && entry[field] <= 1))
        throw new Error(`Mass class “${entry.Id}” requires ${field} above zero and at most one.`);
    }
    if (mass >= minimum) index = i;
  }
  const massClass = classes[index];
  const drag = Math.fround(Math.fround(.005) * stats.Speed);
  const brakeRate = Math.fround(stats.Speed * stats.Speed) > 5000 ? Math.fround(Math.fround(.05) + drag) : null;
  const rows = [];
  function add(name, base, factor) {
    rows.push({name, base, factor, effective: base == null ? null : Math.fround(base * Math.fround(factor))});
  }
  add('Rotation speed', stats.RotationSpeed, massClass.RotationFactor);
  add('Acceleration', stats.Acceleration, massClass.AccelerationFactor);
  add('Afterburner acceleration', stats.AfterBurnerAcceleration, massClass.AccelerationFactor);
  add('Braking rate at top speed', brakeRate, massClass.BrakingFactor);
  return {massClass, nextClass: classes[index + 1], rows, brakeRate};
}

export function previewShip(catalogue, shipKey, loadoutKey) {
  const ship = read(catalogue.ships, shipKey, 'ship');
  const loadout = read(catalogue.loadouts, loadoutKey, 'loadout');
  const equipment = equipmentFor(loadout, catalogue.items);
  const bySlot = new Map(equipment.map(entry => [entry.slot, entry]));
  const stats = {};
  const rows = [];

  // Loadouts contain item definitions only. Ship StatModifiers are part of base,
  // while modifier slots belong to upgraded item instances in a live game.
  function row(name, unit, intrinsic, entries, field, key, movement = false) {
    const parts = [];
    let itemTotal = 0;
    let total = intrinsic ?? 0;
    for (const {slot, item} of entries) {
      const amount = item[field] ?? 0;
      if (amount || entries.length === 1) parts.push({slot, source: item.DisplayName, amount});
      itemTotal += amount;
      total += amount;
    }
    const available = !!entries.length || field === 'Mass' || field === 'Range' || key === 'EnergyConsumption' || key === 'HealthCapacity';
    total = available ? Math.max(0, total) : 0;
    if (available && key === 'RechargeTime' && total <= 0)
      throw new Error('An installed shield generator needs a resolved recharge time above zero.');
    if (movement) total = Math.fround(total);
    if (!Number.isFinite(total)) throw new Error(`${name} exceeds the game’s numeric range.`);
    if (key) stats[key] = total;
    rows.push({name, unit, ship: available ? intrinsic : null, equipment: entries.length ? itemTotal : null, parts,
      base: available ? total : null, total: available ? total : null});
  }
  function component(slot, key, name, unit = '', field = key) {
    const entry = bySlot.get(slot);
    const intrinsic = field === key ? ship.StatModifiers[key] ?? null : null;
    row(name, unit, intrinsic, entry ? [entry] : [], field, key, slot === 'engine' && field !== 'EnergyConsumption');
  }
  row('Mass', '', ship.Mass, equipment, 'Mass', 'Mass');
  component('reactor', 'EnergyProduction', 'Production', '/s');
  row('Passive consumption', '/s', null, equipment, 'EnergyConsumption', 'EnergyConsumption');
  component('battery', 'EnergyStorage', 'Storage');
  component('engine', 'EngineEnergyConsumption', 'Engine consumption', '/s', 'EnergyConsumption');
  row('Health capacity', '', ship.Health, [], null, 'HealthCapacity');
  component('hull', 'Armor', 'Armor');
  component('shield_generator', 'ShieldCapacity', 'Shield capacity');
  component('shield_generator', 'RechargeTime', 'Shield recharge', ' ms');
  component('shield_generator', 'DownTime', 'Shield downtime', ' ms');
  component('engine', 'Speed', 'Speed');
  component('engine', 'AfterBurnerSpeed', 'Afterburner speed');
  component('engine', 'RotationSpeed', 'Rotation speed');
  component('engine', 'Acceleration', 'Acceleration');
  component('engine', 'AfterBurnerAcceleration', 'Afterburner acceleration');
  for (const [slot, field, label] of [['radar_scanner', 'Range', 'Radar range'],
    ['weapon_fixture', 'WeaponSlots', 'Weapon slots'], ['tool_fixture', 'ToolSlots', 'Tool slots']]) {
    const entry = bySlot.get(slot);
    row(label, '', null, entry ? [entry] : [], field);
  }

  let firing = 0, tools = 0;
  for (const entry of equipment) {
    const {item} = entry;
    if (weaponCost.has(item.CategoryId)) {
      entry.weapon = weaponStats(item, catalogue.projectiles);
      entry.active = entry.weapon.active;
      firing += entry.active;
    } else if (toolCategories.has(item.CategoryId)) {
      entry.active = item.EnergyPerSec;
      entry.pulseSeconds = Math.max(1, Math.ceil(item.PulseInterval * 1000 * steps / 1000)) / steps;
      tools += entry.active;
    }
    entry.share = stats.Mass ? item.Mass / stats.Mass : 0;
  }
  const boost = stats.EngineEnergyConsumption * 0.25;
  const scenarios = [
    ['Idle', 0], ['Afterburner', boost], ['Firing', firing], ['Firing + afterburner', firing + boost],
    ['Active tools', tools], ['Tools + afterburner', tools + boost],
  ].map(([label, extra]) => {
    const demand = stats.EnergyConsumption + extra;
    const balance = stats.EnergyProduction - demand;
    const duration = balance && stats.EnergyStorage ? stats.EnergyStorage / Math.abs(balance) : null;
    return {label, extra, demand, balance, duration};
  });
  const settings = read(catalogue.settings, 'mass_classes.yml', 'settings document');
  const movement = movementStats(stats, settings.MassClasses);
  return {ship, stats, rows, equipment, movement, scenarios};
}
