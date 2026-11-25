import { settingsForm, title } from "./settings.js";

import { initBuilderHelp } from "./builder_help.js";

const $ = (id) => document.getElementById(id);
const ROLES = ["suns", "planets", "moons"];
const SIZES = ["ultra_large", "large", "medium", "small"];
const clone = (value) => structuredClone(value);
let bootstrap, collection, universe, orb, readSettings, activeJob, preview;
let collections = [], universes = [], exports = [], runCollection, runUniverse;
let collectionGeneration = 0;
let collectionDirty = false, universeDirty = false, running = false, selectingRun = 0;
let orbDirty = false, savedOrb = null, undoScene = null, generation = 0;
let draftColors = {}, draftSamples = [], draftSampleOrb = null, requestingPreview = false;
let paletteBaseline = [];
let changingMember = false;
const selectedFrames = new Set();

async function api(path, payload) {
  const response = await fetch(path, payload === undefined ? {} : {
    method: "POST", headers: { "Content-Type": "application/json", "X-Universe-Request": "1" },
    body: JSON.stringify(payload),
  });
  const result = await response.json();
  if (!response.ok) throw new Error(result.error || response.statusText);
  return result;
}
function report(error) {
  $("error").textContent = error.message || String(error);
  $("error").hidden = false;
}
function action(id, callback) {
  $(id).addEventListener("click", async () => {
    $("error").hidden = true;
    $(id).disabled = true;
    try { await callback(); } catch (error) { report(error); }
    finally { $(id).disabled = false; availability(); }
  });
}
function option(value, label) {
  const node = document.createElement("option");
  node.value = value; node.textContent = label;
  return node;
}
function scene() { return bootstrap.types.find((item) => item.id === orb?.scene_type); }
function isReadOnly(entry, kind) {
  return Boolean(entry && (entry.read_only || (entry.id && entry.id === bootstrap?.[`default_${kind}_id`])));
}
function libraryStatus(entry, kind, dirty) {
  if (isReadOnly(entry, kind)) return "Default is read-only; choose a new name and Save As. Draft edits customize the copy.";
  return dirty ? "Unsaved edits." : entry?.revision ? `Saved revision ${entry.revision}.` : "New unsaved entry.";
}
function checkSave(entry, kind, name, saveAs) {
  if (isReadOnly(entry, kind) && !saveAs) throw new Error("Default is read-only; choose a new name and Save As.");
  if (name.trim().toLowerCase() === "default") throw new Error("Default is a reserved name. Choose a different name for your copy.");
}
function stage(name) {
  for (const id of ["builder", "settings", "generator"]) {
    $(id).hidden = id !== name;
    $(`${id}-tab`).setAttribute("aria-pressed", String(id === name));
  }
}
function canonical(value) {
  if (Array.isArray(value)) return `[${value.map(canonical).join(",")}]`;
  if (value && typeof value === "object") return `{${Object.keys(value).sort().map((key) => `${JSON.stringify(key)}:${canonical(value[key])}`).join(",")}}`;
  return JSON.stringify(value);
}
async function sha256(value) {
  const data = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(canonical(value)));
  return [...new Uint8Array(data)].map((byte) => byte.toString(16).padStart(2, "0")).join("");
}
function newId() { return crypto.randomUUID().replaceAll("-", ""); }
function seed(id) {
  const value = Number($(id).value);
  if (!Number.isSafeInteger(value) || value < 0 || $(id).value === "") throw new Error("World seeds must be integers from 0 to 9007199254740991.");
  return value;
}
function batchInputs() {
  const worldSeed = seed("world-seed"), outputCount = Number($("output-count").value);
  if (!Number.isInteger(outputCount) || outputCount < 1 || outputCount > 20) throw new Error("Choose between 1 and 20 outputs.");
  if (worldSeed > Number.MAX_SAFE_INTEGER - (outputCount - 1)) throw new Error("The last output seed exceeds 9007199254740991. Lower the starting seed or output count.");
  return { seed: worldSeed, output_count: outputCount };
}
function updateBatchSeeds() {
  try {
    const batch = batchInputs();
    $("batch-seeds").textContent = batch.output_count === 1
      ? `One world using seed ${batch.seed}.`
      : `${batch.output_count} independent worlds using consecutive seeds ${batch.seed} through ${batch.seed + batch.output_count - 1}. Increasing the count preserves earlier worlds.`;
  } catch (error) { $("batch-seeds").textContent = error.message; }
}
function checked(id) { return [...$(id).querySelectorAll("input:checked")].map((input) => input.value); }
function checkboxes(id, values, saved) {
  $(id).replaceChildren();
  for (const value of values) {
    const label = document.createElement("label"), input = document.createElement("input");
    label.className = "field checkbox-field";
    input.type = "checkbox"; input.value = value; input.checked = saved.includes(value);
    input.title = id === "roles" ? `${title(value)} eligibility applies to every tuple. Select any combination of 1 to 3 body roles, independently of the scene and sizes.` : `${title(value)} eligibility applies to every tuple. Select any combination of 1 to 4 size-types; diameters belong to the universe preset.`;
    label.append(input, document.createTextNode(title(value)));
    $(id).append(label);
  }
}
function syncOrb() {
  if (!orb) return;
  orb.name = $("orb-name").value;
  orb.body_roles = checked("roles"); orb.size_types = checked("sizes");
  orb.seed_salt = $("seed-salt").value;
  orb.construction.layers = Object.fromEntries([...$("layer-options").querySelectorAll("input")].map((input) => [input.value, input.checked]));
  orb.construction.rotation_radians = Number($("rotation").value);
  orb.construction.light_origin = [Number($("light-x").value), Number($("light-y").value)];
  orb.construction.dither = $("dither").checked;
}
function colorFromForm() {
  const type = scene();
  const rgba = [...$("palette").querySelectorAll("input[type=color]")].map((input) => {
    const value = Number(input.nextElementSibling.value);
    if (!Number.isInteger(value) || value < 0 || value > 255) throw new Error("Palette alpha must be an integer from 0 through 255.");
    return input.value.toLowerCase() + value.toString(16).padStart(2, "0");
  });
  return { format_version: 1, name: $("palette-name").value, scene_type: orb.scene_type, slots: type.slots, palette_groups: type.palette_groups, rgba };
}
function previewKey() {
  syncOrb();
  if (!orb) return "";
  const color = colorFromForm();
  return canonical([orb.orb_preset_id, orb.scene_type, orb.construction, orb.provenance, orb.seed_salt, color.rgba, $("preview-seed").value]);
}
function availability() {
  const fresh = isPreviewFresh();
  $("save-collection").disabled = !collection || isReadOnly(collection, "collection");
  $("save-universe").disabled = !universe || isReadOnly(universe, "universe");
  $("accept").disabled = !fresh || selectedFrames.size === 0 || Boolean(activeJob);
  $("capture").disabled = !orb || Boolean(activeJob) || requestingPreview || running;
  $("cancel").disabled = !activeJob;
  $("edit-member").disabled = !$("member-select").value;
  $("extract-member").disabled = !collection?.revision || !$("member-select").value;
  $("add-member").disabled = changingMember || !collection || !$("collection-orb").value || !$("collection-orb-revision").value;
  for (const button of $("collection-members").querySelectorAll("button")) button.disabled = changingMember;
  $("undo-scene").disabled = !undoScene;
  const reason = orbSaveError();
  $("save-orb").disabled = Boolean(reason); $("copy-orb").disabled = Boolean(reason);
  $("orb-status").textContent = reason || (orbDirty ? `${orb.name}: unsaved orb draft.` : savedOrb ? `${orb.name}: saved revision ${savedOrb.revision.slice(0, 16)}.` : `${orb?.name || "Orb"}: working draft; save to the individual library.`);
  $("orb-status").title = savedOrb ? `Orb ${savedOrb.id}; saved revision ${savedOrb.revision}` : "";
  const member = collection?.content.member_pins?.find(item => item.orb_preset_id === $("member-select").value);
  $("member-status").textContent = member ? `Pinned orb ${member.orb_preset_id}, revision ${member.revision}.` : $("member-select").value ? "Historical collection snapshot; extraction is optional for generation." : "No collection members.";
  $("save-color").disabled = !orb;
  $("update-renderer").disabled = !orb || !bootstrap?.renderer_identity || canonical(orb.provenance) === canonical(bootstrap.renderer_identity);
  $("generate").disabled = !runCollection?.readiness?.ready || !runUniverse || running || Boolean(activeJob);
  $("cancel-generation").disabled = !running;
  if (preview) $("recipe-status").textContent = fresh
    ? `Example surfaces for preview world seed ${preview.seed}. Frame indices retain their original phase out of nine.`
    : "Construction, palette or preview seed changed. Generate a new preview before adding tuples.";
}
function isPreviewFresh(candidate = preview) {
  try { return Boolean(candidate && candidate.generation === generation && candidate.key === previewKey()); }
  catch { return false; }
}
function orbSaveError() {
  if (!orb) return "Create or load an orb preset.";
  if (!orb.name.trim() || orb.name.length > 120) return "Enter an orb name (1 to 120 characters).";
  if (orb.name.trim().toLowerCase() === "default") return "Default is reserved; choose a different name.";
  for (const [field, allowed, label] of [["body_roles", ROLES, "body role"], ["size_types", SIZES, "size-type"]]) {
    const values = orb[field];
    if (!values.length || new Set(values).size !== values.length || values.some(value => !allowed.includes(value))) return `Select at least one valid ${label}.`;
  }
  if (!orb.tuples.length) return "Add at least one frame/color tuple before saving.";
  const type = scene(), recipe = orb.construction;
  if (!type || recipe.scene !== type.scene || recipe.source_resolution !== 4096 || canonical(recipe.palette_groups) !== canonical(type.palette_groups)
      || canonical(Object.keys(recipe.layers).sort()) !== canonical(type.layers.map(layer => layer.id).sort())
      || Object.values(recipe.layers).some(value => typeof value !== "boolean")) return "Review the scene and layer construction.";
  if (![recipe.rotation_radians, ...recipe.light_origin].every(Number.isFinite)) return "Rotation and light coordinates must be finite.";
  if (!orb.provenance?.engine_version || ["renderer_fingerprint", "adapter_fingerprint", "upstream_fingerprint"].some(key => !/^[a-f0-9]{64}$/.test(orb.provenance[key] || ""))) return "Select a compatible installed renderer before saving.";
  const unique = new Set();
  for (const tuple of orb.tuples) {
    const color = draftColors[tuple.color_preset_id], key = `${tuple.frame_index}/${tuple.color_preset_id}`;
    if (!Number.isInteger(tuple.frame_index) || tuple.frame_index < 0 || tuple.frame_index > 8 || unique.has(key)) return "Tuples must have unique frame/color pairs.";
    unique.add(key);
    if (!color || color.scene_type !== type.id || canonical(color.slots) !== canonical(type.slots) || canonical(color.palette_groups) !== canonical(type.palette_groups)
        || color.rgba.length !== type.slots.length || color.rgba.some(value => !/^#[a-f0-9]{8}$/.test(value))) return "A tuple references an incompatible color definition.";
  }
  return "";
}
function markOrb() {
  syncOrb(); orbDirty = true; drawTuples(); availability();
}
function markCollection() {
  collectionGeneration++; collectionDirty = true;
  $("collection-status").textContent = libraryStatus(collection, "collection", true) + " Only pinned members will be saved; the active orb draft is excluded.";
  refreshOrbOptions(); drawCoverage(); availability();
}
function refreshOrbOptions() {
  const previous = $("member-select").value;
  const members = [...collection.content.orb_presets].sort((a, b) =>
    a.name.localeCompare(b.name, undefined, {sensitivity: "base", numeric: true}) || a.orb_preset_id.localeCompare(b.orb_preset_id));
  $("member-select").replaceChildren(...members.map((item) => option(item.orb_preset_id, item.name)));
  if (collection.content.orb_presets.some(item => item.orb_preset_id === previous)) $("member-select").value = previous;
  drawMembers(members);
}
function drawMembers(members) {
  const table = document.createElement("table"), head = table.createTHead().insertRow();
  table.setAttribute("aria-label", "Orb presets in this collection");
  for (const label of ["Name", "Revision", "Body role", "Ultra Large", "Large", "Medium", "Small", "Actions"]) {
    const cell = document.createElement("th"); cell.scope = "col"; cell.textContent = label; head.append(cell);
  }
  for (const member of members) {
    const group = table.createTBody(), heading = group.insertRow();
    group.dataset.orbId = member.orb_preset_id; heading.className = "member-heading";
    const name = document.createElement("th"); name.scope = "rowgroup"; name.textContent = member.name; heading.append(name);
    const pin = collection.content.member_pins?.find(item => item.orb_preset_id === member.orb_preset_id);
    const revision = heading.insertCell();
    revision.textContent = pin ? pin.revision.slice(0, 16) : "Historical snapshot";
    revision.title = pin ? pin.revision : "No individual library revision pinned; this collection owns the saved snapshot.";
    revision.setAttribute("aria-label", revision.title);
    revision.tabIndex = 0;
    for (let index = 0; index < 5; index++) heading.insertCell();
    const actions = heading.insertCell(), controls = document.createElement("div"); controls.className = "member-actions";
    for (const kind of ["update", "delete"]) {
      const button = document.createElement("button"); button.type = "button";
      button.textContent = kind === "update" ? "Update" : "Delete"; button.dataset.memberAction = kind;
      button.setAttribute("aria-label", `${button.textContent} ${member.name}`);
      button.title = kind === "update" ? "Use this orb's current saved revision in the collection draft." : "Remove this orb from the collection draft. Keep it in the orb library.";
      button.disabled = changingMember; controls.append(button);
    }
    actions.append(controls);
    for (const role of ROLES) {
      if (!member.body_roles.includes(role)) continue;
      const row = group.insertRow(); row.className = "member-role"; row.insertCell(); row.insertCell();
      const label = document.createElement("th"); label.scope = "row";
      label.textContent = {suns: "Sun", planets: "Planet", moons: "Moon"}[role]; row.append(label);
      for (const size of SIZES) {
        const cell = row.insertCell(), flag = document.createElement("span"), eligible = member.size_types.includes(size);
        cell.className = "member-size"; flag.className = eligible ? "covered" : "member-ineligible";
        flag.textContent = eligible ? "☑" : "☐"; flag.setAttribute("role", "img");
        flag.setAttribute("aria-label", `${title(size)} ${eligible ? "eligible" : "not eligible"}`);
        flag.title = flag.getAttribute("aria-label"); cell.append(flag);
      }
      row.insertCell();
    }
  }
  if (!collection.content.orb_presets.length) {
    const cell = table.createTBody().insertRow().insertCell(); cell.colSpan = 8;
    cell.textContent = "No orb presets in this collection. Choose a saved orb above to add one.";
  }
  $("collection-members").replaceChildren(table);
}
async function installMember(id, revision, replace, token) {
  const content = await api("/api/recipes/collection/member", {content: collection.content, orb_id: id, revision, replace});
  if (token !== collectionGeneration) throw new Error("Collection changed while selecting the member; try again.");
  collection.content = content;
  // Previews belong to the old snapshot and must not be shown for its replacement.
  collection.previews = (collection.previews || []).filter(item => item.orb_preset_id !== id);
  markCollection();
}
async function changeMember(callback) {
  if (changingMember) return;
  changingMember = true; $("error").hidden = true; $("member-action-status").textContent = ""; availability();
  try { await callback(); } catch (error) { report(error); }
  finally { changingMember = false; availability(); }
}
$("collection-members").addEventListener("click", async (event) => {
  const button = event.target.closest("button[data-member-action]");
  if (!button) return;
  const id = button.closest("tbody").dataset.orbId, kind = button.dataset.memberAction;
  let updated = false;
  await changeMember(async () => {
    const member = collection.content.orb_presets.find(item => item.orb_preset_id === id);
    if (!member) return;
    if (kind === "delete") {
      collection.content.orb_presets = collection.content.orb_presets.filter(item => item.orb_preset_id !== id);
      if (collection.content.member_pins) collection.content.member_pins = collection.content.member_pins.filter(item => item.orb_preset_id !== id);
      collection.previews = (collection.previews || []).filter(item => item.orb_preset_id !== id);
      markCollection();
      $("member-action-status").textContent = `${member.name} removed from the collection draft. Save the collection to publish this change.`;
      $("collection-orb").focus();
      return;
    }
    const token = collectionGeneration;
    const latest = await api("/api/recipes/orb/load", {id});
    if (token !== collectionGeneration) throw new Error("Collection changed while checking the current orb revision; try again.");
    const pin = collection.content.member_pins?.find(item => item.orb_preset_id === id);
    if (pin?.revision === latest.revision) {
      $("member-action-status").textContent = `${member.name} already uses the current saved revision.`;
      return;
    }
    await installMember(id, latest.revision, true, token);
    updated = true;
    $("member-action-status").textContent = `${member.name} updated to the current saved revision. Save the collection to publish this change.`;
  });
  if (updated) {
    for (const group of $("collection-members").querySelectorAll("tbody[data-orb-id]")) {
      if (group.dataset.orbId === id) group.querySelector('[data-member-action="update"]').focus();
    }
  }
});
function allowReplaceOrb() { return !orbDirty || confirm("Discard unsaved orb edits?"); }
function invalidatePreview() {
  generation++; preview = null; selectedFrames.clear(); $("frames").replaceChildren();
  if (activeJob) api("/api/recipes/cancel", {job_id: activeJob.id}).catch(report);
}
function fillPalette(color) {
  $("palette-name").value = color.name || `${scene().name} palette`;
  $("palette").replaceChildren();
  scene().slots.forEach((slot, index) => {
    const value = color.rgba[index];
    const label = document.createElement("label"), input = document.createElement("input"), alpha = document.createElement("input");
    label.className = "field"; input.type = "color"; input.value = value.slice(0, 7);
    alpha.type = "number"; alpha.min = "0"; alpha.max = "255"; alpha.step = "1";
    alpha.value = parseInt(value.slice(7), 16); alpha.setAttribute("aria-label", `${slot} alpha`);
    input.title = `${slot}: RGB color, including colors in hidden layers.`;
    alpha.title = "Alpha: 0 transparent through 255 opaque.";
    label.append(document.createTextNode(slot), input, alpha); $("palette").append(label);
  });
  resetPaletteAdjustments();
}
function resetPaletteAdjustments() {
  paletteBaseline = [...$("palette").querySelectorAll("input[type=color]")].map(input => input.value);
  for (const channel of ["hue", "saturation", "value"]) {
    $(`palette-${channel}`).value = "0";
    $(`palette-${channel}-value`).value = channel === "hue" ? "0°" : "0%";
  }
}
function adjustPaletteColor(hex, hue, saturation, value) {
  if (hue === 0 && saturation === 0 && value === 0) return hex;
  const rgb = [1, 3, 5].map(index => parseInt(hex.slice(index, index + 2), 16) / 255);
  const maximum = Math.max(...rgb), minimum = Math.min(...rgb), delta = maximum - minimum;
  let h = 0;
  if (delta > 0) {
    if (maximum === rgb[0]) h = (rgb[1] - rgb[2]) / delta;
    else if (maximum === rgb[1]) h = (rgb[2] - rgb[0]) / delta + 2;
    else h = (rgb[0] - rgb[1]) / delta + 4;
    h *= 60;
  }
  h = ((h + hue) % 360 + 360) % 360;
  const s = Math.max(0, Math.min(1, (maximum === 0 ? 0 : delta / maximum) + saturation / 100));
  const v = Math.max(0, Math.min(1, maximum + value / 100));
  const chroma = v * s, x = chroma * (1 - Math.abs((h / 60) % 2 - 1)), offset = v - chroma;
  const sector = Math.floor(h / 60);
  const channels = [[chroma, x, 0], [x, chroma, 0], [0, chroma, x], [0, x, chroma], [x, 0, chroma], [chroma, 0, x]][sector];
  return "#" + channels.map(channel => Math.round((channel + offset) * 255).toString(16).padStart(2, "0")).join("");
}
function applyPaletteAdjustments() {
  const hue = Number($("palette-hue").value), saturation = Number($("palette-saturation").value), value = Number($("palette-value").value);
  $("palette-hue-value").value = `${hue}°`;
  $("palette-saturation-value").value = `${saturation}%`;
  $("palette-value-value").value = `${value}%`;
  $("palette").querySelectorAll("input[type=color]").forEach((input, index) => {
    input.value = adjustPaletteColor(paletteBaseline[index], hue, saturation, value);
  });
  $("color-select").value = "";
  markOrb();
}
function refreshColors(preferred) {
  const colors = Object.values(draftColors).filter((color) => color.scene_type === orb?.scene_type);
  $("color-select").replaceChildren(option("", "New color preset"), ...colors.map((color) => option(color.color_preset_id, color.name)));
  if (preferred && colors.some((color) => color.color_preset_id === preferred)) $("color-select").value = preferred;
}
async function saveColor() {
  if (!orb) throw new Error("Create an orb preset first.");
  const token = generation, color = colorFromForm();
  if (!color.name.trim()) throw new Error("A color preset needs a name.");
  const id = await sha256([color.scene_type, color.slots, color.rgba]);
  if (token !== generation) throw new Error("Orb changed while saving the color; retry on the current draft.");
  color.color_preset_id = id;
  draftColors[id] = color;
  refreshColors(id); markOrb();
  $("color-status").textContent = `Saved color definition: ${color.name}. Identical colors share one identity.`;
  return color;
}
function makeOrb(type) {
  return {
    model_version: 2, orb_preset_id: newId(), name: "New orb", scene_type: type.id,
    provenance: clone(bootstrap.renderer_identity || {}),
    body_roles: ["planets", "moons"], size_types: [...SIZES],
    construction: { scene: type.scene, source_resolution: 4096, palette_groups: clone(type.palette_groups),
      layers: Object.fromEntries(type.layers.map((layer) => [layer.id, layer.default_enabled])),
      rotation_radians: 0, light_origin: [1, 0.5], dither: false },
    seed_policy: "shared-preset-sha256-v1", seed_salt: newId(), tuples: [],
  };
}
function showOrb(next, colors = {}, samples = [], saved = null) {
  invalidatePreview(); orb = next ? clone(next) : null; draftColors = clone(colors); draftSamples = clone(samples); draftSampleOrb = next ? clone(next) : null;
  savedOrb = saved; orbDirty = false; undoScene = null;
  $("recipe-status").textContent = "Preview a color preset to inspect its nine animation phases.";
  refreshOrbOptions();
  for (const control of $("orb-editor").querySelectorAll("input, select, button")) control.disabled = !orb;
  $("new-orb").disabled = false; $("load-orb").disabled = false;
  if (!orb) { $("tuples").replaceChildren(); $("tuple-status").textContent = "Create an orb preset to begin."; availability(); return; }
  const type = scene();
  $("orb-name").value = orb.name; $("type").value = orb.scene_type;
  checkboxes("roles", ROLES, orb.body_roles); checkboxes("sizes", SIZES, orb.size_types);
  $("layer-options").replaceChildren();
  for (const layer of type.layers) {
    const label = document.createElement("label"), input = document.createElement("input");
    label.className = "field checkbox-field"; input.type = "checkbox"; input.value = layer.id;
    input.checked = orb.construction.layers[layer.id];
    input.title = `${layer.label}: default ${layer.default_enabled ? "visible" : "hidden"}. Changing this invalidates previews.`;
    label.append(input, document.createTextNode(layer.label)); $("layer-options").append(label);
  }
  $("seed-salt").value = orb.seed_salt; $("rotation").value = orb.construction.rotation_radians;
  $("light-x").value = orb.construction.light_origin[0]; $("light-y").value = orb.construction.light_origin[1];
  $("dither").checked = orb.construction.dither;
  const colorId = orb.tuples[0]?.color_preset_id;
  refreshColors(colorId);
  fillPalette(draftColors[colorId] || { name: `${type.name} palette`, rgba: type.colors });
  drawTuples(); availability();
}
function localCoverage(content) {
  const coverage = Object.fromEntries(ROLES.map((role) => [role, Object.fromEntries(SIZES.map((size) => [size, false]))]));
  let invalid = 0;
  for (const item of content.orb_presets) {
    const type = bootstrap.types.find((candidate) => candidate.id === item.scene_type);
    const tupleKeys = new Set();
    const valid = type && item.name.trim() && item.body_roles.length && item.size_types.length && item.tuples.length
      && item.body_roles.every((role) => ROLES.includes(role)) && item.size_types.every((size) => SIZES.includes(size)) && item.tuples.every((tuple) => {
        const color = content.colors[tuple.color_preset_id], key = `${tuple.frame_index}/${tuple.color_preset_id}`;
        const unique = !tupleKeys.has(key); tupleKeys.add(key);
        return unique && Number.isInteger(tuple.frame_index) && tuple.frame_index >= 0 && tuple.frame_index < 9 && color?.scene_type === item.scene_type;
      });
    if (!valid) { invalid++; continue; }
    for (const role of item.body_roles) for (const size of item.size_types) coverage[role][size] = true;
  }
  const missing = ROLES.flatMap((role) => SIZES.filter((size) => !coverage[role][size]).map((size) => `${role}/${size}`));
  return { coverage, missing, ready: !invalid && !missing.length, errors: invalid ? [`${invalid} invalid or empty orb presets`] : [] };
}
function coverageTable(container, readiness) {
  const table = document.createElement("table"), head = document.createElement("tr");
  const corner = document.createElement("th"); corner.textContent = "Role / size"; head.append(corner);
  for (const size of SIZES) { const cell = document.createElement("th"); cell.textContent = title(size); cell.scope = "col"; head.append(cell); }
  table.append(head);
  for (const role of ROLES) {
    const row = document.createElement("tr"), label = document.createElement("th"); label.textContent = title(role); label.scope = "row"; row.append(label);
    for (const size of SIZES) {
      const cell = document.createElement("td"), covered = readiness.coverage?.[role]?.[size];
      cell.textContent = covered ? "Covered" : "Missing"; cell.className = covered ? "covered" : "missing"; row.append(cell);
    }
    table.append(row);
  }
  container.replaceChildren(table);
}
function drawCoverage() {
  const readiness = localCoverage(collection.content); coverageTable($("coverage"), readiness);
  $("coverage-status").textContent = readiness.ready ? "All 12 combinations covered. Save a revision to use these edits."
    : `Work in progress. ${readiness.errors.join(". ")}${readiness.missing.length ? ` Missing: ${readiness.missing.join(", ")}.` : ""} Saved incomplete collections cannot generate worlds.`;
}
function drawTuples() {
  $("tuples").replaceChildren();
  if (!orb) return;
  $("tuple-status").textContent = `${orb.tuples.length} unique tuples; ${orb.body_roles.map(title).join(", ") || "no roles"}; ${orb.size_types.map(title).join(", ") || "no sizes"}.`;
  for (const tuple of orb.tuples) {
    const row = document.createElement("div"), label = document.createElement("span"), remove = document.createElement("button"); row.className = "tuple-row";
    const sampleOrb = draftSampleOrb;
    const sample = draftSamples.find((item) => item.orb_preset_id === orb.orb_preset_id && item.frame_index === tuple.frame_index && item.color_preset_id === tuple.color_preset_id);
    if (sample && sampleOrb && canonical([sampleOrb.construction, sampleOrb.provenance, sampleOrb.seed_salt]) === canonical([orb.construction, orb.provenance, orb.seed_salt])) {
      const image = document.createElement("img"); image.loading = "lazy"; image.src = sample.thumbnail_url;
      image.alt = `Frame ${tuple.frame_index + 1}, sample world seed ${sample.preview_world_seed}`; image.title = image.alt; row.append(image);
    } else if (isPreviewFresh() && tuple.color_preset_id === preview.colorId) {
      const frame = preview.frames.find((item) => item.frame_index === tuple.frame_index);
      if (frame) {
        const image = document.createElement("img"); image.loading = "lazy"; image.src = frame.thumbnail_url;
        image.alt = `Frame ${tuple.frame_index + 1}, sample world seed ${preview.seed}`; row.append(image);
      }
    }
    label.textContent = `Frame ${tuple.frame_index + 1} / ${draftColors[tuple.color_preset_id]?.name || "Missing color"}`;
    remove.textContent = "Remove"; remove.title = `Remove ${label.textContent}`;
    remove.onclick = () => { orb.tuples.splice(orb.tuples.indexOf(tuple), 1); markOrb(); };
    row.append(label, remove); $("tuples").append(row);
  }
}
function showCollection(value) {
  collectionGeneration++; collection = clone(value); collection.previewOrbs = clone(collection.content.orb_presets); collectionDirty = false;
  $("collection-name").value = collection.name;
  $("collection-status").textContent = libraryStatus(collection, "collection", false);
  $("member-action-status").textContent = "";
  if (!orb) showOrb(collection.content.orb_presets[0], collection.content.colors, collection.previews || []);
  refreshOrbOptions(); drawCoverage(); availability();
}
function showUniverse(value) {
  universe = clone(value); universeDirty = false;
  $("universe-name").value = universe.name;
  readSettings = settingsForm($("config-fields"), universe.content);
  $("universe-status").textContent = libraryStatus(universe, "universe", false);
  availability();
}
function fillLibrary(id, entries, prefer) {
  const previous = prefer ?? $(id).value;
  $(id).replaceChildren(option("", "Select a saved entry"), ...entries.map((entry) => option(entry.id, entry.name)));
  if (entries.some((entry) => entry.id === previous)) $(id).value = previous;
}
function fillRevisions(prefix, entries) {
  const entry = entries.find((item) => item.id === $(prefix).value), revision = $(`${prefix}-revision`), previous = revision.value;
  if (!entry) { revision.replaceChildren(); return; }
  const revisions = entry.revisions || [entry.current_revision];
  revision.replaceChildren(...revisions.map((item) => {
    const id = typeof item === "string" ? item : item.revision || item.id;
    return option(id, id === entry.current_revision ? `${id.slice(0, 16)} (current)` : id.slice(0, 16));
  }));
  revision.value = revisions.includes(previous) ? previous : entry.current_revision;
  revision.title = revision.value;
}
async function refreshLibraries(initial = false) {
  bootstrap = await api("/api/recipes/bootstrap"); collections = bootstrap.collections; universes = bootstrap.universes;
  const defaultCollection = bootstrap.default_collection_id;
  const defaultUniverse = bootstrap.default_universe_id;
  for (const prefix of ["edit-collection", "run-collection"]) { fillLibrary(prefix, collections, initial ? defaultCollection : undefined); fillRevisions(prefix, collections); }
  for (const prefix of ["edit-universe", "run-universe"]) { fillLibrary(prefix, universes, initial ? defaultUniverse : undefined); fillRevisions(prefix, universes); }
  fillLibrary("collection-orb", bootstrap.orbs); fillRevisions("collection-orb", bootstrap.orbs);
  await loadRunPair();
}
async function loadLibrary(kind, prefix) {
  if (!$(prefix).value || !$(`${prefix}-revision`).value) throw new Error("Choose a saved entry and revision first.");
  return api(`/api/recipes/${kind}/load`, { id: $(prefix).value, revision: $(`${prefix}-revision`).value });
}
async function loadRunPair() {
  const request = ++selectingRun; runCollection = null; runUniverse = null; availability();
  $("run-readiness").textContent = "Checking saved revisions…";
  try {
    const [first, second] = await Promise.all([
      $("run-collection").value ? loadLibrary("collection", "run-collection") : null,
      $("run-universe").value ? loadLibrary("universe", "run-universe") : null,
    ]);
    if (request !== selectingRun) return;
    runCollection = first; runUniverse = second;
    if (first) {
      first.readiness ||= localCoverage(first.content); coverageTable($("run-coverage"), first.readiness);
    } else $("run-coverage").replaceChildren();
    $("saved-settings").textContent = second ? [
      `Universe size: ${title(second.content.universe_size)}`,
      `Planets per solar system: ${title(second.content.planets)}`,
      `Moons per planet: ${title(second.content.moons)}`,
      `Small systems: ${title(second.content.small_systems)}`,
      `Placement: ${second.content.placement === "clustered" ? "Clustered centres" : "Isolated"}`,
    ].join("\n") : "";
    $("run-readiness").textContent = !first || !second ? "Select both saved inputs."
      : !first.readiness.ready ? `Collection is incomplete or invalid: ${[...(first.readiness.errors || []), ...(first.readiness.missing || [])].join(", ")}`
      : `${first.name} / ${first.revision} + ${second.name} / ${second.revision}. ${bootstrap.renderer?.ready ? "Local renderer available; exact dependencies checked before rendering." : `Renderer unavailable: ${bootstrap.renderer?.error || "not configured"}. Generation requires verified cached sources.`}`;
  } finally { availability(); }
}
async function saveCollection(saveAs) {
  checkSave(collection, "collection", $("collection-name").value, saveAs);
  syncOrb();
  for (const item of collection.content.orb_presets) {
    if (!item.body_roles.length) throw new Error(`${item.name || "Orb preset"}: select at least one body role.`);
    if (!item.size_types.length) throw new Error(`${item.name || "Orb preset"}: select at least one size-type.`);
  }
  const previousPreview = preview, token = collectionGeneration;
  const result = await api("/api/recipes/collection/save", { id: collection.id, revision: collection.revision, name: $("collection-name").value, content: collection.content, save_as: saveAs });
  if (token !== collectionGeneration) { await refreshLibraries(); return; }
  collection = clone(result); collectionDirty = false; drawCoverage(); refreshOrbOptions();
  $("collection-status").textContent = `Saved revision ${result.revision}. Active orb draft is not included; only pinned members were saved.`;
  if (isPreviewFresh(previousPreview)) { preview = previousPreview; drawTuples(); }
  await refreshLibraries(); $("edit-collection").value = result.id; fillRevisions("edit-collection", collections); $("edit-collection-revision").value = result.revision;
}
async function saveUniverse(saveAs) {
  checkSave(universe, "universe", $("universe-name").value, saveAs);
  const result = await api("/api/recipes/universe/save", { id: universe.id, name: $("universe-name").value, content: readSettings(), save_as: saveAs });
  showUniverse(result); await refreshLibraries(); $("edit-universe").value = result.id; fillRevisions("edit-universe", universes); $("edit-universe-revision").value = result.revision;
}
function drawFrames() {
  $("frames").replaceChildren(); selectedFrames.clear();
  for (const frame of preview.frames) {
    const card = document.createElement("div"), inspect = document.createElement("button"), image = document.createElement("img"), label = document.createElement("label"), input = document.createElement("input");
    card.className = "frame-card"; image.loading = "lazy"; image.src = frame.thumbnail_url; image.alt = `Frame ${frame.frame_index + 1}`;
    inspect.append(image); inspect.title = `Inspect full-resolution Frame ${frame.frame_index + 1}`;
    inspect.onclick = () => { $("inspection-image").src = frame.source_url || frame.thumbnail_url; $("inspection").showModal(); };
    input.type = "checkbox"; input.value = frame.frame_index;
    input.onchange = () => { if (input.checked) selectedFrames.add(frame.frame_index); else selectedFrames.delete(frame.frame_index); availability(); };
    label.append(input, document.createTextNode(`Frame ${frame.frame_index + 1}`)); card.append(inspect, label); $("frames").append(card);
  }
  availability();
}
async function refreshExports() {
  const previous = $("export-select").value;
  exports = (await api("/api/exports")).exports;
  $("export-select").replaceChildren(...exports.map((entry) => {
    const timestamp = new Date(entry.completed_at);
    const label = Number.isNaN(timestamp.getTime()) ? "Unknown time" : timestamp.toLocaleString(undefined, {
      year: "numeric", month: "2-digit", day: "2-digit", hour: "2-digit", minute: "2-digit", second: "2-digit", hour12: false,
    });
    const node = option(entry.id, `${label} · ${entry.id}`); node.title = entry.completed_at || "";
    return node;
  }));
  if (exports.some((entry) => entry.id === previous)) $("export-select").value = previous;
  drawExport();
}
function drawExport() {
  $("export-gallery").replaceChildren();
  const entry = exports.find((item) => item.id === $("export-select").value);
  const inputs = entry?.manifest.inputs;
  $("export-info").textContent = inputs
    ? `${inputs.collection_name} / ${inputs.collection_revision} · ${inputs.universe_name} / ${inputs.universe_revision} · World seed ${inputs.seed}`
    : entry ? "Legacy completed export" : "";
  if (!entry) return;
  const manifest = document.createElement("a");
  manifest.href = `/exports/${entry.id}/manifest.json`; manifest.target = "_blank"; manifest.rel = "noopener";
  manifest.textContent = "Open export manifest and provenance"; $("export-gallery").append(manifest);
  for (const path of entry.images.filter((path) => !path.startsWith("assets/") && !path.endsWith("/map.png"))) {
    const link = document.createElement("a"), image = document.createElement("img");
    link.href = `/exports/${entry.id}/${path}`; link.target = "_blank"; link.rel = "noopener";
    image.src = link.href; image.loading = "lazy"; image.alt = path;
    link.append(document.createTextNode(path), image); $("export-gallery").append(link);
    if (path.endsWith("/screen.png")) {
      const full = document.createElement("a"); full.href = `/exports/${entry.id}/${path.replace("screen.png", "map.png")}`;
      full.target = "_blank"; full.rel = "noopener"; full.textContent = "Open full-resolution map"; $("export-gallery").append(full);
    }
  }
}
async function poll() {
  try {
    if (activeJob) {
      const current = activeJob, job = await api(`/api/recipes/jobs/${current.id}`);
      $("capture-status").textContent = `${job.status}${job.completed !== undefined ? `: ${job.completed}/9 frames` : ""}${job.error ? `: ${job.error}` : ""}`;
      if (!["queued", "running"].includes(job.status)) {
        if (activeJob?.id === current.id) activeJob = null;
        if (job.status === "complete" && current.generation === generation) { preview = { ...current, frames: job.frames }; drawFrames(); }
      }
    }
    const state = await api("/api/status");
    const finished = running && ["complete", "cancelled", "failed"].includes(state.status);
    running = state.status === "running";
    $("generation-status").textContent = state.status + (state.error ? `: ${state.error}` : "");
    $("log").textContent = state.log || "";
    if (finished) await refreshExports();
    availability();
  } catch (error) { report(error); }
  finally { setTimeout(poll, 1500); }
}

for (const name of ["builder", "settings", "generator"]) action(`${name}-tab`, () => stage(name));
action("new-collection", () => { if (collectionDirty && !confirm("Discard unsaved collection edits?")) return; showCollection({ name: "New collection", content: { orb_presets: [], colors: {} } }); });
action("load-collection", async () => { const loaded = await loadLibrary("collection", "edit-collection"); if (collectionDirty && !confirm("Discard unsaved collection edits?")) return; showCollection(loaded); });
action("save-collection", () => saveCollection(false)); action("copy-collection", () => saveCollection(true));
action("new-universe", () => showUniverse({ name: "New universe", content: clone(bootstrap.settings) }));
action("load-universe", async () => showUniverse(await loadLibrary("universe", "edit-universe")));
action("save-universe", () => saveUniverse(false)); action("copy-universe", () => saveUniverse(true));
action("new-orb", () => {
  const next = makeOrb(bootstrap.types.find((type) => type.id === "terran_dry") || bootstrap.types[0]);
  if (!allowReplaceOrb()) return;
  showOrb(next); markOrb();
});
$("type").onchange = () => {
  if (!orb || $("type").value === orb.scene_type) return;
  syncOrb(); const prior = {orb: clone(orb), colors: clone(draftColors), palette: colorFromForm(), samples: clone(draftSamples), saved: savedOrb};
  const type = bootstrap.types.find(item => item.id === $("type").value), next = clone(orb), fresh = makeOrb(type);
  next.scene_type = type.id;
  Object.assign(next.construction, {scene: type.scene, layers: fresh.construction.layers, palette_groups: fresh.construction.palette_groups});
  next.tuples = []; showOrb(next); undoScene = prior; markOrb();
  $("recipe-status").textContent = "Type changed: tuples cleared. Review the new palette and layers, or Undo type switch.";
};
action("undo-scene", () => { if (undoScene) { const prior = undoScene; showOrb(prior.orb, prior.colors, prior.samples, prior.saved); fillPalette(prior.palette); markOrb(); } });
action("load-orb", async () => {
  await refreshLibraries(); fillLibrary("library-orb", bootstrap.orbs); fillRevisions("library-orb", bootstrap.orbs); $("orb-library").showModal();
});
$("library-orb").onchange = () => fillRevisions("library-orb", bootstrap.orbs);
action("cancel-orb", () => $("orb-library").close());
$("orb-library").addEventListener("close", () => $("load-orb").focus());
action("confirm-orb", async () => {
  const loaded = await loadLibrary("orb", "library-orb");
  if (!allowReplaceOrb()) return;
  showOrb(loaded.content.orb_presets[0], loaded.content.colors, loaded.previews || [], loaded); $("orb-library").close();
});
async function saveOrb(copy) {
  syncOrb();
  const reason = orbSaveError(); if (reason) throw new Error(reason);
  const token = generation, before = canonical([orb, draftColors]);
  const name = copy ? prompt("Name for the new orb preset", orb.name + " copy") : orb.name;
  if (!name) return;
  const result = await api("/api/recipes/orb/save", {name, id: orb.orb_preset_id, save_as: copy, content: {orb_presets: [clone(orb)], colors: clone(draftColors)}});
  if (token === generation && before === canonical([orb, draftColors])) showOrb(result.content.orb_presets[0], result.content.colors, result.previews || [], result);
  await refreshLibraries();
}
action("save-orb", () => saveOrb(false)); action("copy-orb", () => saveOrb(true));
action("edit-member", () => {
  if (!allowReplaceOrb()) return;
  showOrb(collection.content.orb_presets.find(item => item.orb_preset_id === $("member-select").value), collection.content.colors, collection.previews || []);
});
action("extract-member", async () => {
  const loaded = await api("/api/recipes/orb/extract", {collection_id: collection.id, collection_revision: collection.revision, orb_id: $("member-select").value});
  await refreshLibraries();
  if (!allowReplaceOrb()) return;
  if (loaded.draft) { showOrb(loaded.orb, loaded.colors); markOrb(); }
  else showOrb(loaded.content.orb_presets[0], loaded.content.colors, loaded.previews || [], loaded);
  $("recipe-status").textContent = loaded.draft ? loaded.message : loaded.requires_selection
    ? "Imported this exact historical revision. The library current revision is unchanged; choose revisions explicitly in Load orb preset."
    : "Imported the saved member into the reusable orb library. The source collection is unchanged.";
});
action("add-member", () => changeMember(async () => {
  const id = $("collection-orb").value, revision = $("collection-orb-revision").value;
  if (!id || !revision) throw new Error("Choose a saved orb and revision first.");
  const pin = collection.content.member_pins?.find(item => item.orb_preset_id === id);
  if (pin?.revision === revision) { $("member-action-status").textContent = "This saved revision is already in the collection."; return; }
  const exists = collection.content.orb_presets.some(item => item.orb_preset_id === id);
  if (exists && !confirm("Replace the existing member with this saved revision? Unsaved orb edits are excluded.")) return;
  await installMember(id, revision, exists, collectionGeneration);
  $("member-action-status").textContent = "Saved orb revision added to the collection draft. Save the collection to publish this change.";
}));
$("collection-orb").onchange = () => { fillRevisions("collection-orb", bootstrap.orbs); availability(); };
$("collection-orb-revision").onchange = () => { $("collection-orb-revision").title = $("collection-orb-revision").value; availability(); };
action("save-color", saveColor);
action("reset-hsv", () => {
  for (const channel of ["hue", "saturation", "value"]) $(`palette-${channel}`).value = "0";
  applyPaletteAdjustments();
});
action("update-renderer", () => { orb.provenance = clone(bootstrap.renderer_identity); markOrb(); $("recipe-status").textContent = "Installed renderer selected for the next revision. Generate a new preview to review this construction."; });
action("reset-colors", () => { fillPalette({ name: `${scene().name} palette`, rgba: scene().colors }); $("color-select").value = ""; markOrb(); });
action("capture", async () => {
  const token = generation;
  requestingPreview = true; availability();
  try {
    syncOrb(); const color = await saveColor();
    if (token !== generation) return;
    const worldSeed = seed("preview-seed"), key = previewKey(), recipe = clone(orb);
    const job = await api("/api/recipes/preview", { orb: recipe, color, seed: worldSeed });
    if (token !== generation) { await api("/api/recipes/cancel", {job_id: job.id}); return; }
    activeJob = { generation: token, id: job.id, key, colorId: color.color_preset_id, seed: worldSeed };
    $("capture-status").textContent = "Preview queued. Nine 4096-pixel sources will be rendered.";
  } finally { requestingPreview = false; }
});
action("cancel", () => api("/api/recipes/cancel", { job_id: activeJob.id }));
action("select-all", () => { for (const input of $("frames").querySelectorAll("input")) { input.checked = true; selectedFrames.add(Number(input.value)); } });
action("clear-selection", () => { selectedFrames.clear(); for (const input of $("frames").querySelectorAll("input")) input.checked = false; });
action("accept", async () => {
  if (!isPreviewFresh()) throw new Error("Preview is stale. Generate a current preview first.");
  const token = generation, before = canonical(orb), key = previewKey();
  const result = await api("/api/recipes/tuples/add", { job_id: preview.id, orb: clone(orb), color: draftColors[preview.colorId], seed: preview.seed, frames: [...selectedFrames] });
  if (token !== generation || before !== canonical(orb) || key !== previewKey()) return;
  orb.tuples = result.orb.tuples;
  markOrb(); $("tuple-status").textContent += ` Added ${result.added}; ${result.duplicates} duplicates skipped.`;
});
action("close-inspection", () => $("inspection").close());
action("refresh-libraries", () => refreshLibraries());
action("generate", async () => {
  const batch = batchInputs();
  await api("/api/recipes/generate", { collection_id: runCollection.id, collection_revision: runCollection.revision,
    universe_id: runUniverse.id, universe_revision: runUniverse.revision, ...batch });
  running = true; $("generation-status").textContent = `Starting ${batch.output_count} output${batch.output_count === 1 ? "" : "s"} from the selected saved revisions.`;
});
action("cancel-generation", () => api("/api/recipes/cancel", {}));

$("color-select").onchange = () => {
  const color = draftColors[$("color-select").value];
  fillPalette(color || { name: `${scene().name} palette`, rgba: scene().colors }); markOrb();
};
for (const prefix of ["edit-collection", "run-collection", "edit-universe", "run-universe"]) {
  $(prefix).onchange = () => { fillRevisions(prefix, prefix.endsWith("collection") ? collections : universes); if (prefix.startsWith("run")) loadRunPair().catch(report); };
  $(`${prefix}-revision`).onchange = () => { $(`${prefix}-revision`).title = $(`${prefix}-revision`).value; if (prefix.startsWith("run")) loadRunPair().catch(report); };
}
for (const id of ["orb-name", "roles", "sizes", "seed-salt", "layer-options", "rotation", "light-x", "light-y", "dither"]) $(id).addEventListener("input", markOrb);
for (const channel of ["hue", "saturation", "value"]) $(`palette-${channel}`).addEventListener("input", applyPaletteAdjustments);
$("palette").addEventListener("input", (event) => {
  if (event.target.matches("input[type=color]")) resetPaletteAdjustments();
  $("color-select").value = "";
  markOrb();
});
$("palette-name").addEventListener("input", markOrb);
$("preview-seed").addEventListener("input", availability);
for (const id of ["world-seed", "output-count"]) $(id).addEventListener("input", updateBatchSeeds);
$("member-select").addEventListener("change", availability);
$("collection-name").oninput = markCollection;
for (const id of ["universe-name", "config-fields"]) $(id).addEventListener("input", () => { universeDirty = true; $("universe-status").textContent = libraryStatus(universe, "universe", true); availability(); });
$("export-select").onchange = drawExport;
window.addEventListener("beforeunload", (event) => { if (orbDirty || collectionDirty || universeDirty) { event.preventDefault(); event.returnValue = ""; } });
async function start() {
  if (location.protocol === "file:") throw new Error("Start start_web.cmd and open its localhost address.");
  await refreshLibraries(true);
  $("type").replaceChildren(...bootstrap.types.map((type) => option(type.id, type.name)));
  $("world-seed").value = bootstrap.suggested_seed ?? 20261120;
  updateBatchSeeds();
  showCollection(runCollection || { name: "New collection", content: { orb_presets: [], colors: {} } });
  showUniverse(runUniverse || { name: "New universe", content: clone(bootstrap.settings) });
  initBuilderHelp();
  await refreshExports(); poll();
}
start().catch(report);
