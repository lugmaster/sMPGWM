export const hullSizes = {light_hull: 'Light', medium_hull: 'Medium', heavy_hull: 'Heavy'};
export const pairedWeaponCategories = ['light_weapon', 'medium_weapon'];
export const weaponCategories = [...pairedWeaponCategories, 'heavy_weapon'];

export function canPairWeapons(first, second) {
  return !!first?.Archetype && first.Archetype === second?.Archetype &&
    pairedWeaponCategories.includes(first.CategoryId) && pairedWeaponCategories.includes(second.CategoryId);
}

// Keep EquipmentSlotDefinition.Defaults order for the ship preview's stat calculations.
const categories = new Map([
  ['engine', ['engine']],
  ['hull', Object.keys(hullSizes)],
  ['shield_generator', ['shield_generator']],
  ['reactor', ['reactor']],
  ['battery', ['battery']],
  ['hightech_slot_1', ['hightech_slot']],
  ['hightech_slot_2', ['hightech_slot']],
  ['weapon_1', pairedWeaponCategories],
  ['weapon_2', ['light_weapon']],
  ['radar_scanner', ['radar_scanner']],
  ['tool_fixture', ['tool_fixture']],
  ['tool_1', ['mining_lasers']],
  ['tool_2', ['repairing_lasers']],
]);

export const slots = [...categories.keys()];
export const weaponGroups = ['PrimaryWeapons', 'SecondaryWeapons'];
export const weaponSlots = slots.filter(slot => slot.startsWith('weapon_'));

export function equippedWeapons(equipment) {
  return equipment.filter(entry => weaponSlots.includes(entry.Slot) && entry.ItemId);
}

export function syncWeaponGroups(loadout, previousSlot, nextSlot) {
  const equipped = equippedWeapons(loadout.Equipment);
  for (const field of weaponGroups) {
    const selected = [];
    for (const key of loadout[field]) {
      const slot = key === previousSlot ? nextSlot : key;
      if (equipped.some(entry => entry.Slot === slot) && !selected.includes(slot)) selected.push(slot);
    }
    loadout[field] = selected;
  }
}

export function categoriesForSlot(slot, upgraded) {
  return slot === 'weapon_2' && upgraded ? weaponCategories : categories.get(slot) ?? [];
}

export function hasHeavyUpgrade(equipment, getItem) {
  return equipment.some(({Slot, ItemId}) =>
    (Slot === 'hightech_slot_1' || Slot === 'hightech_slot_2') && getItem(ItemId)?.HeavyWeaponUpgrade);
}
