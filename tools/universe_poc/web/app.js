"use strict";

const ui = Object.fromEntries([
  "workspace", "launch-help", "error", "config-form", "settings", "config-fields",
  "generate", "reset", "system-count", "world-size", "export-size", "status",
  "status-detail", "run-time", "log", "log-details", "run-select", "run-info",
  "image-tabs", "empty-state", "image-view", "preview-image", "preview-link",
  "image-caption", "open-image", "detail-image", "preset-controls", "preset-name",
  "save-preset", "preset-select", "load-preset", "preset-status"
].map(id => [id, document.getElementById(id)]));

const labels = {
  seed: "Universe seed", layout_count: "Layouts per run", count: "System count",
  width_world: "World width", height_world: "World height",
  minimum_system_gap_world: "System gap", placement_attempts: "Placement attempts",
  edge_margin_world: "Map-edge margin", horizontal_stretch: "Horizontal stretch",
  scale_divisor: "Export scale divisor", chunk_size_world: "Chunk size",
  draw_grid: "Draw chunk grid", draw_orbits: "Draw orbital lanes",
  draw_system_bounds: "Draw system envelopes", center_radius_world: "Placement band radius",
  system_radius_world: "Maximum system radius", sun_diameter_world: "Sun diameter",
  planet_diameter_world: "Planet diameter", moon_diameter_world: "Moon diameter",
  planet_count: "Planets per system", moon_count: "Moons per planet",
  orbit_gap_world: "Planetary clearance", moon_orbit_gap_world: "Moon clearance",
  orbit_jitter_world: "Extra orbital spacing", system_padding_world: "System padding",
  variants_per_preset: "Planet variants", sun_variants: "Sun variants",
  moon_variants: "Moon variants", timeout_seconds: "Render timeout (seconds)"
};
let defaults = null;
let configBase = null;
let runs = [];
let fields = [];
let previousStatus = null;
let activeImage = null;
let submitting = false;
let connected = false;
let presetBusy = false;

function showError(message) {
  ui.error.textContent = message || "";
  ui.error.hidden = !message;
}

async function request(path, options = {}) {
  const response = await fetch(path, { cache: "no-store", ...options });
  const value = await response.json();
  if (!response.ok) throw new Error(value.error || `Request failed (${response.status}).`);
  return value;
}

function title(key) {
  return labels[key] || key.replaceAll("_", " ").replace(/^./, character => character.toUpperCase());
}

function scalarField(value, path, labelText) {
  const wrapper = document.createElement("label");
  wrapper.className = "field";
  const label = document.createElement("span");
  label.className = "field-label";
  label.textContent = labelText;
  const input = document.createElement("input");
  input.name = path.join(".");
  if (typeof value === "boolean") {
    input.type = "checkbox";
    input.checked = value;
    wrapper.classList.add("checkbox-field");
    wrapper.append(input, label);
  } else {
    input.type = "number";
    input.required = true;
    input.min = "0";
    input.step = path.at(-1) === "horizontal_stretch" ? "any" : "1";
    input.value = String(value);
    wrapper.append(label, input);
  }
  fields.push({ input, path, boolean: typeof value === "boolean" });
  input.addEventListener("input", () => {
    input.setCustomValidity("");
    updateMetrics();
    ui["preset-status"].textContent = "Current settings have unsaved changes.";
  });
  return wrapper;
}

function appendFields(container, object, path) {
  for (const [key, value] of Object.entries(object)) {
    const fieldPath = [...path, key];
    if (typeof value === "number" || typeof value === "boolean") {
      container.append(scalarField(value, fieldPath, title(key)));
    } else if (Array.isArray(value) && value.length === 2 && value.every(item => typeof item === "number")) {
      const range = document.createElement("fieldset");
      range.className = "range-field";
      const legend = document.createElement("legend");
      legend.textContent = title(key);
      const inputs = document.createElement("div");
      inputs.className = "range-inputs";
      inputs.append(scalarField(value[0], [...fieldPath, 0], "Minimum"), scalarField(value[1], [...fieldPath, 1], "Maximum"));
      range.append(legend, inputs);
      container.append(range);
    } else if (key === "placement_bands") {
      for (let index = 0; index < value.length; index++) {
        const heading = document.createElement("h3");
        heading.className = "nested-heading";
        heading.textContent = `${title(value[index].id)} band`;
        container.append(heading);
        appendFields(container, value[index], [...fieldPath, index]);
      }
    }
  }
}

