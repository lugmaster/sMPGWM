const $ = id => document.getElementById(id);
const clone = value => structuredClone(value);
const title = value => value.replaceAll("_", " ").replace(/\b\w/g, character => character.toUpperCase());
const terminal = new Set(["complete", "failed", "cancelled"]);
let bootstrap = null;
let catalogue = null;
let selected = -1;
let dirty = false;
let busy = false;
let activeJob = null;
let previewGeneration = 0;
let previewSnapshot = null;
let paletteBaseline = [];
let undoType = null;

async function api(path, payload) {
  const response = await fetch(path, payload === undefined ? {} : {
    method: "POST",
    headers: { "Content-Type": "application/json", "X-Celestial-Request": "1" },
    body: JSON.stringify(payload),
  });
  const result = await response.json();
  if (!response.ok) throw new Error(result.error || response.statusText);
  return result;
}

function showError(error) {
  $("error").textContent = error.message || String(error);
  $("error").hidden = false;
}

function action(id, callback) {
  $(id).addEventListener("click", async () => {
    if (busy) return;
    busy = true;
    $("error").hidden = true;
    availability();
    try { await callback(); }
    catch (error) { showError(error); }
    finally { busy = false; availability(); }
  });
}

function option(value, label) {
  const element = document.createElement("option");
  element.value = value;
  element.textContent = label;
  return element;
}

function celestial() { return catalogue?.celestials[selected] ?? null; }
function scene() { return bootstrap?.types.find(item => item.id === celestial()?.scene_type); }
function snapshot() { return JSON.stringify(celestial()); }
function discardChanges() { return !dirty || window.confirm("Discard unsaved changes to this definition?"); }

function availability() {
  const ready = bootstrap !== null && catalogue !== null;
  const member = celestial();
  $("catalogue-controls").disabled = busy || !ready;
  $("celestial-controls").disabled = busy || !member;
  $("load-definition").disabled = busy || !$("saved-definition").value;
  $("delete-definition").disabled = busy || !catalogue?.key;
  $("save-definition").disabled = busy || !ready;
  $("save-as-definition").disabled = busy || !ready;
  $("add-celestial").disabled = busy || !ready || !bootstrap.types.length;
  $("duplicate-celestial").disabled = busy || !member;
  $("remove-celestial").disabled = busy || !member;
  $("generate-preview").disabled = busy || !member || activeJob !== null;
  $("cancel-preview").disabled = busy || activeJob === null;
  $("undo-type").disabled = busy || !undoType;
  $("export-definition").disabled = busy || dirty || !catalogue?.key;
  for (const button of $("members").querySelectorAll("button")) button.disabled = busy;
  $("save-state").textContent = !ready ? "Loading…" : dirty ? "Unsaved changes" : "Saved";
  $("save-state").classList.toggle("dirty", dirty);
}

function markDirty() {
  dirty = true;
  $("export-status").textContent = "Save your changes before exporting.";
  if (previewSnapshot && snapshot() !== previewSnapshot)
    $("preview-status").textContent = "Settings changed. Generate a new preview to see the current celestial.";
  availability();
}

function renderDefinitions() {
  const previous = catalogue?.key || $("saved-definition").value;
  $("saved-definition").replaceChildren(...bootstrap.definitions.map(entry => option(entry.key, `${entry.name} · v${entry.version}`)));
  if (bootstrap.definitions.some(entry => entry.key === previous)) $("saved-definition").value = previous;
}

async function refreshDefinitions() {
  bootstrap = await api("/api/bootstrap");
  renderDefinitions();
}

function renderMembers() {
  $("members").replaceChildren();
  $("member-count").textContent = catalogue.celestials.length;
  catalogue.celestials.forEach((member, index) => {
    const row = document.createElement("div");
    row.setAttribute("role", "listitem");
    const button = document.createElement("button");
    button.type = "button";
    button.className = "member-row";
    button.classList.toggle("selected", index === selected);
    button.setAttribute("aria-pressed", String(index === selected));
    const name = document.createElement("span");
    name.className = "member-name";
    name.textContent = member.name || "Unnamed celestial";
    const identity = document.createElement("span");
    identity.className = "member-id";
    identity.textContent = member.id || "No ID";
    const metadata = document.createElement("span");
    metadata.className = "member-meta";
    metadata.textContent = `${title(member.scene_type)} · ${member.roles.map(title).join(", ") || "No roles"}`;
    button.append(name, identity, metadata);
    button.addEventListener("click", () => {
      if (busy || selected === index) return;
      selectMember(index);
    });
    row.append(button);
    $("members").append(row);
  });
}

