import {canPairWeapons, categoriesForSlot, equippedWeapons, hasHeavyUpgrade, slots, weaponGroups} from './equipment.js';

export function pathMatches(pattern, path, i = 0, j = 0) {
  if (i === pattern.length) return j === path.length;
  if (pattern[i] === '**') return pathMatches(pattern, path, i + 1, j) || (j < path.length && pathMatches(pattern, path, i, j + 1));
  return j < path.length && (pattern[i] === '*' || String(pattern[i]) === String(path[j])) && pathMatches(pattern, path, i + 1, j + 1);
}

export function valueAt(value, pointer) {
  for (const part of pointer) value = value?.[part];
  return value;
}

function loadoutEquipmentChoices(records, getDraft) {
  const items = new Map(), categories = new Map(), definitions = new Map();
  for (const record of records) {
    if (record.kind === 'items') items.set(record.key, record);
    if (record.kind === 'categories') categories.set(record.key, record);
    if (record.kind === 'equipment_categories') definitions.set(record.key, record);
  }
  const current = record => record && (getDraft?.(record.id) ?? record.value);
  function definitionFor(kind) {
    for (const record of categories.values()) {
      const category = current(record);
      if (category.ItemKind !== kind) continue;
      const definition = current(definitions.get(category.EquipmentCategoryId));
      if (definition) return definition;
    }
  }
  function weapon(id) {
    const item = current(items.get(id));
    return item && {...item, ItemKind: current(categories.get(item.CategoryId))?.ItemKind};
  }

  return (loadout, field, index) => {
    const equipment = loadout.Equipment;
    if (weaponGroups.includes(field)) {
      const weapons = equippedWeapons(equipment);
      return weapons.map(({Slot, ItemId}) => ({
        value: Slot,
        get incompatible() {
          const partner = weapons.find(other => other.Slot !== Slot && loadout[field].includes(other.Slot));
          return !!partner && !canPairWeapons(weapon(ItemId), weapon(partner.ItemId));
        },
        get label() {
          const item = current(items.get(ItemId));
          return item ? `${Slot} · Tier ${item.Tier} · ${item.DisplayName}` : Slot;
        },
      }));
    }
    const upgraded = hasHeavyUpgrade(equipment, id => current(items.get(id)));
    if (field === 'Slot') {
      const choices = [];
      for (const slot of slots) {
        if (equipment.some((entry, i) => i !== index && entry.Slot === slot)) continue;
        const definition = categoriesForSlot(slot, upgraded).map(definitionFor).find(Boolean);
        if (definition) choices.push({value: slot, label: `${definition.DisplayName} (${slot})`});
      }
      return choices;
    }

    const accepted = categoriesForSlot(equipment[index]?.Slot, upgraded).filter(definitionFor);
    if (!accepted.length) return [];
    const matches = [];
    for (const [key, record] of items) {
      const item = current(record);
      const category = current(categories.get(item.CategoryId));
      if (accepted.includes(category?.ItemKind) && definitions.has(category.EquipmentCategoryId)) matches.push({key, item});
    }
    matches.sort((a, b) => a.item.Tier - b.item.Tier ||
      a.item.DisplayName.localeCompare(b.item.DisplayName) || a.key.localeCompare(b.key));
    return matches.map(({key, item}) => ({
      value: key, label: `Tier ${item.Tier || '?'} · ${item.DisplayName} (${key})`,
    }));
  };
}

export function relationChoices(snapshot, document, prefix, getDraft, creating = false) {
  const rules = snapshot.reference_rules.filter(rule => rule.document === document);
  const equipment = prefix[0] === 'Loadouts' && loadoutEquipmentChoices(snapshot.records, getDraft);
  return (path, formValue) => {
    if (equipment && path.length === 3 && weaponGroups.includes(path[2]))
      return equipment(formValue, path[2]);
    if (equipment && path[2] === 'Equipment' && path.length === 5 && (path[4] === 'Slot' || path[4] === 'ItemId'))
      return equipment(formValue, path[4], path[3]);
    let restricted = false;
    for (const rule of rules) {
      if (!pathMatches(rule.path, path)) continue;
      if (rule.when && valueAt(formValue, [...path.slice(prefix.length, -1), rule.when.sibling]) !== rule.when.equals) {
        if (rule.only_when) restricted = true;
        continue;
      }
      const where = rule.target_where;
      const member = prefix[0] === 'Categories' && path.at(-1) === 'ItemId';
      const source = member && !creating && snapshot.records.find(row => row.kind === 'categories' && row.pointer[1] === prefix[1]);
      const targets = snapshot.records.filter(record => {
        if (record.kind !== rule.target_kind) return false;
        const value = getDraft?.(record.id) ?? record.value;
        if (member && value.CategoryId !== formValue.Id && value.CategoryId !== source?.key) return false;
        return !where || (where.in ?? [where.equals]).includes(value[where.field]);
      });
      if (rule.target_field) {
        const values = new Set(targets.map(record => record.value[rule.target_field]));
        return [...values].map(value => ({value, label: String(value)}));
      }
      if (rule.target_kind === 'enemies') {
        return targets.map(record => ({
          value: record.key,
          get label() {
            const enemy = getDraft?.(record.id) ?? record.value;
            return `Tier ${enemy.Tier || '?'} · ${enemy.Name || record.key}`;
          },
        }));
      }
      return targets.map(record => ({
        value: record.key,
        label: record.value.DisplayName || record.value.Name ? `${record.value.DisplayName || record.value.Name} (${record.key})` : String(record.key),
      }));
    }
    return restricted ? [] : null;
  };
}
