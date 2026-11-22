export const title = (value) =>
  value.replaceAll("_", " ").replace(/\b\w/g, (c) => c.toUpperCase());

const abundances = ["random", "few", "average", "many"];
const smallRanges = {
  small: "Few: 2–3. Average: 4–5. Many: 6–8.",
  medium: "Few: 4–6. Average: 7–9. Many: 10–12.",
  large: "Few: 6–9. Average: 10–14. Many: 15–20.",
};
const compositions = {
  small: "1 medium system, plus small systems.",
  medium: "1 large and 2 medium systems, plus small systems.",
  large: "1 ultra-large, 3 large and 5 medium systems, plus small systems.",
};

export function settingsForm(container, settings) {
  container.replaceChildren();
  const fields = document.createElement("div");
  fields.className = "generation-fields";
  container.append(fields);
  const controls = {}, notes = {};
  const definitions = [
    ["universe_size", "Universe size", ["small", "medium", "large"]],
    ["planets", "Planets per solar system", abundances],
    ["moons", "Moons per planet", abundances],
    ["small_systems", "Number of small systems", abundances],
    ["placement", "Placement strategy", ["clustered", "isolated"]],
  ];
  for (const [key, name, values] of definitions) {
    const label = document.createElement("label");
    label.className = "field";
    const caption = document.createElement("span");
    caption.textContent = name;
    const select = document.createElement("select");
    select.id = `setting-${key}`;
    select.name = key;
    for (const value of values) {
      const option = document.createElement("option");
      option.value = value;
      option.textContent = value === "clustered" ? "Clustered centres" : title(value);
      select.append(option);
    }
    select.value = settings[key];
    const help = document.createElement("span");
    help.id = `setting-${key}-help`;
    help.className = "generation-note";
    select.setAttribute("aria-describedby", help.id);
    label.append(caption, select, help);
    fields.append(label);
    controls[key] = select;
    notes[key] = help;
  }
  notes.planets.textContent = "Few: 2–3. Average: 4–6. Many: 7–9. Random chooses an abundance level independently for each system.";
  notes.moons.textContent = "Few: 0–1. Average: 1–2. Many: 2–4. Random chooses an abundance level independently for each planet.";
  function updateNotes() {
    notes.universe_size.textContent = compositions[controls.universe_size.value] || "Choose a universe size.";
    notes.small_systems.textContent = `${smallRanges[controls.universe_size.value] || ""} Random chooses an abundance level once per world. Placement may reduce the target count, but always meets that level’s minimum.`;
    notes.placement.textContent = controls.placement.value === "clustered"
      ? "Larger systems have more space between them. Small systems gather around the nearest medium system in their cluster, with a large system as fallback. Irregular groups remain separated; small universes generally form one cluster."
      : "Spread systems apart and avoid clusters within the available space.";
  }
  controls.universe_size.addEventListener("change", updateNotes);
  controls.placement.addEventListener("change", updateNotes);
  updateNotes();
  const note = document.createElement("p");
  note.className = "hint";
  note.textContent = "Body sizes and orbital distances are fixed for each system size. Each system's border follows its last occupied planet orbit, including that planet's moons and a small clearance. Larger systems are placed first.";
  container.append(note);
  return () => {
    const result = { generator_version: settings.generator_version };
    for (const [key, , values] of definitions) {
      const value = controls[key].value;
      if (!values.includes(value)) throw new Error(`Choose ${key.replaceAll("_", " ")}.`);
      result[key] = value;
    }
    return result;
  };
}
