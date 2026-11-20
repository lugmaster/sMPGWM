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
  moon_variants: "Moon variants", timeout_seconds: "Render timeout (seconds)",
  max_texture_px: "Largest sun texture (pixels)", dither: "Dither"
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

const helpPopover = document.createElement("div");
helpPopover.id = "setting-help";
helpPopover.className = "setting-help";
helpPopover.setAttribute("role", "tooltip");
helpPopover.hidden = true;
document.body.append(helpPopover);
let helpTarget = null;
let helpInput = null;
let helpHideTimer = null;

function hideSettingHelp() {
  clearTimeout(helpHideTimer);
  helpTarget?.removeAttribute("aria-describedby");
  helpInput?.removeAttribute("aria-describedby");
  helpTarget = null;
  helpInput = null;
  helpPopover.hidden = true;
}

function scheduleHelpHide() {
  clearTimeout(helpHideTimer);
  helpHideTimer = setTimeout(() => {
    if (helpPopover.matches(":hover") || helpTarget?.matches(":hover") ||
        document.activeElement === helpTarget || document.activeElement === helpInput) return;
    hideSettingHelp();
  }, 150);
}

function showSettingHelp(target, input, path, labelText) {
  hideSettingHelp();
  const help = getSettingHelp(path, defaults, readConfig(false));
  const heading = document.createElement("strong");
  heading.className = "setting-help-title";
  heading.textContent = typeof path.at(-1) === "number" && path[0] !== "color_schemas"
    ? `${title(path.at(-2))}: ${labelText}` : labelText;
  const description = document.createElement("p");
  description.textContent = help.description;
  const values = document.createElement("dl");
  for (const [name, value] of [["Default", help.defaultValue], ["Minimum", help.min], ["Maximum", help.max]]) {
    const term = document.createElement("dt");
    term.textContent = name;
    const detail = document.createElement("dd");
    detail.textContent = value;
    values.append(term, detail);
  }
  helpPopover.replaceChildren(heading, description, values);
  if (help.note) {
    const note = document.createElement("p");
    note.className = "setting-help-note";
    note.textContent = help.note;
    helpPopover.append(note);
  }
  helpTarget = target;
  helpInput = input;
  target.setAttribute("aria-describedby", helpPopover.id);
  input?.setAttribute("aria-describedby", helpPopover.id);
  helpPopover.hidden = false;
  positionSettingHelp();
}

function positionSettingHelp() {
  if (!helpTarget || helpPopover.hidden) return;
  const anchor = helpTarget.getBoundingClientRect();
  if (!anchor.height || anchor.bottom < 0 || anchor.top > window.innerHeight) {
    hideSettingHelp();
    return;
  }
  const box = helpPopover.getBoundingClientRect();
  const beside = helpTarget.closest(".editor").getBoundingClientRect().right + 12;
  const fitsBeside = beside + box.width <= window.innerWidth - 12;
  const left = fitsBeside ? beside : Math.max(12, Math.min(anchor.left, window.innerWidth - box.width - 12));
  let top = fitsBeside ? anchor.top : anchor.bottom + 8;
  if (!fitsBeside && top + box.height > window.innerHeight - 12) top = anchor.top - box.height - 8;
  top = Math.max(12, Math.min(top, window.innerHeight - box.height - 12));
  helpPopover.style.left = `${left}px`;
  helpPopover.style.top = `${top}px`;
}

function attachSettingHelp(label, input, path, labelText) {
  label.classList.add("help-label");
  if (!input) label.tabIndex = 0;
  label.addEventListener("mouseenter", () => showSettingHelp(label, input, path, labelText));
  label.addEventListener("mouseleave", scheduleHelpHide);
  const focusTarget = input || label;
  focusTarget.addEventListener("focus", () => showSettingHelp(label, input, path, labelText));
  focusTarget.addEventListener("blur", scheduleHelpHide);
}

helpPopover.addEventListener("mouseenter", () => clearTimeout(helpHideTimer));
helpPopover.addEventListener("mouseleave", scheduleHelpHide);
document.addEventListener("keydown", event => {
  if (event.key === "Escape") hideSettingHelp();
});
window.addEventListener("resize", positionSettingHelp);
document.addEventListener("scroll", event => {
  if (!helpPopover.contains(event.target)) positionSettingHelp();
}, true);

