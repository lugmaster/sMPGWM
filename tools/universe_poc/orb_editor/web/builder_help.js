const HELP = {
  "orb-name": "Required semantic display name, 1 to 120 characters. Renaming does not reseed the orb or change its stable ID.",
  "collection-name": "Required collection display name, 1 to 120 characters. Default is reserved. Customize Default by choosing a new name and Save As. Incomplete collections may be saved for later editing.",
  "dither": "Enable shader dithering. Default: off. Changing this invalidates preview images.",
  "palette-name": "Required color preset display name, 1 to 120 characters. Identical palettes under different names share one content identity.",
  "palette-hue": "Shift every palette color by -180 to 180 degrees from the starting colors. Alpha is unchanged. Only resulting RGBA colors are saved; loading resets this slider.",
  "palette-saturation": "Add or subtract up to 100 percentage points of HSV saturation for every color, clamped to 0-100%. Manual RGB edits start a new adjustment baseline.",
  "palette-value": "Add or subtract up to 100 percentage points of HSV brightness for every color, clamped to 0-100%. Adjustments use the starting palette to avoid cumulative drift.",
  "reset-hsv": "Return all three sliders to zero and restore the RGB colors from before these adjustments. Alpha edits are kept. Loading colors or manually editing RGB starts a new baseline.",
  "save-color": "Select this exact color scheme, including hidden-layer slots and alpha, for the orb draft. Saving the orb also saves its current colors.",
  "capture": "Render one preview of the current body roles, type, layers and color scheme. World generation derives surface variation, orientation and lighting, then selects a fixed appearance from nine generated variants.",
  "type": "Changing type resets layers and colors to upstream defaults. Undo restores the previous draft. Body roles and identity are preserved.",
  "new-orb": "Create an isolated working draft. It is not a collection member until a valid saved revision is explicitly added.",
  "load-orb": "Choose an individual saved orb and revision. Selecting a row does not discard your draft; confirm Load to restore it.",
  "delete-orb": "Delete the selected preset and all library revisions after confirmation. Saved collections keep their pinned copies. The deleted library files are archived for recovery.",
  "save-orb": "Save this orb's name, body roles, PixelPlanets type, layers and current color scheme. A preview is optional. Collection pins and size selections do not change.",
  "copy-orb": "Save the current recipe as a separate orb preset under a new name and identity.",
  "add-member": "Add the orb and saved revision chosen above to this collection draft with all sizes selected. Replacing an existing pin preserves its collection size selections. Unsaved orb edits are excluded.",
  "collection-orb": "Choose a saved orb from the reusable library to add to this collection. This does not change the orb editor draft.",
  "collection-orb-revision": "Choose the exact saved revision to add. Current marks the library's latest saved revision.",
  "save-collection": "Publish reviewed member pins and their size selections in an immutable collection revision. The active orb draft is excluded. Generation requires coverage for the role/size combinations requested by its settings.",
  "copy-collection": "Create an independent collection copy under a new name while preserving semantic orb IDs. Default is read-only; use this action to customize it.",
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
