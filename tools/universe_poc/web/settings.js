const explanations = {
  layout_count: [
    "Alternative layouts per export; adding layouts preserves earlier layout identities.",
    "1",
    "20",
  ],
  width_world: [
    "East-west world extent. Keep a 16:9 ratio with height and divisibility by export scale.",
    "1",
    "1,000,000",
  ],
  height_world: [
    "North-south world extent. Whole system envelopes and edge margins must fit.",
    "1",
    "1,000,000",
  ],
  minimum_system_gap_world: [
    "Empty clearance between envelopes inside a cluster.",
    "0",
    "Limited by world space",
  ],
  cluster_gap_world: [
    "Empty clearance between actual system envelopes in different clusters.",
    "Greater than internal gap",
    "Limited by world space",
  ],
  cluster_spread_world: [
    "Maximum member distance from its anchor. Larger spreads permit more extended clusters.",
    "Positive",
    "Limited by world space",
  ],
  local_neighbor_gap_world: [
    "Maximum envelope gap used to connect each member back to its anchor through neighbors.",
    "Internal gap + 4 (coordinate rounding)",
    "No parser cap; limited by available cluster space",
  ],
  cluster_shape_variation: [
    "Strength of directional preference when choosing compact cluster positions. Zero removes that preference.",
    "0",
    "1",
  ],
  placement_attempts: [
    "Candidate placements per member. More attempts cost time without weakening clearances.",
    "1",
    "1,000,000",
  ],
  arrangement_attempts: [
    "Bounded retries for the complete anchor arrangement; each cluster also receives four local retries.",
    "1",
    "No parser cap; larger values can take longer",
  ],
  edge_margin_world: [
    "Empty border outside system envelopes. Must also fit map title and footer.",
    "ceil(max(140 * map scale, 76 * world width / 1920))",
    "No parser cap; envelopes must still fit",
  ],
  count: [
    "Systems of this size. Ultra-large and large systems anchor clusters; their combined count must be between one and four.",
    "0 (at least one anchor overall)",
    "Limited by world space",
  ],
  system_radius_world: [
    "Maximum permitted system envelope radius; must contain the sun and all orbital lanes. Actual extent comes from generated orbits.",
    "1",
    "No parser cap; limited by map space",
  ],
  sun_diameter_world: [
    "Full sun footprint. Texture derivatives scale against the largest sun's 4096 pixels; every body derivative must remain 8-4096 pixels. Must be smaller than twice the system radius. Generation prepares derivatives for these diameters.",
    "1",
    "1,000,000",
  ],
  planet_diameter_world: [
    "Full planet footprint including rings. Smaller than the sun, larger than a moon.",
    "1",
    "1,000,000",
  ],
  moon_diameter_world: [
    "Full moon footprint. Generation prepares derivatives directly from the original images for these diameters.",
    "1",
    "1,000,000",
  ],
  planet_count: [
    "Inclusive planet count range per system. Lower endpoint cannot exceed upper; zero disables planets.",
    "0",
    "Limited by orbital space",
  ],
  moon_count: [
    "Inclusive moon count range per planet. Zero disables moons.",
    "0",
    "Limited by orbital space",
  ],
  orbit_gap_world: [
    "Clearance between planetary orbital envelopes including their moons.",
    "0",
    "Limited by system radius",
  ],
  moon_orbit_gap_world: [
    "Clearance between neighboring moon orbital lanes and their planet.",
    "0",
    "Limited by system radius",
  ],
  orbit_jitter_world: [
    "Maximum extra random planetary orbital spacing.",
    "0",
    "Limited by system radius",
  ],
  system_padding_world: [
    "Extra space outside the outermost orbital envelope.",
    "0",
    "Limited by system radius",
  ],
  scale_divisor: [
    "World units per map pixel. Dimensions must divide evenly; exports allow at most 300 million pixels.",
    "1",
    "1,000",
  ],
  chunk_size_world: [
    "Visual grid spacing, without affecting placement.",
    "1",
    "1,000,000",
  ],
  draw_grid: ["Show the visual chunk grid.", "Off", "On"],
  draw_orbits: ["Show orbital lanes; geometry remains the same.", "Off", "On"],
  draw_system_bounds: ["Show full system clearance envelopes.", "Off", "On"],
  draw_clusters: [
    "Show colored member envelope outlines, quadrant identity and cluster population labels.",
    "Off",
    "On",
  ],
  draw_quadrants: ["Show quadrant guides for anchor placement.", "Off", "On"],
};
export const title = (value) =>
  value.replaceAll("_", " ").replace(/\b\w/g, (c) => c.toUpperCase());
