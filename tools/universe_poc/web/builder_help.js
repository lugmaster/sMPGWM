const HELP = {
  "builder-tab": "Author named orb presets and unique frame/color tuples. Save the collection independently of universe settings.",
  "settings-tab": "Save world geometry, populations, body diameters, orbits and export settings in an independent named universe preset.",
  "generator-tab": "Choose two saved revisions and a world seed. Unsaved editor changes do not affect generation.",
  "orb-name": "Required semantic display name, 1 to 120 characters. Renaming does not reseed the orb or change its stable ID.",
  "collection-name": "Required collection display name, 1 to 120 characters. Default is reserved. Customize Default by choosing a new name and Save As. Incomplete collections may be saved for later editing.",
  "universe-name": "Required universe settings name, 1 to 120 characters. Default is reserved. Customize Default by choosing a new name and Save As. This library contains no orb recipes.",
  "seed-salt": "Saved text used with the world seed and stable orb ID to derive its shared procedural surface. Changing it invalidates previews.",
  "rotation": "Base orientation in radians. Default: 0. Any finite value is accepted. Saved with this orb construction.",
  "light-x": "Horizontal lighting origin. Default: 1. Any finite coordinate is accepted. The map preserves the existing lighting correction.",
  "light-y": "Vertical lighting origin. Default: 0.5. Any finite coordinate is accepted.",
  "dither": "Enable shader dithering. Default: off. Changing this invalidates preview images.",
  "preview-seed": "Example world seed for these nine phases. Default: 1. Integer range: 0 through 9007199254740991. Saved tuples remain construction instructions for every world seed.",
  "world-seed": "Drives both surface construction and selection. Integer range: 0 through 9007199254740991. The same preset shares one resolved surface seed throughout all layouts in this run.",
  "palette-name": "Required color preset display name, 1 to 120 characters. Identical palettes under different names share one content identity.",
  "palette-hue": "Shift every palette color by -180 to 180 degrees from the starting colors. Alpha is unchanged. Only resulting RGBA colors are saved; loading resets this slider.",
  "palette-saturation": "Add or subtract up to 100 percentage points of HSV saturation for every color, clamped to 0-100%. Manual RGB edits start a new adjustment baseline.",
  "palette-value": "Add or subtract up to 100 percentage points of HSV brightness for every color, clamped to 0-100%. Adjustments use the starting palette to avoid cumulative drift.",
  "reset-hsv": "Return all three sliders to zero and restore the RGB colors from before these adjustments. Alpha edits are kept. Loading colors or manually editing RGB starts a new baseline.",
  "save-color": "Save the exact palette including hidden-layer slots and alpha. Editing colors creates a new immutable definition; existing tuples retain their references.",
  "capture": "Render nine phases, 0/9 through 8/9, at 4096 square pixels. These are samples for the preview seed. Rendering is serialized and can be cancelled.",
  "accept": "Add the selected frame/color pairs to this orb. Duplicate tuples are rejected. Changed construction or palette requires a fresh preview.",
  "type": "Changing type immediately resets layers and palette to upstream defaults and clears draft tuples. Undo restores the previous draft. Roles, sizes, identity and generic settings remain unchanged.",
  "new-orb": "Create an isolated working draft. It is not a collection member until a valid saved revision is explicitly added.",
  "load-orb": "Choose an individual saved orb and revision. Selecting a row does not discard your draft; confirm Load to restore it.",
  "save-orb": "Publish only this orb. Requires a name, roles, sizes, valid construction and at least one accepted frame/color tuple. Collection pins do not change.",
  "copy-orb": "Publish a separate orb under a new semantic identity. Its procedural surface may change; inherited samples are hidden.",
  "add-member": "Add the orb and saved revision chosen above to this collection draft. Unsaved orb edits are excluded. Replacing an existing pin requires an explicit decision.",
  "collection-orb": "Choose a saved orb from the reusable library to add to this collection. This does not change the orb editor draft.",
  "collection-orb-revision": "Choose the exact saved revision to add. Current marks the library's latest saved revision.",
  "save-collection": "Publish only reviewed member pins in an immutable collection revision. The active orb draft is excluded. All 12 role/size cells must be covered to generate, even if a universe setting disables some populations.",
  "copy-collection": "Create an independent collection copy under a new name while preserving semantic orb IDs. Default is read-only; use this action to customize it.",
  "copy-universe": "Create an independent universe preset under a new name. Default is read-only; use this action to customize it.",
  "save-universe": "Publish only universe settings. Changing diameters prepares new derivatives during generation without changing orb recipes.",
  "generate": "Pin both selected saved revisions. Use every matching preset before repeating across a system's sun and planets, with a separate pool for each planet's moons. Then choose that preset's least-used frame/color tuples across the whole run. Ties are resolved uniformly from the world seed.",
};

export function initBuilderHelp() {
  for (const [id, text] of Object.entries(HELP)) {
    const control = document.getElementById(id);
    if (control) control.title = text;
  }
  const tooltip = document.createElement("aside");
  tooltip.id = "workshop-control-help"; tooltip.className = "setting-help";
  tooltip.role = "tooltip"; tooltip.hidden = true; document.body.append(tooltip);
  let owner;
  function hide() {
    if (owner) owner.removeAttribute("aria-describedby");
    owner = null; tooltip.hidden = true;
  }
  function show(event) {
    const control = event.target.closest("input, select, button, summary");
    const text = control?.title || control?.closest("label")?.title;
    if (!text) { hide(); return; }
    if (owner !== control) hide();
    owner = control; tooltip.textContent = text; tooltip.hidden = false;
    control.setAttribute("aria-describedby", tooltip.id);
    const bounds = control.getBoundingClientRect();
    tooltip.style.left = `${Math.max(12, Math.min(bounds.left, innerWidth - tooltip.offsetWidth - 12))}px`;
    const below = bounds.bottom + 8;
    tooltip.style.top = `${Math.max(12, below + tooltip.offsetHeight < innerHeight - 12 ? below : bounds.top - tooltip.offsetHeight - 8)}px`;
  }
  document.addEventListener("focusin", show);
  document.addEventListener("pointerover", show);
  document.addEventListener("focusout", hide);
  document.addEventListener("pointerout", hide);
  document.addEventListener("keydown", (event) => { if (event.key === "Escape") hide(); });
  window.addEventListener("scroll", hide, true);
}