function renderForm(config = defaults) {
  configBase = structuredClone(config);
  fields = [];
  ui["config-fields"].replaceChildren();
  const groups = [
    ["Run settings", { seed: config.seed, layout_count: config.layout_count }, [], true],
    ["Universe & spacing", config.universe, ["universe"], true],
    ["Preview & overlays", config.preview, ["preview"], false],
    ["Large systems", config.size_sets.large, ["size_sets", "large"], false],
    ["Medium systems", config.size_sets.medium, ["size_sets", "medium"], false],
    ["Small systems & bands", config.size_sets.small, ["size_sets", "small"], false],
    ["Sprite generation", config.generation, ["generation"], false]
  ];
  for (const [name, object, path, open] of groups) {
    const details = document.createElement("details");
    details.className = "settings-group";
    details.open = open;
    const summary = document.createElement("summary");
    summary.textContent = name;
    const container = document.createElement("div");
    container.className = "group-fields";
    appendFields(container, object, path);
    details.append(summary, container);
    ui["config-fields"].append(details);
  }
  updateMetrics();
}

function readConfig(validate) {
  const config = structuredClone(configBase);
  for (const field of fields) {
    const value = field.boolean ? field.input.checked : field.input.valueAsNumber;
    if (validate && !field.boolean) {
      if (!Number.isFinite(value) || (field.input.step !== "any" && !Number.isSafeInteger(value))) {
        field.input.setCustomValidity("Enter a finite, safe integer (at most 9,007,199,254,740,991). Use config.json and the CLI for larger seeds.");
        field.input.closest("details").open = true;
        field.input.reportValidity();
        throw new Error(`Check ${field.input.name}: the value cannot be represented safely in the browser.`);
      }
    }
    let target = config;
    for (const key of field.path.slice(0, -1)) target = target[key];
    target[field.path.at(-1)] = value;
  }
  return config;
}

function updateMetrics() {
  if (!defaults) return;
  const config = readConfig(false);
  const number = value => Number.isFinite(value) ? value.toLocaleString() : "—";
  ui["system-count"].textContent = number(Object.values(config.size_sets).reduce((sum, group) => sum + group.count, 0));
  ui["world-size"].textContent = `${number(config.universe.width_world)} × ${number(config.universe.height_world)}`;
  ui["export-size"].textContent = `${number(config.universe.width_world / config.preview.scale_divisor)} × ${number(config.universe.height_world / config.preview.scale_divisor)} px`;
}

function imageUrl(run, name) {
  return `/runs/${encodeURIComponent(run.id)}/${encodeURIComponent(name)}`;
}

function imageName(name) {
  if (name === "overview.png") return "Overview";
  if (name === "sprite_catalogue.png") return "Sprite catalogue";
  const match = name.match(/^universe_(\d+)_screen\.png$/);
  return match ? `Layout ${Number(match[1])}` : name;
}

function selectImage(run, name) {
  activeImage = name;
  const url = imageUrl(run, name);
  ui["preview-image"].src = url;
  ui["preview-image"].alt = `${imageName(name)} for universe seed ${run.seed}`;
  ui["preview-link"].href = url;
  ui["open-image"].href = url;
  ui["image-caption"].textContent = name;
  const detailName = name.endsWith("_screen.png") ? name.replace("_screen.png", ".png") : null;
  const hasDetail = detailName && run.images.includes(detailName);
  ui["detail-image"].hidden = !hasDetail;
  if (hasDetail) ui["detail-image"].href = imageUrl(run, detailName);
  else ui["detail-image"].removeAttribute("href");
  for (const button of ui["image-tabs"].children) button.setAttribute("aria-pressed", String(button.dataset.image === name));
}

