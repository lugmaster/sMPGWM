import {hullSizes} from './equipment.js';
import {armorReduction, previewShip, statCatalogue} from './ship-stats.js';

const $ = id => document.getElementById(id);
const numbers = new Intl.NumberFormat('en', {maximumFractionDigits: 5});
const dashed = '—';
const format = (value, unit = '') => value == null ? dashed : numbers.format(value) + unit;
const percent = share => format(Math.round(share * 10000) / 100, '%');
const sign = value => value > 0 ? 'surplus' : value < 0 ? 'deficit' : '';
const massClassName = entry => entry.Id.replaceAll('_', ' ').replace(/\b[a-z]/g, letter => letter.toUpperCase());

function element(tag, text, className) {
  const node = document.createElement(tag);
  if (text != null) node.textContent = text;
  if (className) node.className = className;
  return node;
}

function balance(value) {
  return element('strong', (value > 0 ? '+' : '') + format(value, '/s'), sign(value));
}

function table(container, name, headers) {
  const section = element('section');
  const box = element('div', null, 'stats-table');
  const grid = element('table');
  grid.createCaption().textContent = name;
  const header = grid.createTHead().insertRow();
  for (const label of headers) header.append(element('th', label));
  box.append(grid);
  section.append(box);
  container.append(section);
  return grid;
}

function appendRow(body, cells) {
  const row = body.insertRow();
  for (const cell of cells) row.insertCell().append(cell);
}

function breakdown(row, ship) {
  if (row.total == null || (!row.parts.length && row.ship == null)) return row.name;
  const details = element('details');
  details.append(element('summary', row.name));
  if (row.ship != null) details.append(element('p', `${ship} · ${format(row.ship, row.unit)}`));
  for (const part of row.parts)
    details.append(element('p', `${part.source} (${part.slot}) · ${format(part.amount, row.unit)}`));
  if (row.name === 'Armor') {
    const current = armorReduction(row.total);
    const next = armorReduction(row.total + 10);
    details.append(element('p', `Damage reduction with 10 more armor · ${next.toFixed(2)}% (+${(next - current).toFixed(2)} percentage points)`));
  }
  return details;
}

function renderStats(container, result) {
  const grid = table(container, 'Resolved stats', ['Stat', 'Ship', 'Equipment', 'Base', 'Modifiers', 'Total']);
  const body = grid.createTBody();
  for (const row of result.rows) {
    const total = row.name === 'Armor' && row.total != null
      ? `${format(row.total)} (${armorReduction(row.total).toFixed(2)}%)` : format(row.total, row.unit);
    appendRow(body, [breakdown(row, result.ship.Name), format(row.ship, row.unit),
      format(row.equipment, row.unit), format(row.base, row.unit), dashed, element('strong', total)]);
  }
  const headers = grid.tHead.rows[0].cells;
  const rows = [...body.rows];
  for (const [index, key] of ['name', 'ship', 'equipment', 'base', null, 'total'].entries()) {
    if (!key) continue;
    const header = headers[index];
    const button = element('button', header.textContent);
    button.onclick = () => {
      const descending = header.ariaSort === 'ascending';
      for (const other of headers) other.removeAttribute('aria-sort');
      header.ariaSort = descending ? 'descending' : 'ascending';
      const order = result.rows.map((row, i) => ({value: row[key], tr: rows[i]}));
      order.sort((a, b) => {
        if (a.value == null || b.value == null) return Number(a.value == null) - Number(b.value == null);
        const delta = key === 'name' ? a.value.localeCompare(b.value) : a.value - b.value;
        return descending ? -delta : delta;
      });
      body.replaceChildren(...order.map(entry => entry.tr));
    };
    header.replaceChildren(button);
  }
  grid.parentElement.after(element('p', 'Expand a stat to inspect its sources. Base includes the ship’s initial values. Loadout presets have no upgrade slots filled or active effects.', 'muted'));
}

