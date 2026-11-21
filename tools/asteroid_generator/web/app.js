"use strict";

const form = document.querySelector("#batch-form");
const runButton = document.querySelector("#run-button");
const cancelButton = document.querySelector("#cancel-button");
const historySelect = document.querySelector("#job-history");
const atlasImage = document.querySelector("#atlas-image");
const viewport = document.querySelector("#atlas-viewport");
const activeStates = new Set(["queued", "running", "assembling", "compounding"]);
const seedNames = new Set(["style_seed", "shape_seed", "spin_seed", "compound_seed"]);
const textNames = new Set(["variants", "template", "rotation", "material_preset_id"]);
let defaults = null;
let limits = { max_atlas_dimension: 8192, max_atlas_pixels: 16777216, max_frames: 4096 };
let ready = false;
let submitting = false;
let activeJobId = null;
let selectedJobId = null;
let pollTimer = null;
let recentJobs = [];
let zoom = "fit";
let shownAtlasUrl = null;
let outputTab = "normal";
const outputZoom = {normal: "fit", compound: "fit"};
for (const tab of document.querySelectorAll('[data-output]')) {
  tab.addEventListener('click', () => {
    outputZoom[outputTab] = zoom;
    outputTab = tab.dataset.output;
    zoom = outputZoom[outputTab];
    for (const other of document.querySelectorAll('[data-output]')) {
      other.setAttribute('aria-selected', String(other === tab));
      other.tabIndex = other === tab ? 0 : -1;
    }
    viewport.setAttribute('aria-labelledby', tab.id);
    const job = recentJobs.find(item => item.id === selectedJobId);
    if (job) showAtlas(job);
  });
  tab.addEventListener('keydown', event => {
    if (!['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) return;
    event.preventDefault();
    const target = document.querySelector(`[data-output="${event.key === 'Home' ? 'normal' : event.key === 'End' ? 'compound' : outputTab === 'normal' ? 'compound' : 'normal'}"]`);
    target.click(); target.focus();
  });
}
const materialSelector = document.querySelector("#material-preset-selector");
const materialDialog = document.querySelector("#material-preset-dialog");
const materialForm = document.querySelector("#material-editor-form");
const materialPresets = new Map();
let editorSource = null;
let editorBaseline = "";
let savingMaterial = false;
const maxMaterials = 64;

function showError(message) {
  const banner = document.querySelector("#error-banner");
  banner.textContent = message || "";
  banner.hidden = !message;
}

async function request(path, options = {}) {
  const controller = new AbortController();
  const timeout = setTimeout(() => controller.abort(), 15000);
  try {
    const response = await fetch(path, { ...options, signal: controller.signal, cache: "no-store", headers: { "Accept": "application/json", ...(options.body ? { "Content-Type": "application/json" } : {}), ...options.headers } });
    let data;
    try { data = await response.json(); } catch { throw new Error(`The server returned an unreadable response (${response.status}).`); }
    if (!response.ok) throw new Error(typeof data.error === "string" ? data.error : (data.message || `Request failed (${response.status}).`));
    return data;
  } catch (error) {
    if (error.name === "AbortError") throw new Error("The local server took too long to respond. Check that it is still running.");
    if (error instanceof TypeError) throw new Error("Cannot reach the local server. Check that the workshop is running.");
    throw error;
  } finally { clearTimeout(timeout); }
}

function materialKey(id, revision) { return `${id}:${revision}`; }

function rememberMaterialPreset(preset) {
  materialPresets.set(materialKey(preset.id, preset.revision), structuredClone(preset));
}

function selectedMaterialPreset() {
  return materialPresets.get(materialKey(form.elements.material_preset_id.value, Number(form.elements.material_preset_revision.value)));
}

function refreshMaterialSelector() {
  const selected = materialSelector.value;
  materialSelector.replaceChildren();
  const presets = [...materialPresets.values()].sort((a, b) => {
    if (a.id === "default" && b.id !== "default") return -1;
    if (b.id === "default" && a.id !== "default") return 1;
    return a.name.localeCompare(b.name) || b.revision - a.revision;
  });
  for (const preset of presets) materialSelector.add(new Option(`${preset.name} / r${preset.revision}`, materialKey(preset.id, preset.revision)));
  if (materialPresets.has(selected)) materialSelector.value = selected;
  materialSelector.disabled = presets.length === 0;
}

function selectMaterialPreset(id, revision = 0) {
  let preset = materialPresets.get(materialKey(id, revision));
  if (!revision) {
    for (const candidate of materialPresets.values()) {
      if (candidate.id === id && (!preset || candidate.revision > preset.revision)) preset = candidate;
    }
  }
  refreshMaterialSelector();
  form.elements.material_preset_id.value = id;
  form.elements.material_preset_revision.value = preset ? preset.revision : revision;
  const key = materialKey(id, preset ? preset.revision : revision);
  if (!preset) materialSelector.add(new Option(`Unavailable preset / r${revision}`, key));
  materialSelector.value = key;
  updateMaterialSummary();
}

function materialKind(family, values) {
  return (values.source_family || family).startsWith("Ore") ? "ore" : "crystal";
}

function materialCounts(materials) {
  const counts = { ore: 0, crystal: 0 };
  for (const [family, values] of Object.entries(materials)) counts[materialKind(family, values)]++;
  return counts;
}

function updateMaterialSummary(variants = form.elements.variants.value) {
  const preset = selectedMaterialPreset();
  const counts = preset ? materialCounts(preset.materials) : null;
  document.querySelector("#edit-material-preset").disabled = !preset;
  document.querySelector("#material-preset-summary").textContent = !preset
    ? "This saved preset could not be loaded. Select an available preset."
    : variants === "plain"
      ? "Plain-only batches have no ore or crystal materials to change."
      : `Saved revision ${preset.revision}: ${counts.ore} ores and ${counts.crystal} crystals. ${counts.ore + counts.crystal ? "Only these entries will be generated." : "This preset generates plain asteroids only."}`;
}

materialSelector.addEventListener("change", () => {
  const preset = materialPresets.get(materialSelector.value);
  if (!preset) return;
  form.elements.material_preset_id.value = preset.id;
  form.elements.material_preset_revision.value = preset.revision;
  updateEstimate();
});

function chooseMaterialTab(kind) {
  for (const tab of document.querySelectorAll("[data-material-tab]")) {
    const selected = tab.dataset.materialTab === kind;
    tab.setAttribute("aria-selected", String(selected));
    tab.tabIndex = selected ? 0 : -1;
    document.querySelector(`#${tab.dataset.materialTab}-material-panel`).hidden = !selected;
  }
}

for (const tab of document.querySelectorAll("[data-material-tab]")) {
  tab.addEventListener("click", () => chooseMaterialTab(tab.dataset.materialTab));
  tab.addEventListener("keydown", event => {
    if (!["ArrowLeft", "ArrowRight", "Home", "End"].includes(event.key)) return;
    event.preventDefault();
    const kind = event.key === "Home" ? "ore" : event.key === "End" ? "crystal" : tab.dataset.materialTab === "ore" ? "crystal" : "ore";
    chooseMaterialTab(kind);
    document.querySelector(`[data-material-tab="${kind}"]`).focus();
  });
}

function materialDraft() {
  const materials = {};
  for (const row of materialForm.querySelectorAll("[data-material-family]")) {
    materials[row.dataset.materialFamily] = {
      source_family: row.querySelector('[data-field="source_family"]').value,
      name: row.querySelector('[data-field="name"]').value.trim(),
      use_original: row.querySelector('[data-field="use_original"]').checked,
      color: row.querySelector('[data-field="color"]').value,
      brightness: Number(row.querySelector('[data-field="brightness"]').value),
      roughness: Number(row.querySelector('[data-field="roughness"]').value),
      use_original_roughness: row.querySelector('[data-field="use_original_roughness"]').checked,
    };
  }
  return { name: document.querySelector("#material-preset-name").value.trim(), materials };
}

function materialDirty() { return editorSource && JSON.stringify(materialDraft()) !== editorBaseline; }

function updateEditorState() {
  const dirty = materialDirty();
  const readonly = !editorSource || editorSource.read_only;
  const counts = materialCounts(materialDraft().materials);
  for (const kind of ["ore", "crystal"]) {
    document.querySelector(`#${kind}-material-tab`).textContent = `${kind === "ore" ? "Ores" : "Crystals"} (${counts[kind]})`;
    document.querySelector(`[data-add-material="${kind}"]`).disabled = savingMaterial || counts.ore + counts.crystal >= maxMaterials;
    document.querySelector(`#${kind}-material-empty`).hidden = counts[kind] !== 0;
  }
  for (const button of materialForm.querySelectorAll("[data-remove-material]")) button.disabled = savingMaterial;
  document.querySelector("#save-material-preset").disabled = savingMaterial || readonly || !dirty;
  document.querySelector("#save-material-as-new").disabled = savingMaterial;
  document.querySelector("#close-material-editor").disabled = savingMaterial;
  document.querySelector("#material-editor-state").textContent = savingMaterial
    ? "Saving preset..."
    : dirty ? "Unsaved changes. Your batch still uses the saved preset." : "Only saved presets are applied to batches.";
}

function syncMaterialRow(row) {
  const original = row.querySelector('[data-field="use_original"]').checked;
  const originalRoughness = row.querySelector('[data-field="use_original_roughness"]').checked;
  for (const input of row.querySelectorAll('[data-field]:not([data-field="use_original"])')) {
    input.disabled = savingMaterial || (original && !["name", "source_family"].includes(input.dataset.field))
      || (input.dataset.field === "roughness" && originalRoughness);
  }
  row.classList.toggle("material-original", original);
}

function appendMaterialRow(family, values) {
  const kind = materialKind(family, values);
  const row = document.createElement("div");
  row.className = "material-row";
  row.dataset.materialFamily = family;
  const title = document.createElement("h3");
  title.textContent = kind === "ore" ? "Ore" : "Crystal";
  const heading = document.createElement("div");
  heading.className = "material-row-heading";
  const remove = document.createElement("button");
  remove.type = "button";
  remove.className = "text-button material-remove";
  remove.dataset.removeMaterial = family;
  remove.textContent = "Remove";
  remove.setAttribute("aria-label", `Remove ${values.name || family}`);
  remove.addEventListener("click", () => {
    if (savingMaterial) return;
    row.remove();
    updateEditorState();
    document.querySelector(`[data-add-material="${kind}"]`).focus();
  });
  heading.append(title, remove);
  row.append(heading);
  const sourceLabel = document.createElement("label");
  sourceLabel.textContent = "Base shape / material";
  const source = document.createElement("select");
  source.dataset.field = "source_family";
  for (const [sourceFamily, settings] of Object.entries(materialPresets.get(materialKey("default", 1)).materials)) {
    if (materialKind(sourceFamily, settings) === kind) source.add(new Option(sourceFamily.replace(/(Crystal|\d+)/, " $1"), sourceFamily));
  }
  source.value = values.source_family || family;
  sourceLabel.append(source);
  row.append(sourceLabel);
  const nameLabel = document.createElement("label");
  nameLabel.textContent = "Export name";
  const nameInput = document.createElement("input");
  nameInput.dataset.field = "name";
  nameInput.value = values.name || family;
  nameInput.required = true;
  nameInput.maxLength = 64;
  nameInput.pattern = "[A-Za-z0-9][A-Za-z0-9_\\-]{0,63}";
  nameInput.addEventListener("input", () => remove.setAttribute("aria-label", `Remove ${nameInput.value || family}`));
  nameLabel.append(nameInput);
  row.append(nameLabel);
  const originalLabel = document.createElement("label");
  originalLabel.className = "material-original-toggle";
  const original = document.createElement("input");
  original.type = "checkbox";
  original.dataset.field = "use_original";
  original.checked = values.use_original;
  original.setAttribute("aria-label", `${family} use original material`);
  originalLabel.append(original, document.createTextNode("Original"));
  row.append(originalLabel);
  for (const [field, labelText] of [["color", "Color"], ["brightness", "Brightness"], ["roughness", "Roughness"]]) {
    const label = document.createElement("label");
    label.textContent = labelText;
    const input = document.createElement("input");
    input.dataset.field = field;
    input.type = field === "color" ? "color" : "number";
    input.value = values[field];
    input.setAttribute("aria-label", `${family} ${labelText.toLowerCase()}`);
    if (field !== "color") {
      input.min = field === "brightness" ? "0.1" : "0";
      input.max = field === "brightness" ? "2" : "1";
      input.step = "0.01";
      input.required = true;
    }
    label.append(input);
    if (field === "roughness") {
      const controls = document.createElement("div");
      controls.className = "material-roughness-controls";
      const originalRoughnessLabel = document.createElement("label");
      originalRoughnessLabel.className = "material-original-toggle";
      const originalRoughness = document.createElement("input");
      originalRoughness.type = "checkbox";
      originalRoughness.dataset.field = "use_original_roughness";
      originalRoughness.checked = values.use_original_roughness !== false;
      originalRoughness.setAttribute("aria-label", `${family} original roughness`);
      originalRoughnessLabel.append(originalRoughness, document.createTextNode("Original roughness"));
      controls.append(label, originalRoughnessLabel);
      row.append(controls);
    } else {
      row.append(label);
    }
  }
  document.querySelector(`#${kind}-material-rows`).append(row);
  syncMaterialRow(row);
  return row;
}

function addMaterial(kind) {
  if (savingMaterial || !editorSource) return;
  const materials = materialDraft().materials;
  if (Object.keys(materials).length >= maxMaterials) return;
  const originals = materialPresets.get(materialKey("default", 1)).materials;
  const sources = Object.keys(originals).filter(family => materialKind(family, originals[family]) === kind);
  const usedSources = new Set(Object.entries(materials).map(([family, values]) => values.source_family || family));
  const source = sources.find(family => !usedSources.has(family)) || sources[0];
  const prefix = kind === "ore" ? "Ore" : "Crystal";
  let index = 1;
  while (Object.hasOwn(materials, `${prefix}${index}`)) index++;
  const family = `${prefix}${index}`;
  const names = new Set(Object.entries(materials).map(([key, values]) => (values.name || key).toLowerCase()));
  let name = source;
  for (let suffix = 2; names.has(name.toLowerCase()); suffix++) name = `${source}_${suffix}`;
  const row = appendMaterialRow(family, { ...originals[source], source_family: source, name });
  chooseMaterialTab(kind);
  updateEditorState();
  row.querySelector('[data-field="name"]').focus();
}

for (const button of document.querySelectorAll("[data-add-material]")) {
  button.addEventListener("click", () => addMaterial(button.dataset.addMaterial));
}

function renderMaterialEditor(preset) {
  editorSource = structuredClone(preset);
  document.querySelector("#material-preset-name").value = preset.read_only ? "" : preset.name;
  document.querySelector("#material-editor-origin").textContent = preset.read_only
    ? `${preset.name} is protected. Give your edited copy a name and choose Save as new.`
    : `Editing ${preset.name}, revision ${preset.revision}. Save creates a new revision; existing batches keep their saved materials.`;
  for (const kind of ["ore", "crystal"]) document.querySelector(`#${kind}-material-rows`).replaceChildren();
  for (const [family, values] of Object.entries(preset.materials)) appendMaterialRow(family, values);
  document.querySelector("#material-editor-error").hidden = true;
  chooseMaterialTab("ore");
  editorBaseline = JSON.stringify(materialDraft());
  updateEditorState();
}

function closeMaterialEditor() {
  if (savingMaterial) return;
  if (materialDirty() && !window.confirm("Discard the unsaved material changes? Your saved preset will stay unchanged.")) return;
  materialDialog.close();
  editorSource = null;
}

document.querySelector("#edit-material-preset").addEventListener("click", () => {
  const preset = selectedMaterialPreset();
  if (!preset) return;
  renderMaterialEditor(preset);
  materialDialog.showModal();
});
document.querySelector("#close-material-editor").addEventListener("click", closeMaterialEditor);
materialDialog.addEventListener("cancel", event => { event.preventDefault(); closeMaterialEditor(); });
materialForm.addEventListener("input", event => {
  const row = event.target.closest("[data-material-family]");
  if (row) syncMaterialRow(row);
  updateEditorState();
});

async function saveMaterialPreset(asNew) {
  if (savingMaterial || !editorSource) return;
  if (!asNew && editorSource.read_only) return;
  const invalid = materialForm.querySelector(":invalid");
  if (invalid) {
    const panel = invalid.closest('[role="tabpanel"]');
    if (panel) chooseMaterialTab(panel.id.startsWith("ore") ? "ore" : "crystal");
    materialForm.reportValidity();
    return;
  }
  const errorText = document.querySelector("#material-editor-error");
  errorText.hidden = true;
  savingMaterial = true;
  updateEditorState();
  for (const row of materialForm.querySelectorAll("[data-material-family]")) syncMaterialRow(row);
  const draft = materialDraft();
  for (const input of materialForm.querySelectorAll("input, select")) input.disabled = true;
  try {
    const saved = await request("/api/material-presets", { method: "POST", body: JSON.stringify({
      id: asNew ? null : editorSource.id,
      base_revision: asNew ? 0 : editorSource.revision,
      ...draft,
    }) });
    rememberMaterialPreset(saved);
    selectMaterialPreset(saved.id, saved.revision);
    materialDialog.close();
    editorSource = null;
    showError("");
  } catch (error) {
    errorText.textContent = error.message;
    errorText.hidden = false;
  } finally {
    savingMaterial = false;
    for (const input of materialForm.querySelectorAll("input, select")) input.disabled = false;
    if (editorSource) {
      for (const row of materialForm.querySelectorAll("[data-material-family]")) syncMaterialRow(row);
      updateEditorState();
    }
    updateEstimate();
  }
}

materialForm.addEventListener("submit", event => { event.preventDefault(); saveMaterialPreset(false); });
document.querySelector("#save-material-as-new").addEventListener("click", () => saveMaterialPreset(true));

function readSettings() {
  const settings = {};
  for (const [name, value] of new FormData(form)) {
    settings[name] = textNames.has(name) || (name === "resolution" && value.includes("x")) ? value : (seedNames.has(name) && value.trim() === "" ? null : Number(value));
  }
  settings.generate_compounds = form.elements.generate_compounds.checked;
  settings.compound_overlap /= 100;
  return settings;
}

function setSettings(settings, presetSnapshot = null) {
  settings = {...defaults, ...settings, generate_compounds: settings.generate_compounds ?? false};
  form.elements.generate_compounds.checked = settings.generate_compounds;
  if (presetSnapshot) rememberMaterialPreset(presetSnapshot);
  for (const [name, value] of Object.entries(settings)) {
    const input = form.elements.namedItem(name);
    if (input && input.type !== "checkbox") input.value = value === null ? "" : String(name === "compound_overlap" ? value * 100 : value);
  }
  selectMaterialPreset(settings.material_preset_id || "default", settings.material_preset_revision || 0);
  updateEstimate();
}

function frameDimensions(resolution) {
  return typeof resolution === "string" && resolution.includes("x")
    ? resolution.split("x").map(Number) : [Number(resolution), Number(resolution)];
}

function updateEstimate() {
  const settings = readSettings();
  const materialCount = Object.keys(selectedMaterialPreset()?.materials || {}).length;
  const variantsPerRock = settings.variants === "all" ? 1 + materialCount : settings.variants === "pair" && materialCount ? 2 : 1;
  const variants = settings.asteroid_count * variantsPerRock;
  const frames = variants * settings.frame_count;
  const columns = Math.min(settings.atlas_columns || Math.ceil(Math.sqrt(frames)), frames);
  const rows = Math.ceil(frames / columns);
  const [frameWidth, frameHeight] = frameDimensions(settings.resolution);
  const width = columns * frameWidth;
  const height = rows * frameHeight;
  let error = "";
  if (settings.generate_compounds && settings.frame_count < 3) error = "Compounds require at least three frames per asteroid.";
  else if (settings.prop_count_min > settings.prop_count_max) error = "Minimum attachments must not exceed maximum attachments.";
  else if (settings.prop_scale_min > settings.prop_scale_max) error = "Minimum prop scale must not exceed maximum prop scale.";
  else if (settings.margin * 2 >= Math.min(frameWidth, frameHeight)) error = "Margins must leave room for the sprite.";
  else if (frames > limits.max_frames) error = `This batch exceeds ${limits.max_frames.toLocaleString()} frames. Reduce asteroid or frame count.`;
  else if (width > limits.max_atlas_dimension || height > limits.max_atlas_dimension || width * height > limits.max_atlas_pixels) error = "This atlas is too large. Reduce the batch or frame size, or use automatic columns.";
  document.querySelector("#estimate-main").textContent = `${Number.isFinite(variants) ? variants : 0} variants · ${Number.isFinite(frames) ? frames.toLocaleString() : 0} frames`;
  document.querySelector("#estimate-detail").textContent = `${frameWidth} × ${frameHeight} cells · estimated ${width} × ${height} atlas`;
  const errorText = document.querySelector("#validation-error");
  errorText.textContent = error;
  errorText.hidden = !error;
  document.querySelector(".batch-estimate").classList.toggle("estimate-invalid", Boolean(error));
  runButton.disabled = !ready || submitting || Boolean(activeJobId) || Boolean(error) || !selectedMaterialPreset();
  runButton.textContent = submitting ? "Starting batch…" : activeJobId ? "Batch in progress" : "Run batch";
  updateMaterialSummary(settings.variants);
  return !error && Boolean(selectedMaterialPreset());
}

function describeTime(value) {
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? "Saved batch" : date.toLocaleString(undefined, { month: "short", day: "numeric", hour: "2-digit", minute: "2-digit" });
}

function updateHistory() {
  historySelect.replaceChildren();
  if (!recentJobs.length) {
    historySelect.add(new Option("No batches yet", ""));
    return;
  }
  for (const job of recentJobs) {
    historySelect.add(new Option(`${describeTime(job.created_at)} · ${job.status} · ${job.id.slice(0, 6)}`, job.id));
  }
  if (selectedJobId && recentJobs.some(job => job.id === selectedJobId)) historySelect.value = selectedJobId;
}

function rememberJob(job) {
  const index = recentJobs.findIndex(item => item.id === job.id);
  if (index < 0) recentJobs.unshift(job); else recentJobs[index] = job;
  updateHistory();
}

function displayStatus(job) {
  const titles = { queued: "Preparing your batch", running: "Rendering asteroids", assembling: "Assembling the atlas", compounding: "Composing compounds", completed: "Your atlas is ready", failed: "Batch could not finish", cancelled: "Batch cancelled" };
  document.querySelector("#status-title").textContent = titles[job.status] || job.status;
  const badge = document.querySelector("#status-badge");
  badge.textContent = job.status;
  badge.dataset.status = job.status;
  const busy = activeStates.has(job.status);
  const progress = job.progress || {};
  const total = Number(progress.total) || 0;
  const completed = Number(progress.completed) || 0;
  const percent = total ? Math.max(0, Math.min(100, Math.floor(completed / total * 100))) : 0;
  document.querySelector("#status-message").textContent = job.error || progress.message || (job.status === "completed" ? "Every rotation frame has been packed into one transparent image." : "Waiting for Blender…");
  document.querySelector("#progress-row").hidden = !busy;
  document.querySelector("#progress-label").textContent = total ? `${percent}%` : "…";
  const progressBar = document.querySelector("#progress-bar");
  if (total) progressBar.value = percent; else progressBar.removeAttribute("value");
  cancelButton.disabled = !busy;
  const seeds = job.effective_config;
  const seedSummary = document.querySelector("#effective-seeds");
  seedSummary.hidden = !seeds;
  if (seeds) seedSummary.textContent = `Seeds · shape ${seeds.shape_seed} · style ${seeds.style_seed} · spin ${seeds.spin_seed}`;
  const appliedPreset = document.querySelector("#applied-material-preset");
  appliedPreset.hidden = !job.material_preset;
  if (job.material_preset) appliedPreset.textContent = `Materials / ${job.material_preset.name} / revision ${job.material_preset.revision}`;
  document.querySelector("#log-details").hidden = !job.log;
  document.querySelector("#render-log").textContent = job.log || "";
  if (job.error) showError(job.error);
}

function localFileUrl(value) {
  const url = new URL(value, window.location.href);
  if (url.origin !== window.location.origin || !url.pathname.startsWith("/files/")) throw new Error("The server returned an invalid output link.");
  return url.href;
}

function resizeAtlas() {
  if (!atlasImage.naturalWidth || atlasImage.hidden) return;
  const padding = window.innerWidth <= 720 ? 28 : 48;
  const scale = zoom === "fit" ? Math.min((viewport.clientWidth - padding) / atlasImage.naturalWidth, (viewport.clientHeight - padding) / atlasImage.naturalHeight, 1) : Number(zoom);
  atlasImage.style.width = `${Math.max(1, Math.floor(atlasImage.naturalWidth * scale))}px`;
  atlasImage.style.height = `${Math.max(1, Math.floor(atlasImage.naturalHeight * scale))}px`;
}

function showAtlas(job) {
  const result = outputTab === "compound" ? job.compound_result : job.result;
  if (!result) {
    shownAtlasUrl = null;
    atlasImage.onload = null; atlasImage.onerror = null;
    atlasImage.removeAttribute('src'); atlasImage.hidden = true;
    document.querySelector('#downloads').hidden = true;
    document.querySelector('#empty-preview').hidden = false;
    document.querySelector('#atlas-description').textContent = outputTab === 'compound'
      ? job.status === 'compounding' ? 'Composing compounds' : job.error && job.result ? `Compounds: ${job.error}` : job.config?.generate_compounds ? `Compounds: ${job.status}` : 'Compounds not generated'
      : 'Normal atlas pending';
    document.querySelector('#atlas-metadata').textContent = '';
    return;
  }
  const frameWidth = result.gridcell_width ?? result.frame_width ?? result.frame_size;
  const frameHeight = result.gridcell_height ?? result.frame_height ?? result.frame_size;
  const atlasUrl = localFileUrl(result.atlas_url);
  document.querySelector("#download-atlas").href = atlasUrl;
  document.querySelector("#download-metadata").href = localFileUrl(result.metadata_url);
  document.querySelector("#downloads").hidden = false;
  document.querySelector("#atlas-description").textContent = `${result.width.toLocaleString()} × ${result.height.toLocaleString()} px · ${result.frame_count.toLocaleString()} frames`;
  document.querySelector("#atlas-metadata").textContent = `${result.variant_count} variants · ${frameWidth} × ${frameHeight} cells · ${result.columns} columns × ${result.rows} rows`;
  if (outputTab === 'compound') document.querySelector('#atlas-description').textContent = `${result.group_count * 3} doubles / ${result.group_count * 2} triples, static images; mixed footprints`;
  if (shownAtlasUrl !== atlasUrl) {
    shownAtlasUrl = atlasUrl;
    atlasImage.hidden = true;
    atlasImage.onload = () => {
      if (shownAtlasUrl !== atlasUrl || selectedJobId !== job.id) return;
      document.querySelector("#empty-preview").hidden = true;
      atlasImage.hidden = false;
      resizeAtlas();
    };
    atlasImage.onerror = () => showError("The batch finished, but its atlas image could not be loaded. Try selecting the batch again.");
    atlasImage.src = atlasUrl;
  }
}

function schedulePoll(delay = 1000) {
  clearTimeout(pollTimer);
  if (activeJobId) pollTimer = setTimeout(pollJob, delay);
}

async function pollJob() {
  const id = activeJobId;
  if (!id) return;
  try {
    const job = await request(`/api/jobs/${encodeURIComponent(id)}`);
    if (id !== activeJobId) return;
    rememberJob(job);
    displayStatus(job);
    if (selectedJobId === job.id) showAtlas(job);
    if (!activeStates.has(job.status)) {
      activeJobId = null;
      if (selectedJobId === job.id) showAtlas(job);
    }
  } catch (error) { showError(error.message); }
  updateEstimate();
  schedulePoll();
}

form.addEventListener("input", updateEstimate);
form.addEventListener("change", updateEstimate);
form.addEventListener("submit", async event => {
  event.preventDefault();
  if (!ready || submitting || activeJobId || !form.reportValidity() || !updateEstimate()) return;
  submitting = true;
  showError("");
  updateEstimate();
  try {
    const job = await request("/api/jobs", { method: "POST", body: JSON.stringify(readSettings()) });
    selectedJobId = job.id;
    activeJobId = activeStates.has(job.status) ? job.id : null;
    rememberJob(job);
    displayStatus(job);
    showAtlas(job);
    schedulePoll();
  } catch (error) {
    showError(error.message);
    try {
      const data = await request("/api/jobs");
      recentJobs = data.jobs || [];
      const active = recentJobs.find(job => activeStates.has(job.status));
      if (active) {
        activeJobId = active.id;
        selectedJobId = active.id;
        displayStatus(active);
        schedulePoll();
      }
      updateHistory();
    } catch { /* The original request error remains visible. */ }
  } finally { submitting = false; updateEstimate(); }
});

cancelButton.addEventListener("click", async () => {
  if (!activeJobId) return;
  cancelButton.disabled = true;
  try {
    const job = await request(`/api/jobs/${encodeURIComponent(activeJobId)}/cancel`, { method: "POST", body: "{}" });
    rememberJob(job);
    displayStatus(job);
    if (selectedJobId === job.id) showAtlas(job);
    if (!activeStates.has(job.status)) activeJobId = null;
    schedulePoll();
  } catch (error) { showError(error.message); cancelButton.disabled = false; }
  updateEstimate();
});

historySelect.addEventListener("change", async () => {
  const id = historySelect.value;
  if (!id) return;
  selectedJobId = id;
  showError("");
  try {
    const job = await request(`/api/jobs/${encodeURIComponent(id)}`);
    if (selectedJobId !== id) return;
    rememberJob(job);
    if (!activeJobId || activeJobId === id) displayStatus(job);
    showAtlas(job);
    if (job.effective_config || job.config) setSettings(job.effective_config || job.config, job.material_preset);
  } catch (error) { showError(error.message); }
});

document.querySelector("#reset-settings").addEventListener("click", () => { if (defaults) setSettings(defaults); });
for (const button of document.querySelectorAll("[data-zoom]")) {
  button.addEventListener("click", () => {
    zoom = button.dataset.zoom;
    for (const control of document.querySelectorAll("[data-zoom]")) {
      control.classList.toggle("active", control === button);
      control.setAttribute("aria-pressed", String(control === button));
    }
    resizeAtlas();
  });
}
new ResizeObserver(resizeAtlas).observe(viewport);

async function initialize() {
  try {
    const config = await request("/api/config");
    defaults = config.defaults;
    limits = { ...limits, ...config.limits };
    ready = Boolean(config.ready);
    const library = await request("/api/material-presets");
    for (const preset of library.presets || []) rememberMaterialPreset(preset);
    refreshMaterialSelector();
    if (defaults) setSettings(defaults);
    document.querySelector("#reset-settings").disabled = !defaults;
    document.querySelector("#dependency-status").textContent = ready ? (config.blender_version || "Blender ready") : "Setup needs attention";
    if (!ready) showError((config.dependency_errors || ["Blender is not ready."]).join(" "));
    const data = await request("/api/jobs");
    recentJobs = data.jobs || [];
    const active = recentJobs.find(job => activeStates.has(job.status));
    const completed = recentJobs.find(job => job.status === "completed" && job.result);
    selectedJobId = active ? active.id : completed ? completed.id : recentJobs[0]?.id;
    updateHistory();
    const selected = recentJobs.find(job => job.id === selectedJobId);
    if (selected) showAtlas(selected);
    if (active) { activeJobId = active.id; displayStatus(active); schedulePoll(); }
    else if (recentJobs.length) displayStatus(recentJobs.find(job => job.id === selectedJobId) || recentJobs[0]);
    updateEstimate();
  } catch (error) { showError(error.message); document.querySelector("#dependency-status").textContent = "Server unavailable"; updateEstimate(); }
}

initialize();