export function settingsForm(container, settings, defaults) {
  container.replaceChildren();
  const edits = [];
  for (const group of [
    "layout_count",
    "universe",
    "size_sets",
    "orbits",
    "preview",
  ]) {
    if (!(group in settings)) continue;
    const details = document.createElement("details");
    const summary = document.createElement("summary");
    summary.textContent = title(group);
    details.append(summary);
    const fields = document.createElement("div");
    fields.className = "settings-fields";
    details.append(fields);
    container.append(details);
    function walk(value, path, target = fields) {
      if (group === "size_sets" && path.length === 2) {
        const section = document.createElement("fieldset");
        section.className = "size-settings";
        const legend = document.createElement("legend");
        legend.textContent = title(path[1]);
        const sizeFields = document.createElement("div");
        sizeFields.className = "settings-fields";
        section.append(legend, sizeFields);
        target.append(section);
        target = sizeFields;
      }
      if (typeof value === "object") {
        const keys = group === "size_sets" && path.length === 1
          ? ["ultra_large", "large", "medium", "small"] : Object.keys(value);
        for (const key of keys) {
          if (key in value) walk(value[key], [...path, key], target);
        }
        return;
      }
      if (!["number", "boolean"].includes(typeof value)) return;
      const key = /^\d+$/.test(path.at(-1)) ? path.at(-2) : path.at(-1);
      const label = document.createElement("label");
      label.className = "field";
      const name = document.createElement("span");
      name.textContent = path
        .slice(group === "size_sets" ? 2 : 0)
        .map((part) => ["planet_count", "moon_count"].includes(key) && /^[01]$/.test(part)
          ? (part === "0" ? "Minimum" : "Maximum") : title(part))
        .join(" / ");
      const input = document.createElement("input");
      input.type = typeof value === "boolean" ? "checkbox" : "number";
      input.step = key === "cluster_shape_variation" ? "any" : "1";
      input.value = value;
      input.checked = Boolean(value);
      if (key === "count" && ["ultra_large", "large"].includes(path[1])) {
        input.min = "0";
        input.max = "4";
      }
      const defaultValue = path.reduce((o, k) => o?.[k], defaults);
      let [description, min, max] = explanations[key] || [
        "Saved universe setting.",
        "0",
        "No parser cap",
      ];
      if (key === "count" && ["ultra_large", "large"].includes(path[1])) {
        min = "0";
        max = "4 (one to four anchors combined)";
      }
      let units = "integer count";
      if (key.endsWith("_world")) units = "integer world units";
      else if (typeof value === "boolean") units = "toggle";
      else if (key === "cluster_shape_variation")
        units = "dimensionless fraction";
      else if (key === "scale_divisor") units = "world units per pixel";
      else if (key.endsWith("attempts")) units = "attempts";
      const help = document.createElement("span");
      help.className = "setting-note";
      help.textContent = `${description} Default: ${defaultValue}. Minimum: ${min}. Maximum: ${max}. Units: ${units}.`;
      label.title = help.textContent;
      input.title = help.textContent;
      input.dataset.workshopHelp = help.textContent;
      label.append(name, input, help);
      target.append(label);
      edits.push({ path, input, boolean: typeof value === "boolean" });
    }
    walk(settings[group], [group]);
  }
  return () => {
    const result = structuredClone(settings);
    for (const { path, input, boolean } of edits) {
      let parent = result;
      for (const key of path.slice(0, -1)) parent = parent[key];
      parent[path.at(-1)] = boolean ? input.checked : Number(input.value);
    }
    return result;
  };
}