function resetPreview() {
  previewGeneration++;
  if (activeJob !== null) api("/api/preview/cancel", { id: activeJob }).catch(showError);
  activeJob = null;
  previewSnapshot = null;
  $("preview-image").hidden = true;
  $("preview-image").removeAttribute("src");
  $("preview-placeholder").hidden = false;
  $("preview-status").textContent = "Previews use standard lighting and can be generated before saving.";
}

function selectMember(index) {
  resetPreview();
  selected = index;
  undoType = null;
  renderMembers();
  renderMember();
  availability();
}

function installCatalogue(document, isDirty = false) {
  resetPreview();
  catalogue = document;
  dirty = isDirty;
  selected = document.celestials.length ? 0 : -1;
  undoType = null;
  $("definition-name").value = document.name;
  $("definition-version").value = document.version;
  $("export-status").textContent = isDirty ? "Save your changes before exporting." : "Ready to export the saved definition.";
  renderDefinitions();
  renderMembers();
  renderMember();
}

function checkboxes(container, entries, enabled, update) {
  $(container).replaceChildren();
  for (const entry of entries) {
    const identity = typeof entry === "string" ? entry : entry.id;
    const label = document.createElement("label");
    const input = document.createElement("input");
    input.type = "checkbox";
    input.value = identity;
    input.checked = enabled.includes(identity);
    input.addEventListener("change", () => {
      update([...$(container).querySelectorAll("input:checked")].map(item => item.value));
      markDirty();
      renderMembers();
    });
    label.append(input, document.createTextNode(typeof entry === "string" ? title(entry) : entry.label));
    $(container).append(label);
  }
}

function renderMember() {
  const member = celestial();
  $("empty-editor").hidden = member !== null;
  $("celestial-form").hidden = member === null;
  $("selected-type").textContent = member ? scene()?.name || title(member.scene_type) : "";
  if (!member) return;
  $("celestial-name").value = member.name;
  $("game-type").value = member.game_type;
  $("supports-space-station").checked = member.supports_space_station;
  $("celestial-id").value = member.id;
  $("scene-type").replaceChildren(...bootstrap.types.map(item => option(item.id, item.name)));
  if (!scene()) $("scene-type").append(option(member.scene_type, title(member.scene_type)));
  $("scene-type").value = member.scene_type;
  $("source-resolution").value = member.source_resolution;
  $("dither").checked = member.dither;
  $("weight").value = member.weight;
  checkboxes("roles", bootstrap.roles, member.roles, values => { member.roles = values; });
  checkboxes("sizes", bootstrap.sizes, member.sizes, values => { member.sizes = values; });
  checkboxes("layers", Object.keys(member.layers), Object.keys(member.layers).filter(key => member.layers[key]), values => {
    for (const key of Object.keys(member.layers)) member.layers[key] = values.includes(key);
  });
  resetHsvBaseline();
  renderPalette();
}

function resetHsvBaseline() {
  paletteBaseline = [...celestial().colors];
  for (const id of ["hue", "saturation", "value"]) $(id).value = "0";
  updateHsvLabels();
}

function updateHsvLabels() {
  $("hue-value").textContent = `${$("hue").value}°`;
  $("saturation-value").textContent = `${$("saturation").value}%`;
  $("value-value").textContent = `${$("value").value}%`;
}