function renderMovement(container, {movement, stats}) {
  const {massClass, nextClass, rows, brakeRate} = movement;
  const grid = table(container, `Movement · ${massClassName(massClass)}`, ['Stat', 'Base', 'Class factor', 'Effective']);
  const body = grid.createTBody();
  for (const {name, base, factor, effective} of rows)
    appendRow(body, [name, format(base), percent(factor), element('strong', format(effective))]);
  const boundary = nextClass ? `${massClassName(nextClass)} starts at a total mass of ${format(nextClass.MinMass)}.` : 'Highest mass class.';
  const braking = brakeRate == null ? 'Normal top speed is below the braking threshold.'
    : `Braking rate varies with speed. The table uses the unboosted top speed of ${format(stats.Speed)}.`;
  grid.parentElement.after(element('p', `${boundary} ${braking}`, 'muted'));
}

function renderEnergy(container, result) {
  const grid = table(container, 'Energy budget', ['Scenario', 'Extra demand', 'Total demand', 'Net energy', 'Battery']);
  const body = grid.createTBody();
  for (const scenario of result.scenarios) {
    const {label, extra, demand, balance: net, duration} = scenario;
    const battery = duration == null ? dashed : format(Math.round(duration * 100) / 100, net > 0 ? ' s to fill' : ' s to empty');
    appendRow(body, [label, format(extra, '/s'), format(demand, '/s'), balance(net), battery]);
  }
  const note = element('p', 'Estimates use average demand for all equipped weapons or lasers in each scenario. Battery times assume continuous demand over the full battery capacity.', 'muted');
  grid.parentElement.after(note);
  if (result.stats.ShieldCapacity > 0) {
    note.after(
      element('p', 'Recovery rows assume recovery has started. At the end of downtime, production must exceed continuous demand before shield regeneration. Individual shots are excluded. Otherwise the shield stays empty until a surplus returns, then regenerates normally.', 'muted'),
      element('p', `The generator’s active draw applies to normal regeneration. Recovery restores ${format(result.stats.ShieldRecoveryPerSecond)} points per second for no extra energy until it has restored one full shield, even across hits. Passive draw still applies.`, 'muted'),
    );
  }
}

function renderEquipment(container, result) {
  const {ship, stats, equipment} = result;
  const grid = table(container, 'Mass & energy by slot', ['Slot', 'Source', 'Mass', 'Share', 'Production', 'Passive', 'Active']);
  const body = grid.createTBody();
  appendRow(body, ['ship', ship.Name, format(ship.Mass), percent(stats.Mass ? ship.Mass / stats.Mass : 0),
    format(stats.EnergyProduction ? ship.StatModifiers.EnergyProduction : null, '/s'), dashed, dashed]);
  for (const {slot, item, share, active} of equipment) {
    const source = slot === 'hull' ? `${item.DisplayName} (${hullSizes[item.CategoryId]})` : item.DisplayName;
    appendRow(body, [slot, source, format(item.Mass), percent(share), format(item.EnergyProduction, '/s'),
      format(item.EnergyConsumption, '/s'), format(active, '/s')]);
  }
  const weapons = equipment.filter(entry => entry.weapon);
  if (weapons.length) {
    const weaponsTable = table(container, 'Weapons', ['Slot', 'Weapon', 'Set bonus', 'Damage', 'Rate', 'Sustained DPS', 'Hitscan range', 'Max flight time', 'Spread', 'Magazine', 'Reload', 'Energy / shot']);
    if (weapons.some(entry => entry.weapon.bonus != null))
      weaponsTable.parentElement.after(element('p', 'Paired weapons fire together at the slower rate. Damage includes the set bonus. DPS assumes full magazines and includes waits for both weapons to reload.', 'muted'));
    const rows = weaponsTable.createTBody();
    const damageTable = table(container, 'Damage per target', ['Slot', 'Weapon', 'Damage source', 'Shield DPS', 'Hull DPS', 'Armor penetration', 'Blast radius']);
    const damageRows = damageTable.createTBody();
    for (const {slot, item, weapon} of weapons) {
      appendRow(rows, [slot, item.DisplayName, format(weapon.bonus, '%'), format(weapon.damage), format(weapon.rate, '/s'), format(weapon.dps),
        format(item.Range), format(weapon.maxLifetimeMs, ' ms'), format(item.SpreadDegrees ?? 0, '°'), format(item.Supply.AmmoCapacity),
        format(weapon.reloadMs, ' ms'), format(item.Supply.EnergyPerShot)]);
      const {source} = weapon;
      appendRow(damageRows, [slot, item.DisplayName, source.DisplayName, format(weapon.shieldDps), format(weapon.hullDps),
        format(source.ArmorPenetrationPercent, source.AllowArmorPenetrationModifiers ? '%' : '% (fixed)'), format(weapon.blastRadius)]);
    }
    damageTable.parentElement.after(element('p', 'Both DPS values assume every shot hits the same target and include reloads. Hull DPS is before armor. Fixed penetration ignores upgrades and temporary effects.', 'muted'));
  }
  const tools = equipment.filter(entry => entry.pulseSeconds != null);
  if (tools.length) {
    const toolTable = table(container, 'Tools', ['Slot', 'Tool', 'Slots used', 'Range', 'Pulse interval', 'Impact', 'Efficiency', 'Repair']);
    const rows = toolTable.createTBody();
    for (const {slot, item, pulseSeconds} of tools) {
      appendRow(rows, [slot, item.DisplayName, format(1), format(item.Range), format(pulseSeconds, ' s'),
        format(item.Impact), format(item.EfficiencyPercent, '%'), format(item.Repaired, '/s')]);
    }
  }
}

