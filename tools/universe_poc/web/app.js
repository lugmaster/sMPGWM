import { initBuilderHelp } from "./builder_help.js";
import { settingsForm, title } from "./settings.js";
const $ = (id) => document.getElementById(id);
let defaults,
  catalogue,
  draft,
  batch,
  activeJob,
  readSettings,
  presets = [],
  exports = [],
  revisionReady = false;
const selected = new Set();
let defaultsFingerprint = "";
let recipeOrientation = 0;
let recipeLight = [1.0, 0.5];
async function api(path, payload) {
  const response = await fetch(
    path,
    payload === undefined
      ? {}
      : {
          method: "POST",
          headers: {
            "Content-Type": "application/json",
            "X-Universe-Request": "1",
            "X-Universe-Defaults": defaultsFingerprint,
          },
          body: JSON.stringify(payload),
        },
  );
  if (path === "/api/config")
    defaultsFingerprint = response.headers.get("X-Universe-Defaults") || "";
  const data = await response.json();
  if (!response.ok) throw new Error(data.error || response.statusText);
  return data;
}
function report(error) {
  $("error").textContent = error.message || String(error);
  $("error").hidden = false;
}
function action(id, fn) {
  $(id).addEventListener("click", async () => {
    $("error").hidden = true;
    $(id).disabled = true;
    try {
      await fn();
    } catch (error) {
      report(error);
    } finally {
      $(id).disabled = false;
      availability();
    }
  });
}
function option(value, label) {
  const item = document.createElement("option");
  item.value = value;
  item.textContent = label;
  return item;
}
function imageUrl(scope, id, path) {
  return `/assets/${scope}/${id}/${path.split("/").map(encodeURIComponent).join("/")}`;
}
function stage(builder) {
  $("builder").hidden = !builder;
  $("generator").hidden = builder;
  $("builder-tab").setAttribute("aria-pressed", builder);
  $("generator-tab").setAttribute("aria-pressed", !builder);
}
function recipe() {
  return {
    role: $("role").value,
    type: $("type").value,
    seed: Number($("asset-seed").value),
    colors: [...$("palette").querySelectorAll("input[type=color]")].map(
      (input) =>
        input.value +
        Number(input.nextElementSibling.value).toString(16).padStart(2, "0"),
    ),
    dither: $("dither").checked,
    layers: Object.fromEntries(
      [...$("layer-options").querySelectorAll("input")].map((input) => [
        input.value,
        input.checked,
      ]),
    ),
    rotation_radians: recipeOrientation,
    light_origin: recipeLight,
    palette_name: $("palette-name").value,
  };
}
let batchRecipeKey = null;
function recipeKey() {
  return JSON.stringify(recipe());
}
function availability() {
  const stale = batch && batchRecipeKey !== recipeKey();
  $("accept").disabled =
    !batch || stale || selected.size === 0 || Boolean(activeJob);
  $("capture").disabled = Boolean(activeJob);
  $("cancel").disabled = !activeJob;
  $("recipe-status").textContent = stale
    ? "Controls changed. These frames belong to the previous recipe; regenerate before adding."
    : "Nine phases of one fixed recipe. Click a thumbnail to inspect it.";
  $("generate").disabled = !$("preset-select").value || !revisionReady;
  $("load").disabled = !$("preset-select").value || !$("revision-select").value;
}
function palettes() {
  const type = catalogue.types.find((item) => item.id === $("type").value);
  $("palette").replaceChildren();
  type.colors.forEach((color, i) => {
    const label = document.createElement("label");
    label.className = "field";
    const input = document.createElement("input");
    input.type = "color";
    input.value = color.slice(0, 7);
    input.title = `${type.slots?.[i] || `Palette slot ${i + 1}`}. Default: ${color}. RGB range #000000 to #ffffff.`;
    const alpha = document.createElement("input");
    alpha.type = "number";
    alpha.min = 0;
    alpha.max = 255;
    alpha.value = parseInt(color.slice(7) || "ff", 16);
    alpha.title = "Alpha: 0 transparent to 255 opaque. Default: " + alpha.value;
    alpha.setAttribute(
      "aria-label",
      `${type.slots?.[i] || `Color ${i + 1}`} alpha`,
    );
    label.append(
      document.createTextNode(type.slots?.[i] || `Color ${i + 1}`),
      input,
      alpha,
    );
    $("palette").append(label);
  });
  availability();
}
function layers(saved = {}) {
  const type = catalogue.types.find((item) => item.id === $("type").value);
  $("layer-options").replaceChildren();
  for (const layer of type.layers) {
    const label = document.createElement("label");
    label.className = "field checkbox-field";
    const input = document.createElement("input");
    input.type = "checkbox";
    input.value = layer.id;
    input.checked = saved[layer.id] ?? layer.default_enabled;
    input.title = `${layer.label}: show or hide this layer. Default: ${layer.default_enabled ? "on" : "off"}. Options: off or on. Saved with each accepted recipe. Changing layers requires regeneration. All layers off produces transparent frames.`;
    label.append(input, document.createTextNode(layer.label));
    $("layer-options").append(label);
  }
  availability();
}
function changeType() {
  recipeOrientation = 0;
  recipeLight = [1.0, 0.5];
  layers();
  palettes();
}
function types() {
  $("type").replaceChildren(
    ...catalogue.types
      .filter((item) => item.roles.includes($("role").value))
      .map((item) => option(item.id, item.name)),
  );
  changeType();
  sizeInfo();
}
function restoreRecipe(entry) {
  const saved = entry.recipe;
  $("role").value = entry.role;
  types();
  $("type").value = entry.type;
  changeType();
  layers(saved.layers);
  $("asset-seed").value = saved.seed;
  $("palette-name").value = saved.palette_name || "";
  $("dither").checked = saved.dither;
  recipeOrientation = saved.rotation_radians;
  recipeLight = saved.light_origin;
  const colors = $("palette").querySelectorAll("input[type=color]");
  saved.colors.forEach((color, index) => {
    colors[index].value = color.slice(0, 7);
    colors[index].nextElementSibling.value = parseInt(
      color.slice(7) || "ff",
      16,
    );
  });
  availability();
  $("layers").scrollIntoView({ block: "center" });
}
function sizeInfo() {
  const role = $("role").value,
    key = { suns: "sun", planets: "planet", moons: "moon" }[role];
  $("size-info").textContent = catalogue.sizes
    .map((size) => {
      const diameter =
        draft.settings.size_sets[size.id][`${key}_diameter_world`];
      return `${title(size.id)}: ${diameter} world units / ${Math.round((4096 * diameter) / Math.max(...Object.values(draft.settings.size_sets).map((item) => item.sun_diameter_world)))} px`;
    })
    .join(" / ");
}
function inspect(url) {
  $("inspection-image").src = url;
  $("inspection").showModal();
}
function drawFrames() {
  $("frames").replaceChildren();
  selected.clear();
  for (const frame of batch.frames) {
    const card = document.createElement("div");
    card.className = "frame-card";
    const button = document.createElement("button"),
      img = document.createElement("img");
    img.src = imageUrl("draft", draft.id, frame.thumbnail);
    img.alt = `Inspect frame ${frame.frame_number}`;
    button.append(img);
    button.onclick = () => inspect(imageUrl("draft", draft.id, frame.source));
    const label = document.createElement("label"),
      input = document.createElement("input");
    input.type = "checkbox";
    input.dataset.frame = frame.frame_number;
    input.onchange = () => {
      input.checked
        ? selected.add(frame.frame_number)
        : selected.delete(frame.frame_number);
      availability();
    };
    label.append(
      input,
      document.createTextNode(
        `Frame ${frame.frame_number} / phase ${frame.frame_number - 1}/9`,
      ),
    );
    card.append(button, label);
    $("frames").append(card);
  }
  availability();
}
async function showDraft(value) {
  draft = value;
  readSettings = settingsForm($("config-fields"), draft.settings, defaults);
  sizeInfo();
  await drawCollection();
}
async function drawCollection() {
  $("collection").replaceChildren();
  const counts = {};
  for (const entry of draft.entries) {
    const size = entry.size || entry.size_category || entry.size_set;
    const pool = `${entry.role}/${size}`;
    counts[pool] = (counts[pool] || 0) + 1;
    if (
      ($("filter-role").value && entry.role !== $("filter-role").value) ||
      ($("filter-size").value && size !== $("filter-size").value) ||
      ($("filter-type").value && entry.type !== $("filter-type").value)
    )
      continue;
    const card = document.createElement("div");
    card.className = "frame-card";
    const img = document.createElement("img");
    img.loading = "lazy";
    img.src = imageUrl("draft", draft.id, "accepted/" + entry.thumbnail);
    img.alt = entry.display_name || entry.asset_id;
    const name = document.createElement("p");
    name.textContent = `${entry.display_name || entry.asset_id} / ${pool}`;
    const remove = document.createElement("button");
    remove.textContent = "Remove";
    remove.onclick = async () => {
      try {
        await showDraft(
          await api("/api/remove", {
            draft_id: draft.id,
            asset_id: entry.asset_id,
          }),
        );
      } catch (error) {
        report(error);
      }
    };
    const editRecipe = document.createElement("button");
    editRecipe.textContent = "Use recipe";
    editRecipe.title =
      "Restore this accepted asset's recipe controls, including saved layers. Generate new candidates to make changes; this entry remains unchanged.";
    editRecipe.onclick = () => {
      try {
        restoreRecipe(entry);
      } catch (error) {
        report(error);
      }
    };
    card.append(img, name, remove, editRecipe);
    $("collection").append(card);
  }
  $("counts").textContent =
    `${draft.entries.length} accepted entries. ${Object.entries(counts)
      .map(([key, count]) => `${key}: ${count}`)
      .join(" / ")}`;
  const result = await api(`/api/drafts/${draft.id}/preflight`);
  $("readiness").textContent = result.ready
    ? "Ready: every required role and size pool is covered."
    : `Not ready. Missing: ${JSON.stringify(result.missing)}. Stale derivatives: ${JSON.stringify(result.stale)}.`;
}
async function refreshPresets() {
  presets = (await api("/api/presets")).presets;
  const previous = $("preset-select").value;
  $("preset-select").replaceChildren(
    option("", "Select a saved preset"),
    ...presets.map((item) => option(item.id || item.preset_id, item.name)),
  );
  if (presets.some((item) => (item.id || item.preset_id) === previous))
    $("preset-select").value = previous;
  refreshRevisions();
}
function refreshRevisions() {
  const item = presets.find(
    (item) => (item.id || item.preset_id) === $("preset-select").value,
  );
  $("revision-select").replaceChildren(
    ...(item?.revisions || []).map((rev) =>
      option(
        typeof rev === "string" ? rev : rev.id,
        typeof rev === "string" ? rev.slice(0, 16) : rev.id.slice(0, 16),
      ),
    ),
  );
  if (item) $("revision-select").value = item.current_revision;
  revisionReady = false;
  $("saved-settings").textContent = "Loading saved settings...";
  availability();
  loadRevision().catch(report);
}
async function loadRevision() {
  const preset = $("preset-select").value,
    revision = $("revision-select").value;
  revisionReady = false;
  availability();
  if (!preset || !revision) {
    $("saved-settings").textContent = "Select a saved revision.";
    return;
  }
  const result = await api(`/api/presets/${preset}/revisions/${revision}`);
  if (
    preset !== $("preset-select").value ||
    revision !== $("revision-select").value
  )
    return;
  $("saved-settings").textContent = JSON.stringify(result.settings, null, 2);
  revisionReady = result.readiness.ready;
  $("generation-status").textContent = revisionReady
    ? "Ready to generate."
    : `Missing pools: ${JSON.stringify(result.readiness.missing)}. Stale: ${JSON.stringify(result.readiness.stale)}`;
  availability();
}
async function refreshExports() {
  const previous = $("export-select").value;
  exports = (await api("/api/exports")).exports;
  $("export-select").replaceChildren(
    ...exports.map((item) => option(item.id, item.id)),
  );
  if (exports.some((item) => item.id === previous))
    $("export-select").value = previous;
  drawExport();
}
function drawExport() {
  $("export-gallery").replaceChildren();
  const item = exports.find((item) => item.id === $("export-select").value);
  if (!item) return;
  const paths = item.images.filter((path) => !path.endsWith("/map.png"));
  paths.sort((a, b) =>
    a === "overview.png" ? -1 : b === "overview.png" ? 1 : a.localeCompare(b),
  );
  for (const path of paths) {
    const link = document.createElement("a"),
      img = document.createElement("img");
    link.href = `/exports/${item.id}/${path}`;
    link.target = "_blank";
    link.rel = "noopener";
    img.src = link.href;
    img.loading = "lazy";
    img.alt = path;
    link.append(document.createTextNode(path), img);
    $("export-gallery").append(link);
    if (path.endsWith("/screen.png")) {
      const full = document.createElement("a");
      full.href = `/exports/${item.id}/${path.replace("screen.png", "map.png")}`;
      full.target = "_blank";
      full.rel = "noopener";
      full.textContent = "Open full-resolution map";
      $("export-gallery").append(full);
    }
  }
}
async function poll() {
  try {
    if (activeJob) {
      const job = await api(`/api/jobs/${activeJob}`);
      $("capture-status").textContent =
        `${job.status}: ${job.completed || 0}/9 frames${job.error ? ` / ${job.error}` : ""}`;
      if (!["queued", "running"].includes(job.status)) {
        activeJob = null;
        if (job.status === "complete") {
          batch = await api(`/api/drafts/${draft.id}/batches/${job.batch_id}`);
          drawFrames();
        }
        availability();
      }
    }
    const status = await api("/api/status");
    $("generation-status").textContent =
      status.status + (status.error ? `: ${status.error}` : "");
    $("log").textContent = status.log;
    if (status.status === "complete" && poll.lastStatus !== "complete")
      await refreshExports();
    poll.lastStatus = status.status;
  } catch (error) {
    report(error);
  } finally {
    setTimeout(poll, 1500);
  }
}
action("builder-tab", () => stage(true));
action("generator-tab", async () => {
  stage(false);
  await refreshPresets();
  await refreshExports();
});
action("new-seed", () => {
  $("asset-seed").value =
    crypto.getRandomValues(new Uint32Array(1))[0] & 0x7fffffff;
  availability();
});
action("reset-colors", palettes);
action("close-inspection", () => $("inspection").close());
action("select-all", () => {
  for (const input of $("frames").querySelectorAll("input")) {
    input.checked = true;
    selected.add(Number(input.dataset.frame));
  }
});
action("clear-selection", () => {
  selected.clear();
  for (const input of $("frames").querySelectorAll("input"))
    input.checked = false;
});
action("capture", async () => {
  batch = null;
  $("frames").replaceChildren();
  selected.clear();
  batchRecipeKey = recipeKey();
  const job = await api("/api/candidates", {
    draft_id: draft.id,
    recipe: recipe(),
  });
  activeJob = job.id;
});
action("cancel", () => api("/api/cancel", { job_id: activeJob }));
action("accept", async () => {
  const sizes = [...$("sizes").querySelectorAll("input:checked")].map(
    (item) => item.value,
  );
  await showDraft(
    await api("/api/accept", {
      draft_id: draft.id,
      batch_id: batch.id,
      frames: [...selected],
      sizes,
      recipe: recipe(),
    }),
  );
});
action("apply-settings", async () =>
  showDraft(
    await api("/api/settings", {
      draft_id: draft.id,
      settings: readSettings(),
    }),
  ),
);
action("rebuild", async () =>
  showDraft(await api("/api/rebuild", { draft_id: draft.id })),
);
async function save(saveAs) {
  await api("/api/settings", { draft_id: draft.id, settings: readSettings() });
  const result = await api("/api/save", {
    draft_id: draft.id,
    name: $("preset-name").value,
    save_as: saveAs,
  });
  $("save-status").textContent =
    `Saved ${result.preset_id}, revision ${result.revision.slice(0, 16)}`;
  await refreshPresets();
  $("preset-select").value = result.preset_id;
  refreshRevisions();
  await showDraft(await api(`/api/drafts/${draft.id}`));
}
action("save", () => save(false));
action("save-as", () => save(true));
action("new-draft", async () => {
  if (activeJob) throw new Error("Finish or cancel the capture first.");
  batch = null;
  $("frames").replaceChildren();
  await showDraft(await api("/api/drafts", {}));
});
action("refresh-presets", refreshPresets);
action("load", async () => {
  if (activeJob) throw new Error("Finish or cancel the capture first.");
  if (!$("preset-select").value || !$("revision-select").value)
    throw new Error("Select a saved preset revision first.");
  batch = null;
  $("frames").replaceChildren();
  const value = await api("/api/drafts", {
    preset_id: $("preset-select").value,
    revision: $("revision-select").value,
  });
  await showDraft(value);
  $("saved-settings").textContent = JSON.stringify(value.settings, null, 2);
  stage(true);
});
action("generate", () =>
  api("/api/generate", {
    preset_id: $("preset-select").value,
    revision: $("revision-select").value,
    seed: Number($("universe-seed").value),
  }),
);
$("revision-select").onchange = () => loadRevision().catch(report);
$("role").onchange = types;
$("type").onchange = changeType;
$("preset-select").onchange = refreshRevisions;
$("export-select").onchange = drawExport;
for (const id of [
  "asset-seed",
  "palette",
  "palette-name",
  "dither",
  "layer-options",
])
  $(id).addEventListener("input", availability);
for (const id of ["filter-role", "filter-size", "filter-type"])
  $(id).onchange = () => drawCollection().catch(report);
async function start() {
  if (location.protocol === "file:")
    throw new Error(
      "Start tools/universe_poc/start_web.cmd and open the localhost address it prints.",
    );
  [defaults, catalogue] = await Promise.all([
    api("/api/config"),
    api("/api/catalogue"),
  ]);
  draft = await api("/api/drafts", {});
  for (const size of catalogue.sizes) {
    const label = document.createElement("label"),
      input = document.createElement("input");
    input.type = "checkbox";
    input.value = size.id;
    input.checked = true;
    label.append(input, document.createTextNode(title(size.id)));
    $("sizes").append(label);
    $("filter-size").append(option(size.id, title(size.id)));
  }
  $("filter-type").append(
    ...catalogue.types.map((item) => option(item.id, item.name)),
  );
  types();
  await showDraft(draft);
  initBuilderHelp(defaults, catalogue);
  await refreshPresets();
  await refreshExports();
  poll();
}
start().catch(report);