function renderPalette() {
  const member = celestial();
  $("palette").replaceChildren();
  member.colors.forEach((rgba, index) => {
    const tile = document.createElement("div");
    tile.className = "palette-color";
    const description = document.createElement("span");
    description.className = "palette-label";
    const group = member.palette_groups.find(item => index >= item.offset && index < item.offset + item.count);
    description.textContent = group ? `${group.node} · ${group.uniform.replaceAll("_", " ")} ${index - group.offset + 1}` : `Color ${index + 1}`;
    const inputs = document.createElement("div");
    inputs.className = "palette-inputs";
    const colorLabel = document.createElement("label");
    colorLabel.className = "field";
    colorLabel.textContent = "Color";
    const color = document.createElement("input");
    color.type = "color";
    color.value = rgba.slice(0, 7);
    color.setAttribute("aria-label", `${description.textContent} color`);
    colorLabel.append(color);
    const alphaLabel = document.createElement("label");
    alphaLabel.className = "field";
    alphaLabel.textContent = "Alpha";
    const alpha = document.createElement("input");
    alpha.type = "number";
    alpha.min = "0";
    alpha.max = "255";
    alpha.step = "1";
    alpha.required = true;
    alpha.value = parseInt(rgba.slice(7, 9), 16);
    alpha.setAttribute("aria-label", `${description.textContent} alpha`);
    alphaLabel.append(alpha);
    const hex = document.createElement("span");
    hex.className = "palette-hex";
    hex.textContent = rgba;
    const update = () => {
      if (!alpha.validity.valid) { markDirty(); return; }
      member.colors[index] = color.value.toLowerCase() + Number(alpha.value).toString(16).padStart(2, "0");
      hex.textContent = member.colors[index];
      resetHsvBaseline();
      markDirty();
    };
    color.addEventListener("input", update);
    alpha.addEventListener("input", update);
    inputs.append(colorLabel, alphaLabel);
    tile.append(description, inputs, hex);
    $("palette").append(tile);
  });
}

function adjustColor(rgba, hueDelta, saturationDelta, valueDelta) {
  const rgb = [1, 3, 5].map(offset => parseInt(rgba.slice(offset, offset + 2), 16) / 255);
  const maximum = Math.max(...rgb), minimum = Math.min(...rgb), delta = maximum - minimum;
  let hue = 0;
  if (delta) {
    if (maximum === rgb[0]) hue = ((rgb[1] - rgb[2]) / delta) % 6;
    else if (maximum === rgb[1]) hue = (rgb[2] - rgb[0]) / delta + 2;
    else hue = (rgb[0] - rgb[1]) / delta + 4;
    hue *= 60;
  }
  hue = ((hue + hueDelta) % 360 + 360) % 360;
  const saturation = Math.max(0, Math.min(1, (maximum ? delta / maximum : 0) + saturationDelta));
  const value = Math.max(0, Math.min(1, maximum + valueDelta));
  const chroma = value * saturation;
  const x = chroma * (1 - Math.abs((hue / 60) % 2 - 1));
  const channels = [[chroma, x, 0], [x, chroma, 0], [0, chroma, x], [0, x, chroma], [x, 0, chroma], [chroma, 0, x]][Math.floor(hue / 60)];
  return "#" + channels.map(channel => Math.round((channel + value - chroma) * 255).toString(16).padStart(2, "0")).join("") + rgba.slice(7, 9);
}

function uniqueId(name) {
  const base = name.toLowerCase().replace(/[^a-z0-9]+/g, "_").replace(/^_+|_+$/g, "") || "celestial";
  const ids = new Set(catalogue.celestials.map(member => member.id));
  let candidate = base;
  for (let suffix = 2; ids.has(candidate); suffix++) candidate = `${base}_${suffix}`;
  return candidate;
}

function applyType(member, type) {
  member.scene_type = type.id;
  member.scene = type.scene;
  member.layers = Object.fromEntries(type.layers.map(layer => [layer.id, layer.default_enabled]));
  member.palette_groups = clone(type.palette_groups);
  member.colors = [...type.colors];
}

function validForm(form, controls) {
  const fieldset = $(controls);
  const disabled = fieldset.disabled;
  fieldset.disabled = false;
  for (const id of ["definition-version", "weight"]) {
    const input = $(id);
    const value = Number(input.value);
    input.setCustomValidity(!Number.isFinite(value) || value <= 0 ? "Enter a positive number." : "");
  }
  const valid = $(form).reportValidity();
  fieldset.disabled = disabled;
  return valid;
}