function renderRun() {
  const run = runs.find(item => item.id === ui["run-select"].value);
  ui["image-tabs"].replaceChildren();
  const images = run ? run.images.filter(name => name === "overview.png" || name === "sprite_catalogue.png" || /^universe_\d+_screen\.png$/.test(name)) : [];
  images.sort((left, right) => {
    const rank = name => name === "overview.png" ? 0 : name === "sprite_catalogue.png" ? 2 : 1;
    return rank(left) - rank(right) || left.localeCompare(right);
  });
  ui["image-view"].hidden = !images.length;
  ui["empty-state"].hidden = !!images.length;
  ui["run-info"].textContent = run
    ? `${run.id} · ${run.status}${Number.isFinite(run.elapsed_seconds) ? ` · ${run.elapsed_seconds.toFixed(1)} seconds` : ""}${images.length ? "" : " · No preview images available."}`
    : "Generate a universe to see its maps here.";
  for (const name of images) {
    const button = document.createElement("button");
    button.type = "button";
    button.textContent = imageName(name);
    button.dataset.image = name;
    button.addEventListener("click", () => selectImage(run, name));
    ui["image-tabs"].append(button);
  }
  if (images.length) selectImage(run, images.includes(activeImage) ? activeImage : images[0]);
}

async function refreshRuns(preferredId = null) {
  const selection = preferredId || ui["run-select"].value;
  const result = await request("/api/runs");
  runs = result.runs;
  ui["run-select"].replaceChildren();
  if (!runs.length) {
    ui["run-select"].append(new Option("No iterations yet", ""));
  } else {
    for (const run of runs) ui["run-select"].append(new Option(`${run.id} · ${run.status}`, run.id));
    ui["run-select"].value = runs.some(run => run.id === selection)
      ? selection : (runs.find(run => run.status === "complete") || runs[0]).id;
  }
  ui["run-select"].disabled = !runs.length;
  renderRun();
}

function updateAvailability(running) {
  const disabled = !defaults || !connected || running || submitting || presetBusy;
  ui.settings.disabled = disabled;
  ui["preset-controls"].disabled = disabled;
  ui["load-preset"].disabled = disabled || !ui["preset-select"].value;
  ui.generate.textContent = running || submitting ? "Generating…" : "Generate universe";
}

async function refreshPresets(selectedName = ui["preset-select"].value) {
  const result = await request("/api/presets");
  ui["preset-select"].replaceChildren(new Option(result.presets.length ? "Choose a preset" : "No presets yet", ""));
  for (const preset of result.presets) ui["preset-select"].append(new Option(preset.name, preset.name));
  if (result.presets.some(preset => preset.name === selectedName)) ui["preset-select"].value = selectedName;
  updateAvailability(previousStatus?.status === "running");
}

async function presetAction(action) {
  if (presetBusy || submitting || !connected || previousStatus?.status === "running") return;
  showError(null);
  presetBusy = true;
  updateAvailability(false);
  try {
    await action();
  } catch (error) {
    showError(error.message);
    ui["preset-status"].textContent = "The preset operation could not finish. See the error above.";
  } finally {
    presetBusy = false;
    updateAvailability(previousStatus?.status === "running");
  }
}

ui["save-preset"].addEventListener("click", () => presetAction(async () => {
  const name = ui["preset-name"].value.trim();
  if (!name) throw new Error("Enter a name for this preset.");
  const config = readConfig(true);
  ui["preset-status"].textContent = "Saving preset…";
  const saved = await request("/api/presets", {
    method: "POST",
    headers: { "Content-Type": "application/json", "X-Universe-Request": "1" },
    body: JSON.stringify({ name, config })
  });
  await refreshPresets(saved.name);
  ui["preset-name"].value = saved.name;
  ui["preset-status"].textContent = `Saved "${saved.name}" in presets/.`;
}));