function renderResults(container, result) {
  const summary = element('div', null, 'stats-summary');
  const mass = `${format(result.stats.Mass)} · ${massClassName(result.movement.massClass)}`;
  for (const [name, value] of [['Total mass', element('strong', mass)],
    ['Idle balance', balance(result.scenarios[0].balance)], ['Afterburner balance', balance(result.scenarios[1].balance)]]) {
    const card = element('div');
    card.append(element('span', name), value);
    summary.append(card);
  }
  container.append(summary);
  renderMovement(container, result);
  renderEnergy(container, result);
  renderEquipment(container, result);
  renderStats(container, result);
}

function setOptions(select, entries) {
  const previous = select.selectedOptions[0]?.dataset.record;
  select.replaceChildren();
  for (const [key, {id, value}] of entries) {
    const option = new Option(value.DisplayName ?? key, key);
    option.dataset.record = id;
    select.add(option);
    if (id === previous) option.selected = true;
  }
}

export function renderStatBrowser(snapshot, drafts, invalid, stale) {
  const ships = $('stats-ship');
  const loadouts = $('stats-loadout');
  const include = $('stats-drafts').checked;
  const container = $('stats-results');
  const source = $('stats-source');
  source.textContent = `Saved board revision ${snapshot.revision}` +
    (include ? ` · ${drafts.size} local draft${drafts.size === 1 ? '' : 's'} included` : ' · Saved values only') +
    (stale ? ' · Board is stale. Close and refresh to load changes.' : '');
  function showError(error) {
    const message = element('p', error.message, 'validation-errors');
    message.setAttribute('role', 'alert');
    container.replaceChildren(message);
  }
  try {
    const catalogue = statCatalogue(snapshot.records, include ? drafts : undefined, invalid);
    setOptions(ships, catalogue.ships);
    setOptions(loadouts, catalogue.loadouts);
    function recalculate() {
      container.replaceChildren();
      try {
        const result = previewShip(catalogue, ships.value, loadouts.value);
        renderResults(container, result);
      } catch (error) { showError(error); }
    }
    ships.onchange = loadouts.onchange = recalculate;
    recalculate();
  } catch (error) {
    ships.replaceChildren();
    loadouts.replaceChildren();
    showError(error);
  }
}