function validForms() {
  if (!validForm("catalogue-form", "catalogue-controls")) return false;
  if (celestial() && !validForm("celestial-form", "celestial-controls")) return false;
  return true;
}

async function save(saveAs = false) {
  if (!validForms()) return;
  let name = catalogue.name;
  if (saveAs) {
    name = window.prompt("Name for the new definition", `${catalogue.name} Copy`);
    if (name === null) return;
    name = name.trim();
    if (!name) throw new Error("Enter a name for the new definition.");
  }
  const currentIndex = selected;
  const saved = await api("/api/definitions/save", {
    key: catalogue.key || null, name, version: catalogue.version,
    celestials: catalogue.celestials, save_as: saveAs,
  });
  catalogue = saved;
  dirty = false;
  $("definition-name").value = saved.name;
  $("definition-version").value = saved.version;
  selected = Math.min(currentIndex, saved.celestials.length - 1);
  await refreshDefinitions();
  renderMembers();
  renderMember();
  $("export-status").textContent = "Ready to export the saved definition.";
}

async function pollPreview(id, generation, requestedSnapshot) {
  while (activeJob === id && generation === previewGeneration) {
    await new Promise(resolve => setTimeout(resolve, 600));
    if (activeJob !== id || generation !== previewGeneration) return;
    let result;
    try { result = await api(`/api/previews/${encodeURIComponent(id)}`); }
    catch (error) {
      if (generation !== previewGeneration) return;
      activeJob = null;
      $("preview-status").textContent = "Could not read preview status. Generate a new preview to retry.";
      showError(error);
      availability();
      return;
    }
    if (generation !== previewGeneration) return;
    $("preview-status").textContent = result.status === "queued" ? "Preview queued…" : "Rendering preview…";
    if (!terminal.has(result.status)) continue;
    activeJob = null;
    if (result.status === "failed") {
      $("preview-status").textContent = "Preview failed.";
      showError(result.error || "The renderer could not generate a preview.");
    } else if (result.status === "cancelled") $("preview-status").textContent = "Preview cancelled.";
    else {
      previewSnapshot = requestedSnapshot;
      const image = $("preview-image");
      image.alt = `Preview of ${JSON.parse(requestedSnapshot).name}`;
      image.src = result.image || `/previews/${encodeURIComponent(id)}.png`;
      image.hidden = false;
      $("preview-placeholder").hidden = true;
      $("preview-status").textContent = snapshot() === requestedSnapshot ? "Preview ready." : "Preview ready for earlier settings. Generate again to see your changes.";
    }
    availability();
  }
}

$("definition-name").addEventListener("input", () => { catalogue.name = $("definition-name").value; markDirty(); });
$("definition-version").addEventListener("input", () => { catalogue.version = Number($("definition-version").value); markDirty(); });
for (const [id, key, numeric] of [["game-type", "game_type", false], ["celestial-name", "name", false], ["celestial-id", "id", false], ["source-resolution", "source_resolution", true], ["weight", "weight", true]]) {
  $(id).addEventListener("input", () => {
    celestial()[key] = numeric ? Number($(id).value) : $(id).value;
    markDirty();
    if (key === "name" || key === "id") renderMembers();
  });
}
$("supports-space-station").addEventListener("change", () => { celestial().supports_space_station = $("supports-space-station").checked; markDirty(); });
$("dither").addEventListener("change", () => { celestial().dither = $("dither").checked; markDirty(); });
$("scene-type").addEventListener("change", () => {
  const member = celestial();
  const type = bootstrap.types.find(item => item.id === $("scene-type").value);
  if (!type || member.scene_type === type.id) return;
  undoType = clone(member);
  applyType(member, type);
  renderMember();
  renderMembers();
  markDirty();
});
for (const id of ["hue", "saturation", "value"]) {
  $(id).addEventListener("input", () => {
    celestial().colors = paletteBaseline.map(color => adjustColor(color, Number($("hue").value), Number($("saturation").value) / 100, Number($("value").value) / 100));
    updateHsvLabels();
    renderPalette();
    markDirty();
  });
}
for (const id of ["catalogue-form", "celestial-form"]) $(id).addEventListener("submit", event => event.preventDefault());
window.addEventListener("beforeunload", event => { if (dirty) { event.preventDefault(); event.returnValue = ""; } });

