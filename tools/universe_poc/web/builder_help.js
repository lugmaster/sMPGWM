const readable = (value) => value.replaceAll("_", " ");

export function initBuilderHelp(defaults, catalogue) {
  const byId = (id) => document.getElementById(id);
  const text = {
    "builder-tab":
      "Author a draft collection, choose accepted frames and save a portable preset revision.",
    "generator-tab":
      "Choose a saved preset revision and generate deterministic quadrant layouts from its accepted images.",
    role: "Choose which collection receives accepted frames. Default: Sun. Options: Sun, Planet, Moon. Each role has its own allowed types and independent size pools.",
    "asset-seed":
      "Controls the surface of all nine frames independently of the universe seed. Default: 1. Minimum: 0. Maximum: 2147483647. Units: integer seed. Changing it requires a new capture before accepting frames.",
    "new-seed":
      "Choose a new random integer asset seed from 0 through 2147483647. Generate nine frames afterward to preview the new surface.",
    "palette-name":
      "Optional display label for this recipe's colors; it is not an asset identity. Default: empty, producing a stable label from the colors. Length: 0 to 40 characters. Use letters A-Z, a-z, digits, underscores or hyphens.",
    "reset-colors":
      "Restore the selected type's upstream palette defaults, including alpha. Existing accepted images are unchanged. Regenerate candidates before accepting the changed recipe.",
    dither:
      "Enable shader dithering for new candidate captures. Default: off. Options: off or on. Existing accepted images retain their saved setting.",
    layers:
      "Show or hide the selected type's PixelPlanets layers. Each checkbox starts from its upstream visibility default. Layer choices are saved with accepted recipes; changes require new candidates. Use recipe on a collection entry restores its saved choices. All layers off produces transparent frames.",
    sizes:
      "Choose the size pools receiving each accepted frame. Default: all four categories selected. Select 1 to 4 categories before adding frames. Texture dimensions scale from the largest sun at 4096 pixels; accepted originals are retained at 4096 by 4096. Changing only these selections reuses the current capture.",
    capture:
      "Capture exactly nine transparent 4096 by 4096 frames of one recipe at phases 0/9 through 8/9. No frame is automatically accepted. GPU batches run serially; progress appears below.",
    cancel:
      "Cancel the active or queued capture. A cancelled batch cannot be accepted and does not modify saved collections.",
    "select-all":
      "Select all nine available candidate frames. Selection alone does not add them to the collection.",
    "clear-selection":
      "Clear the current frame selection. Default after capture: no frames selected.",
    accept:
      "Add 1 to 9 selected frames to each selected size pool. Their original frame numbers and phases are retained. Adding an identical frame and size again does not increase its sampling weight. Changed recipe controls require regeneration first.",
    "filter-role":
      "Filter the draft collection by body role. Default: all roles. This changes only the visible entries, not saved membership or sampling weight.",
    "filter-size":
      "Filter the draft collection by size category. Default: all four sizes. Generation uses the exact requested role and size pool.",
    "filter-type":
      "Filter the draft collection by body type. Default: all types. The number of accepted entries determines appearance sampling opportunities.",
    rebuild:
      "Rebuild affected derivatives directly from retained 4096 originals after body dimensions change. No GPU capture is needed. Save a new revision afterward; previous revisions remain unchanged.",
    "apply-settings":
      "Apply the edited universe settings to this draft. Body diameter changes mark affected derivatives stale; rebuild them before saving. Saved revisions remain unchanged.",
    "preset-name":
      "Human-readable preset name. Default: My collection. Maximum: 120 characters before trimming; at least one non-whitespace character is required. The server assigns the filesystem ID separately.",
    save: "Save accepted files, recipes and settings as an immutable revision and update this preset's current revision. Candidate frames that were not accepted are excluded.",
    "save-as":
      "Create an independent preset containing the accepted files and current settings. The new preset remains usable when the original preset is moved or removed.",
    "new-draft":
      "Start an empty draft with application defaults. Finish or cancel the active capture first. Existing saved revisions remain available.",
    "preset-select":
      "Choose a saved preset. Default: no preset selected. Refresh the list after presets are copied, added or removed outside this page.",
    "revision-select":
      "Choose an immutable saved revision. Default: the selected preset's current revision. Generation pins this revision, so later draft edits cannot change the active export.",
    "refresh-presets":
      "Reload available presets and revisions from disk. Reselect a preset if it has been removed or replaced.",
    load: "Open the selected saved revision as an editable draft. Saving produces a revision without changing the original revision's assets.",
    "universe-seed": `Controls system contents, cluster arrangement and accepted appearance selection. Default: ${defaults.seed}. Minimum: 0. Maximum exactly representable in this browser: 9007199254740991. Units: integer seed. It never modifies accepted images. The Python backend supports integers below 2^63.`,
    generate:
      "Generate layouts from the selected saved revision and universe seed. Every enabled role and size needs an accepted image. This stage performs no GPU captures; identical completed exports can be verified and reused.",
    "export-select":
      "Browse completed exports. Each export records its exact preset revision, seed, generator version and image dependencies. Open an image to inspect the full export.",
    "close-inspection":
      "Close the enlarged source-frame inspection. This does not change frame selection.",
  };

  const tip = document.createElement("div");
  tip.id = "workshop-control-help";
  tip.setAttribute("role", "tooltip");
  tip.hidden = true;
  Object.assign(tip.style, {
    position: "fixed",
    left: "12px",
    bottom: "12px",
    maxWidth: "min(620px, calc(100vw - 24px))",
    padding: "12px 16px",
    background: "#101d2d",
    color: "#e3edf8",
    border: "1px solid #68839e",
    borderRadius: "6px",
    fontSize: "13px",
    lineHeight: "1.5",
    zIndex: "1000",
    pointerEvents: "none",
    boxShadow: "0 4px 20px #0008",
  });
  document.body.append(tip);

  function attach(element, message) {
    if (!element) return;
    element.title = message;
    element.dataset.workshopHelp = message;
  }

  function refresh() {
    for (const [id, message] of Object.entries(text)) attach(byId(id), message);
    const role = byId("role")?.value || "suns";
    const allowed = catalogue.types.filter((item) => item.roles.includes(role));
    attach(
      byId("type"),
      `Choose a type compatible with ${readable(role)}. Default for this role: ${allowed[0]?.name || "none"}. Allowed options: ${allowed.map((item) => item.name).join(", ")}. Palette slots and layer visibility reset to that type's upstream defaults when the type changes.`,
    );
    for (const input of document.querySelectorAll("#layer-options input")) {
      attach(input, input.title);
    }
    for (const input of document.querySelectorAll("#palette input")) {
      input.dataset.paletteHelpBase ||= input.title;
      attach(
        input,
        `${input.dataset.paletteHelpBase} Units: ${input.type === "color" ? "RGB color" : "integer alpha from 0 through 255"}. Changes apply to the next capture.`,
      );
    }
    for (const input of document.querySelectorAll("#sizes input")) {
      const size = defaults.size_sets[input.value];
      const key = { suns: "sun", planets: "planet", moons: "moon" }[role];
      const diameter = size?.[`${key}_diameter_world`];
      const largest = Math.max(
        ...Object.values(defaults.size_sets).map(
          (item) => item.sun_diameter_world,
        ),
      );
      attach(
        input,
        `Accept frames into the ${readable(input.value)} pool for this role. Default: selected. Options: off or on. Application-default diameter: ${diameter} world units; texture: ${Math.round((4096 * diameter) / largest)} pixels. Current draft sizes appear below the size controls. At least one category must be selected before adding frames.`,
      );
    }
  }

  function helpTarget(target) {
    return target instanceof Element
      ? target.closest("[data-workshop-help]")
      : null;
  }
  let active;
  function show(target) {
    const control = helpTarget(target);
    if (!control) return;
    if (active) active.removeAttribute("aria-describedby");
    active = control;
    control.setAttribute("aria-describedby", tip.id);
    tip.textContent = control.dataset.workshopHelp;
    tip.hidden = false;
  }
  function hide() {
    if (active) active.removeAttribute("aria-describedby");
    active = null;
    tip.hidden = true;
  }
  document.addEventListener("pointerover", (event) => show(event.target));
  document.addEventListener("pointerout", (event) => {
    if (helpTarget(event.target) !== helpTarget(event.relatedTarget)) hide();
  });
  document.addEventListener("focusin", (event) => show(event.target));
  document.addEventListener("focusout", hide);
  document.addEventListener("keydown", (event) => {
    if (event.key === "Escape") hide();
  });
  byId("role")?.addEventListener("change", refresh);
  byId("type")?.addEventListener("change", refresh);
  const observer = new MutationObserver(refresh);
  for (const id of ["palette", "sizes", "layer-options"])
    if (byId(id))
      observer.observe(byId(id), { childList: true, subtree: true });
  refresh();
}
