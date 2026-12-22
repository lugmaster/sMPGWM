const steps = 60;
export const armorReduction = armor => 100 * (1 - 100 / (100 + Math.max(0, armor)));
const weaponCategories = new Set(['light_weapon', 'medium_weapon', 'heavy_weapon']);
export const hullSizes = {light_hull: 'Light', medium_hull: 'Medium', heavy_hull: 'Heavy'};
const toolCategories = new Set(['mining_lasers', 'repairing_lasers']);
const slots = ['engine', 'hull', 'shield_generator', 'reactor', 'battery', 'hightech_slot_1', 'hightech_slot_2',
  'weapon_1', 'weapon_2', 'radar_scanner', 'tool_fixture', 'tool_1', 'tool_2'];
const categories = {hightech_slot_1: 'hightech_slot', hightech_slot_2: 'hightech_slot',
  tool_1: 'mining_lasers', tool_2: 'repairing_lasers'};

export function statCatalogue(records, drafts = new Map(), invalid = new Map()) {
  const catalogue = {ships: new Map(), loadouts: new Map(), items: new Map(), projectiles: new Map(), flights: new Map(), settings: new Map()};
  const renames = {items: new Map(), projectiles: new Map(), flights: new Map()};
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
    if (renames[record.kind] && record.value.Id !== key) renames[record.kind].set(record.value.Id, key);
  }
  // Apply the same reference rewrites as Store._draft_documents without editing the board.
  if (renames.items.size) {
    const renamed = id => renames.items.get(id) ?? id;
    for (const ship of catalogue.ships.values()) {
      if (!ship.error && ship.value.TurretIds)
        ship.value = {...ship.value, TurretIds: ship.value.TurretIds.map(renamed)};
    }
    for (const loadout of catalogue.loadouts.values()) {
      if (loadout.error) continue;
      const equipment = loadout.value.Equipment.map(entry => ({
        ...entry, ItemId: renamed(entry.ItemId), RuntimeIds: entry.RuntimeIds?.map(renamed),
      }));
      loadout.value = {...loadout.value, Equipment: equipment};
    }
  }
  for (const [changes, records, field] of [[renames.projectiles, catalogue.items, 'ProjectileId'],
    [renames.flights, catalogue.projectiles, 'FlightId']]) {
    if (!changes.size) continue;
    for (const record of records.values()) {
      if (!record.error && changes.has(record.value[field]))
        record.value = {...record.value, [field]: changes.get(record.value[field])};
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
  const consumables = loadout.SelectedAbilities.filter(entry => entry.Kind === 'Consumable');
  let usedTools = new Set(consumables.map(entry => entry.Key)).size;
  for (const {Slot: slot, ItemId: id, RuntimeIds: runtimes = []} of loadout.Equipment) {
    if (!slots.includes(slot)) throw new Error(`Unknown slot “${slot}”.`);
    if (equipment.has(slot)) throw new Error(`Duplicate slot “${slot}”.`);
    const item = read(items, id, `item for ${slot}`);
    const category = item.CategoryId;
    const accepts = slot === 'weapon_1' || slot === 'weapon_2' ? weaponCategories.has(category)
      : slot === 'hull' ? Object.hasOwn(hullSizes, category)
      : (categories[slot] ?? slot) === category;
    if (!accepts) throw new Error(item.DisplayName + ' does not fit ' + slot + '.');
    if (toolCategories.has(category)) usedTools++;
    if (runtimes.length > (item.RuntimeSlots?.Count ?? 0)) throw new Error('Too many runtimes in ' + slot + '.');
    let mass = item.Mass;
    const skills = new Set(item.Abilities?.map(entry => entry.AbilityId));
    for (const runtimeId of runtimes) {
      if (runtimeId === null) continue;
      const runtime = read(items, runtimeId, 'runtime');
      if (runtime.CategoryId !== item.RuntimeSlots.CategoryId)
        throw new Error(runtime.DisplayName + ' does not fit ' + item.DisplayName + '.');
      const skill = runtime.Abilities[0].AbilityId;
      if (skills.has(skill)) throw new Error('Duplicate runtime ability ' + skill + '.');
      skills.add(skill);
      mass += runtime.Mass;
    }
    equipment.set(slot, mass === item.Mass ? item : {...item, Mass: mass});
  }
  const first = equipment.get('hightech_slot_1'), second = equipment.get('hightech_slot_2');
  if (first && second && first.Archetype === second.Archetype) throw new Error('Duplicate high-tech module ' + first.Id + '.');
  const upgraded = first?.HeavyWeaponUpgrade || second?.HeavyWeaponUpgrade;
  if (equipment.get('weapon_1')?.CategoryId === 'heavy_weapon')
    throw new Error('Heavy weapons do not fit weapon_1.');
  if (equipment.has('weapon_2') && !upgraded && equipment.get('weapon_2').CategoryId !== 'light_weapon')
    throw new Error('The second mount requires a heavy weapon upgrade for medium or heavy weapons.');
  if (usedTools > (equipment.get('tool_fixture')?.ToolSlots ?? 0)) throw new Error('Insufficient tool slots.');
  for (const field of ['PrimaryWeapons', 'SecondaryWeapons']) {
    const group = new Set();
    for (const slot of loadout[field] ?? []) {
      if (!equipment.has(slot) || !slot.startsWith('weapon_') || group.has(slot))
        throw new Error('Invalid or repeated slot ' + slot + ' in ' + field + '.');
      group.add(slot);
    }
  }
  // Match EquipmentStatCalculator's summation order, even after reordering the loadout.
  return slots.filter(slot => equipment.has(slot)).map(slot => ({slot, item: equipment.get(slot)}));
}

function weaponStats(item, {projectiles, flights}) {
  const projectile = item.ProjectileId && read(projectiles, item.ProjectileId, 'projectile');
  const flight = projectile && read(flights, projectile.FlightId, 'flight');
  const damage = item.Damage;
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
  return {rate, damage, maxLifetimeMs: flight?.MaxLifetimeMs, reloadMs: ticks ? ticks * 1000 / steps : null,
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
  const equipment = (ship.TurretIds ?? []).map((id, index) => {
    const item = read(catalogue.items, id, 'turret');
    if (item.CategoryId !== 'turret') throw new Error(item.DisplayName + ' is not a turret.');
    return {slot: 'turret_' + (index + 1), item};
  });
  equipment.push(...equipmentFor(loadout, catalogue.items));
  const bySlot = new Map(equipment.map(entry => [entry.slot, entry]));
  const modules = equipment.filter(entry => entry.item.CategoryId === 'hightech_slot');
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
    if (entries.length && ['Armor', 'EnergyProduction', 'EnergyStorage'].includes(key)) {
      let flat = 0, fraction = 0;
      for (const {item} of modules) {
        flat += item[key + 'Flat'] ?? 0;
        fraction += item[key + 'Fraction'] ?? 0;
      }
      const subtotal = total + flat;
      for (const {slot, item} of modules) {
        const amount = (item[key + 'Flat'] ?? 0) + subtotal * (item[key + 'Fraction'] ?? 0);
        if (amount) parts.push({slot, source: item.DisplayName, amount});
        itemTotal += amount;
      }
      total = subtotal * (1 + fraction);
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
    ['tool_fixture', 'ToolSlots', 'Tool slots']]) {
    const entry = bySlot.get(slot);
    row(label, '', null, entry ? [entry] : [], field);
  }

  let firing = 0, tools = 0;
  for (const entry of equipment) {
    const {item} = entry;
    if (weaponCategories.has(item.CategoryId) || item.CategoryId === 'turret') {
      entry.weapon = weaponStats(item, catalogue);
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
    ['Active tools', tools], ['Tools + afterburner', tools + boost], ['Weapons + tools', firing + tools],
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