action("load-definition", async () => {
  if (!discardChanges()) return;
  installCatalogue(await api(`/api/definitions/${encodeURIComponent($("saved-definition").value)}`));
});
action("new-definition", () => {
  if (!discardChanges()) return;
  installCatalogue({ key: null, name: "New Definition", version: 1.2, celestials: [] }, true);
  $("definition-name").focus();
});
action("save-definition", () => save());
action("save-as-definition", () => save(true));
action("delete-definition", async () => {
  if (!catalogue.key || !window.confirm(`Delete “${catalogue.name}”?${dirty ? " Unsaved changes will also be discarded." : ""}`)) return;
  await api("/api/definitions/delete", { key: catalogue.key });
  await refreshDefinitions();
  if (bootstrap.definitions.length) installCatalogue(await api(`/api/definitions/${encodeURIComponent(bootstrap.definitions[0].key)}`));
  else installCatalogue({ key: null, name: "New Definition", version: 1.2, celestials: [] }, true);
});
action("add-celestial", () => {
  const type = bootstrap.types.find(item => item.id === "terran_dry") || bootstrap.types[0];
  const member = { id: uniqueId("New Celestial"), name: "New Celestial", game_type: "terran", supports_space_station: true, source_resolution: 4096, dither: false, roles: ["planets"], sizes: [...bootstrap.sizes], weight: 1 };
  applyType(member, type);
  catalogue.celestials.push(member);
  selectMember(catalogue.celestials.length - 1);
  markDirty();
});
action("duplicate-celestial", () => {
  const member = clone(celestial());
  member.name += " Copy";
  member.id = uniqueId(member.id + "_copy");
  catalogue.celestials.push(member);
  selectMember(catalogue.celestials.length - 1);
  markDirty();
});
action("remove-celestial", () => {
  if (!window.confirm(`Remove “${celestial().name}” from this definition?`)) return;
  catalogue.celestials.splice(selected, 1);
  selectMember(Math.min(selected, catalogue.celestials.length - 1));
  markDirty();
});
action("undo-type", () => {
  if (!undoType) return;
  const member = celestial();
  for (const key of ["scene_type", "scene", "layers", "palette_groups", "colors"]) member[key] = clone(undoType[key]);
  undoType = null;
  renderMember();
  renderMembers();
  markDirty();
});
action("reset-colors", () => {
  if (!scene()) return;
  celestial().colors = [...scene().colors];
  celestial().palette_groups = clone(scene().palette_groups);
  resetHsvBaseline();
  renderPalette();
  markDirty();
});
action("reset-hsv", () => {
  celestial().colors = [...paletteBaseline];
  resetHsvBaseline();
  renderPalette();
  markDirty();
});
action("generate-preview", async () => {
  if (!validForm("celestial-form", "celestial-controls")) return;
  const requestedSnapshot = snapshot();
  const generation = ++previewGeneration;
  $("preview-status").textContent = "Starting preview…";
  const result = await api("/api/preview", { celestial: clone(celestial()) });
  activeJob = result.id;
  void pollPreview(result.id, generation, requestedSnapshot);
});
action("cancel-preview", async () => {
  if (!activeJob) return;
  await api("/api/preview/cancel", { id: activeJob });
  previewGeneration++;
  activeJob = null;
  $("preview-status").textContent = "Preview cancelled.";
});
action("export-definition", async () => {
  if (dirty || !catalogue.key) return;
  const result = await api("/api/export", { key: catalogue.key });
  $("export-status").textContent = `Exported ${result.count} celestials · v${result.version}. ${result.path}`;
});

async function start() {
  busy = true;
  availability();
  try {
    await refreshDefinitions();
    const initial = bootstrap.definitions.find(item => item.key === "current_game") || bootstrap.definitions[0];
    if (initial) installCatalogue(await api(`/api/definitions/${encodeURIComponent(initial.key)}`));
    else installCatalogue({ key: null, name: "New Definition", version: 1.2, celestials: [] }, true);
  } catch (error) { showError(error); }
  finally { busy = false; availability(); }
}

void start();