ui["load-preset"].addEventListener("click", () => presetAction(async () => {
  const name = ui["preset-select"].value;
  if (!name) throw new Error("Choose a preset to load.");
  ui["preset-status"].textContent = "Loading preset…";
  const loaded = await request(`/api/presets/${encodeURIComponent(name)}`);
  renderForm(loaded.config);
  ui["preset-name"].value = loaded.name;
  ui["preset-status"].textContent = `Loaded "${loaded.name}". Settings are ready to edit or generate.`;
}));

ui["preset-select"].addEventListener("change", () => updateAvailability(previousStatus?.status === "running"));

async function pollStatus() {
  try {
    const status = await request("/api/status");
    connected = true;
    const changed = !previousStatus || previousStatus.status !== status.status || previousStatus.run_id !== status.run_id;
    ui.status.textContent = { idle: "Ready to generate", running: "Generating universe…", complete: "Generation complete", failed: "Generation failed" }[status.status] || status.status;
    ui.status.dataset.state = status.status;
    ui["status-detail"].textContent = status.status === "running"
      ? "Rendering sprites and maps locally. You can browse earlier iterations while this runs."
      : status.status === "failed" ? (status.error || "Check the generation log for details.")
        : status.status === "complete" ? "Your images and exact inputs are saved in a new iteration."
          : "Each run regenerates the sprite catalogue and preserves its inputs and outputs.";
    ui["run-time"].textContent = status.run_id || "";
    const atBottom = ui.log.scrollTop + ui.log.clientHeight >= ui.log.scrollHeight - 24;
    ui.log.textContent = status.log || "No generation started in this server session.";
    if (atBottom) ui.log.scrollTop = ui.log.scrollHeight;
    if (status.status === "failed") ui["log-details"].open = true;
    if (changed) {
      await refreshRuns(status.status === "complete" && previousStatus?.status === "running" ? status.run_id : null);
    }
    previousStatus = status;
    updateAvailability(status.status === "running");
  } catch (error) {
    connected = false;
    ui.status.textContent = "Local server unavailable";
    ui.status.dataset.state = "failed";
    ui["status-detail"].textContent = "Keep the server terminal open. Reconnecting automatically…";
    updateAvailability(false);
  } finally {
    window.setTimeout(pollStatus, 1000);
  }
}

ui["config-form"].addEventListener("invalid", event => {
  const group = event.target.closest("details");
  if (group) group.open = true;
}, true);

ui["config-form"].addEventListener("submit", async event => {
  event.preventDefault();
  if (submitting || presetBusy || previousStatus?.status === "running") return;
  showError(null);
  try {
    const config = readConfig(true);
    submitting = true;
    updateAvailability(true);
    await request("/api/generate", {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-Universe-Request": "1" },
      body: JSON.stringify({ config })
    });
    previousStatus = { status: "running", run_id: null };
    ui.status.textContent = "Generating universe…";
    ui.status.dataset.state = "running";
    ui["log-details"].open = true;
  } catch (error) {
    showError(error.message);
  } finally {
    submitting = false;
    updateAvailability(previousStatus?.status === "running");
  }
});

ui.reset.addEventListener("click", () => {
  renderForm();
  showError(null);
  ui["preset-name"].value = "";
  ui["preset-select"].value = "";
  ui["preset-status"].textContent = "Restored config.json defaults.";
  updateAvailability(previousStatus?.status === "running");
});
ui["run-select"].addEventListener("change", renderRun);
ui["preview-image"].addEventListener("error", () => showError("The selected image could not be loaded. Check that its iteration files are still available."));

async function initialize() {
  if (location.protocol === "file:") {
    ui["launch-help"].hidden = false;
    ui.workspace.hidden = true;
    return;
  }
  try {
    defaults = await request("/api/config");
    renderForm();
  } catch (error) {
    showError(`Could not load config.json: ${error.message} Fix the configuration or server, then reload this page.`);
  }
  if (defaults) {
    try {
      await refreshPresets();
    } catch (error) {
      showError(`Could not list presets: ${error.message}`);
    }
  }
  pollStatus();
}

initialize();