function getSettingHelp(path, defaults, current) {
  const atPath = (object, parts) => parts.reduce((value, key) => value?.[key], object);
  const format = value => {
    if (Array.isArray(value)) return value.map(format).join(" to ");
    if (typeof value === "boolean") return value ? "On" : "Off";
    if (typeof value === "number") return value.toLocaleString("en-US", { maximumFractionDigits: 12 });
    return value === undefined ? "Not configured" : String(value);
  };
  const endpoint = typeof path.at(-1) === "number" && path[0] !== "color_schemas";
  const key = path.at(endpoint ? -2 : -1);
  const value = atPath(defaults, path);
  const state = current || defaults;
  const settings = path[0] === "size_sets" ? state.size_sets?.[path[1]] : null;
  const band = path.includes("placement_bands");
  const noSpaceCap = "No fixed cap; limited by available space and browser precision";
  const help = { description: "", defaultValue: format(value), min: "0", max: noSpaceCap, note: "" };

  if (path[0] === "color_schemas") {
    return {
      description: "One color slot in this body's palette. Changes affect every sprite using this schema, including both planets and moons of this type.",
      defaultValue: format(value), min: "#000000", max: "#FFFFFF",
      note: "Any six-digit RGB hex color. Schema 1 starts with the original colors; schemas 2 and 3 are alternatives. Editing a color does not change the surface pattern. Save a preset to keep your edits."
    };
  }

  switch (key) {
    case "seed":
      help.description = "Starting number for randomness: system positions, body counts within their ranges, type and palette selections, and sprite patterns. A larger number does not make a larger universe.";
      help.max = "9,007,199,254,740,991 in the browser";
      help.note = "Use the same seed and settings to reproduce a layout. Keep it fixed when comparing setting changes. The CLI also supports seeds up to 9,223,372,036,854,775,807.";
      break;
    case "layout_count":
      help.description = "Number of alternative universe maps produced by one Generate action. All layouts share a sprite catalogue; each has its own arrangement.";
      help.min = "1";
      help.max = "20";
      help.note = "Higher values take more map-rendering time and disk space. Increasing the count preserves the earlier layouts and adds alternatives.";
      break;
    case "width_world":
    case "height_world":
      help.description = `Total world ${key === "width_world" ? "width, east to west" : "height, north to south"}. Increasing the dimensions gives systems more room without enlarging the bodies themselves.`;
      help.min = "1 world unit";
      help.max = "1,000,000 world units";
      help.note = "Width and height must keep a 16:9 ratio and divide evenly by the export scale divisor. The detailed export can contain at most 300 million pixels. Placement bands may also need widening to use a larger map.";
      break;
    case "minimum_system_gap_world":
      help.description = "Minimum empty space between the outer envelopes of two solar systems, including their planet and moon orbits. Increasing it spreads systems apart; decreasing it lets them pack closer.";
      help.min = "0 world units";
      help.note = "Zero allows envelopes to touch, but never overlap. This does not change spacing inside a system. An oversized gap can make the layout impossible.";
      break;
    case "placement_attempts":
      help.description = "Candidate positions tried for each system before abandoning that arrangement. More attempts can find a fit in crowded layouts; fewer attempts fail sooner.";
      help.min = "1";
      help.max = "1,000,000";
      help.note = "The generator can restart the complete arrangement up to 128 times. More attempts cost time; they do not relax any spacing or boundary rules.";
      break;
    case "edge_margin_world": {
      const width = state?.universe?.width_world;
      const divisor = state?.preview?.scale_divisor;
      const minimum = Math.ceil(Math.max(140 * divisor, 76 * width / 1920));
      help.description = "Empty border between each map edge and the outer edge of any system envelope. Increasing it leaves a wider border and less room for systems; decreasing it allows systems closer to the edges.";
      help.min = Number.isFinite(minimum) ? `${format(minimum)} world units with current settings` : "Depends on world width and export scale";
      help.note = "The minimum reserves space for the map title and footer: max(140 × export divisor, 76 × world width / 1920), rounded up. The full system envelope still has to fit inside the remaining area.";
      break;
    }
    case "horizontal_stretch":
      help.description = "Stretches system-center placement bands east to west. At 1 the bands are circular; at 2 their horizontal radius is twice their vertical radius.";
      help.min = "Greater than 0; decimals allowed";
      help.max = "No fixed cap; must be finite and allow systems to fit";
      help.note = "Sprites and internal orbits stay circular. Large values send more candidate positions beyond the map edges and may make placement harder.";
      break;
    case "scale_divisor":
      help.description = "World units represented by one pixel in the detailed map export. A larger divisor makes a smaller, faster export; a smaller divisor produces a larger, more detailed image.";
      help.min = "1";
      help.max = "1,000";
      help.note = "Export width = world width / divisor, likewise for height. Both world dimensions must divide evenly, and the export is limited to 300 million pixels. This does not change sprite texture resolution or world geometry.";
      break;
    case "chunk_size_world":
      help.description = "Spacing of the visual chunk-grid lines in world units. Smaller values make a denser grid; larger values make wider cells.";
      help.min = "1 world unit";
      help.max = "1,000,000 world units";
      help.note = "Only affects the drawn grid. It does not divide the generated world into gameplay chunks or change placement. Visible when Draw chunk grid is on.";
      break;
    case "draw_grid":
      help.description = "Draws the chunk grid over the map artwork so you can judge scale and spacing.";
      help.min = "Off";
      help.max = "On";
      help.note = "The grid is only a visual overlay. Chunk size sets its spacing.";
      break;
    case "draw_orbits":
      help.description = "Draws the circular orbital lanes of planets around their suns and moons around their planets.";
      help.min = "Off";
      help.max = "On";
      help.note = "Hiding the lines does not change orbital spacing, collision checks, or body positions.";
      break;
    case "draw_system_bounds":
      help.description = "Draws each system's full envelope: the outer extent reserved for all its orbits plus system padding. Useful for judging the empty gaps between systems.";
      help.min = "Off";
      help.max = "On";
      help.note = "These are diagnostic outlines. They do not enlarge systems or alter their placement.";
      break;
    case "count":
      help.description = band
        ? "Number of this size's systems placed in this named band. Moving counts between bands changes the distribution without changing the total system count."
        : "Number of solar systems of this size in each generated layout. Increasing it adds complete systems with their suns, planets, and moons.";
      help.min = band ? "0" : "1";
      help.max = band ? noSpaceCap : "1,000,000; practical limit depends on map space";
      help.note = band || settings?.placement_bands
        ? "All named band counts for this size must add up to its System count. More systems may require wider bands, smaller gaps, or a larger map."
        : "More systems may require wider placement bands, smaller gaps, or a larger map. The ultra-large class defaults to one central system.";
      break;
    case "center_radius_world":
      help.description = "Minimum and maximum distance of system centers from the world center, measured before horizontal stretch. Increasing the range moves systems outward; small values keep them near the center.";
      help.min = "0 world units";
      help.note = "Minimum must be no greater than maximum. The measured radius is sqrt((x / horizontal stretch)² + y²). Whole system envelopes must still fit inside the map and clear other systems.";
      if (!band && settings?.placement_bands) {
        help.note = "Currently unused for placement: this size has named placement bands below, and their ranges take priority. Minimum must still be no greater than maximum.";
      }
      break;
    case "system_radius_world":
      help.description = "Maximum allowed outer radius of one system in this size class. The actual envelope is calculated from its generated planet and moon orbits, then padded.";
      help.min = "1 world unit";
      help.max = "1,000,000 world units";
      help.note = "Increasing this limit permits larger envelopes; it does not automatically spread the planets out. A limit below the required orbital extent causes generation to fail. The whole envelope must also fit the map.";
      break;
    case "sun_diameter_world":
    case "planet_diameter_world":
    case "moon_diameter_world": {
      const body = key.split("_")[0];
      help.description = `Full ${body} sprite diameter in world units for this size class, including any rings or flares. Increasing it makes the body larger and increases the space its system needs.`;
      help.min = "1 world unit";
      help.max = "1,000,000 world units";
      help.note = "Moon diameter must be smaller than planet diameter, and planet diameter smaller than sun diameter. The sun must fit inside the maximum system radius. Texture sizes scale against the largest sun; every resulting texture must be 8–4096 pixels across.";
      break;
    }
    case "planet_count":
    case "moon_count":
      help.description = key === "planet_count"
        ? "Inclusive range for the randomly selected number of planets in each system of this size. Higher counts need more orbital space."
        : "Inclusive range for the randomly selected number of moons around each planet in this size class. More moons enlarge each planet's reserved orbital envelope.";
      help.min = "0";
      help.note = "Minimum must be no greater than maximum. Equal endpoints give a fixed count; [0, 0] removes these bodies. The resulting orbits must fit the maximum system radius.";
      break;
    case "orbit_gap_world":
      help.description = "Minimum clearance between neighboring planetary orbital lanes. Each lane includes the planet's complete moon-orbit envelope.";
      help.min = "0 world units";
      help.note = "Increasing it spreads planets farther apart and enlarges the system. It also separates the innermost planet envelope from the sun. Extra orbital spacing adds random distance on top.";
      break;
    case "moon_orbit_gap_world":
      help.description = "Minimum clearance between a planet and its first moon's orbit, and between neighboring moon orbital lanes.";
      help.min = "0 world units";
      help.note = "Increasing it moves moons farther apart and enlarges their planet's reserved envelope. It has no visible effect on planets with no moons.";
      break;
    case "orbit_jitter_world":
      help.description = "Maximum extra random distance added to each planetary orbital gap, chosen from zero through this value.";
      help.min = "0 world units";
      help.note = "Zero removes this source of spacing variation. Higher values make orbital spacing less uniform and may require a larger maximum system radius.";
      break;
    case "system_padding_world":
      help.description = "Additional empty space reserved beyond the outermost orbital extent of a system.";
      help.min = "0 world units";
      help.note = "Increasing it enlarges the system envelope used for inter-system spacing and edge checks. It does not move the system's bodies or their orbits.";
      break;
    case "variants_per_preset":
      help.description = "Surface patterns generated for each planet type in each size class. Every pattern is available in all three color schemas.";
      help.min = "1";
      help.max = "999";
      help.note = "Combinations per planet type = patterns × 3 schemas. More patterns increase sprite-rendering time and disk usage. This does not increase the number of planets placed in a layout.";
      break;
    case "sun_variants":
      help.description = "This setting currently does not change generated suns. Star and Gas Giant 1 each use a fixed three surface patterns and three color schemas: nine combinations per type and size.";
      help.min = "1 (stored setting)";
      help.max = "999 (stored setting)";
      help.note = "Effective pattern count is fixed at 3 regardless of the value entered here. Leave this at its default.";
      break;
    case "moon_variants":
      help.description = "Surface patterns generated for each moon type in each size class. Each pattern is available in three color schemas.";
      help.min = "1";
      help.max = "999";
      help.note = "Asteroid is the exception: it always uses three patterns, giving nine combinations. Higher values add variety for the other moon types, with more rendering time and disk usage; they do not add moons to a system.";
      break;
    case "timeout_seconds":
      help.description = "Maximum time allowed for the Godot sprite-rendering process, in seconds. Increase it if a large catalogue needs more time to finish.";
      help.min = "1 second";
      help.max = "3,600 seconds (1 hour)";
      help.note = "This is a time budget, not a speed control. It does not limit the subsequent Python map-rendering stage.";
      break;
    case "dither":
      help.description = "Enables the supported PixelPlanets shaders' dithering pattern to soften transitions between palette colors. Off keeps the color bands cleaner.";
      help.min = "Off";
      help.max = "On";
      help.note = "Applies during the initial 4096-pixel render. Downsampling can soften the pattern, and shaders that do not implement dithering are unaffected.";
      break;
    case "max_texture_px":
      help.description = "Final texture width and height of the largest sun. Smaller bodies receive proportionally smaller textures based on their world diameters.";
      help.min = "1 pixel as a setting; effective minimum depends on the smallest body";
      help.max = "4,096 pixels";
      help.note = "Every sprite initially renders at 4096 × 4096, then shrinks if needed. All resulting textures must stay at least 8 pixels across, so low values may not work with small moons. Independent of the map export scale divisor.";
      break;
    default:
      help.description = "Value saved with the current generation settings and with presets.";
      help.max = "Depends on the setting";
  }

  if (endpoint) {
    help.description = `${path.at(-1) === 0 ? "Lower" : "Upper"} endpoint. ${help.description}`;
  }
  return help;
}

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
  } else if (typeof value === "string") {
    input.type = "color";
    input.value = value;
    wrapper.append(label, input);
  } else {
    input.type = "number";
    input.required = true;
    input.min = "0";
    input.step = path.at(-1) === "horizontal_stretch" ? "any" : "1";
    input.value = String(value);
    wrapper.append(label, input);
  }
  fields.push({ input, path, boolean: typeof value === "boolean" });
  attachSettingHelp(label, input, path, labelText);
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
      attachSettingHelp(legend, null, fieldPath, title(key));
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
  hideSettingHelp();
  configBase = structuredClone(config);
  fields = [];
  ui["config-fields"].replaceChildren();
  const groups = [
    ["Run settings", { seed: config.seed, layout_count: config.layout_count }, [], true],
    ["Universe & spacing", config.universe, ["universe"], true],
    ["Preview & overlays", config.preview, ["preview"], false],
    ["Ultra-large central system", config.size_sets.ultra_large, ["size_sets", "ultra_large"], false],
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
  for (const [type, schemas] of Object.entries(config.color_schemas)) {
    const details = document.createElement("details");
    details.className = "settings-group";
    const summary = document.createElement("summary");
    summary.textContent = `${title(type)} color schemas`;
    details.append(summary);
    schemas.forEach((colors, index) => {
      const heading = document.createElement("h3");
      heading.textContent = `Schema ${index + 1}${index === 0 ? " (default)" : ""}`;
      details.append(heading);
      const row = document.createElement("div");
      row.className = "group-fields";
      colors.forEach((color, slot) => row.append(scalarField(color, ["color_schemas", type, index, slot], `Color ${slot + 1}`)));
      details.append(row);
    });
    ui["config-fields"].append(details);
  }
  updateMetrics();
}

function readConfig(validate) {
  const config = structuredClone(configBase);
  for (const field of fields) {
    const value = field.boolean ? field.input.checked : (field.input.type === "color" ? field.input.value : field.input.valueAsNumber);
    if (validate && !field.boolean && field.input.type !== "color") {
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
