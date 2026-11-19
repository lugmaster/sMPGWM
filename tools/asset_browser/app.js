"use strict";

(() => {
  const byId = id => document.getElementById(id);
  const catalog = window.ASSET_CATALOG;
  const error = message => { byId("error").textContent = message; byId("error").hidden = false; };
  if (!catalog?.icons?.length) {
    error("The icon catalog is missing. Run python tools/asset_browser/build_catalog.py from the repository root, then reload this page.");
    return;
  }

  let pageSize = byId("page-size").value;
  const atlases = new Map();
  const images = new Map();
  const searchText = new Map();
  for (const icon of catalog.icons) {
    if (!atlases.has(icon.src)) atlases.set(icon.src, []);
    atlases.get(icon.src).push(icon);
    searchText.set(icon.id, `${icon.reference} ${lookupKey(icon)} ${icon.name.replace(/([a-z0-9])([A-Z])/g, "$1 $2")} ${icon.index}`.toLowerCase());
  }
  let activeAtlas = atlases.keys().next().value;
  let matches = [];
  let page = 0;
  let selected = null;
  let toastTimer;

  function lookupKey(icon) {
    return icon.reference;
  }

  function loadImage(src) {
    if (!images.has(src)) {
      const promise = new Promise((resolve, reject) => {
        const image = new Image();
        image.onload = () => resolve(image);
        image.onerror = () => reject(new Error(`Cannot load ${src}. Keep this tool inside tools/asset_browser with the game atlases in their original location.`));
        image.src = src;
      });
      images.set(src, promise);
    }
    return images.get(src);
  }

  async function drawIcon(canvas, icon, scale) {
    canvas.dataset.icon = icon.id;
    try {
      const image = await loadImage(icon.src);
      if (canvas.dataset.icon !== icon.id) return;
      const context = canvas.getContext("2d");
      const [x, y, width, height] = icon.rect;
      context.clearRect(0, 0, canvas.width, canvas.height);
      context.imageSmoothingEnabled = width > 24;
      const fit = Math.min(scale, canvas.width / width, canvas.height / height);
      const w = width * fit;
      const h = height * fit;
      context.drawImage(image, x, y, width, height, Math.floor((canvas.width - w) / 2), Math.floor((canvas.height - h) / 2), w, h);
    } catch (failure) { error(failure.message); }
  }

  function toast(message) {
    clearTimeout(toastTimer);
    byId("toast").textContent = message;
    byId("toast").classList.add("visible");
    toastTimer = setTimeout(() => byId("toast").classList.remove("visible"), 2500);
  }

  async function copy(value, label) {
    try {
      if (!navigator.clipboard?.writeText) throw new Error("Clipboard API unavailable");
      await navigator.clipboard.writeText(value);
    } catch {
      // file:// clipboard support differs between browsers.
      const input = document.createElement("textarea");
      input.value = value;
      input.style.cssText = "position:fixed;left:-9999px;top:0";
      document.body.append(input);
      const focus = document.activeElement;
      input.select();
      let copied = false;
      try { copied = document.execCommand("copy"); } catch { /* Offer manual selection below. */ }
      input.remove();
      focus?.focus({ preventScroll: true });
      if (!copied) {
        const field = label === "Lookup key" ? byId("key") : label === "Index" ? byId("index") : byId("reference");
        field.focus();
        field.select();
        toast("Clipboard blocked. Select the value in the details and press Ctrl+C (or Cmd+C).");
        return;
      }
    }
    toast(`${label} copied: ${value}`);
  }

  function selectIcon(icon) {
    selected = icon;
    for (const card of byId("grid").children) card.setAttribute("aria-pressed", String(card.dataset.id === icon.id));
    byId("selection").hidden = false;
    byId("preview-placeholder").hidden = true;
    byId("selected-name").textContent = icon.name;
    byId("selected-group").textContent = `${icon.set} / ${icon.group}`;
    byId("selected-size").textContent = `${icon.rect[2]} × ${icon.rect[3]} px`;
    byId("reference").value = icon.reference;
    byId("key").value = lookupKey(icon);
    byId("index").value = icon.index;
    byId("key-help").textContent = "For YAML Icon fields and IconReferences.Get(key) / GetReference(key).";
    byId("atlas-name").textContent = icon.src.split("/").pop();
    byId("region").textContent = icon.rect.join(", ");
    drawIcon(byId("preview"), icon, Number(byId("zoom").value));
    copy(icon.reference, "Reference");
  }

  function effectivePageSize() {
    return pageSize === "all" ? Math.max(1, matches.length) : Number(pageSize);
  }

  function renderPage() {
    const size = effectivePageSize();
    const totalPages = Math.max(1, Math.ceil(matches.length / size));
    page = Math.max(0, Math.min(page, totalPages - 1));
    const start = page * size;
    const fragment = document.createDocumentFragment();
    for (const icon of matches.slice(start, start + size)) {
      const card = document.createElement("button");
      card.type = "button";
      card.className = "icon-card";
      card.dataset.id = icon.id;
      card.title = `${icon.reference}\nIndex ${icon.index} · Click to copy reference`;
      card.setAttribute("aria-label", `${icon.reference}, index ${icon.index}. Copy reference`);
      card.setAttribute("aria-pressed", String(selected?.id === icon.id));
      const canvas = document.createElement("canvas");
      canvas.width = canvas.height = 64;
      canvas.setAttribute("aria-hidden", "true");
      const label = document.createElement("span");
      label.className = "icon-label";
      label.textContent = icon.name;
      const index = document.createElement("span");
      index.className = "icon-index";
      index.textContent = `#${icon.index}`;
      card.append(canvas, label, index);
      card.addEventListener("click", () => selectIcon(icon));
      fragment.append(card);
      drawIcon(canvas, icon, Math.min(3, 56 / Math.max(icon.rect[2], icon.rect[3])));
    }
    byId("grid").replaceChildren(fragment);
    byId("empty").hidden = matches.length !== 0;
    byId("results").textContent = `${matches.length.toLocaleString()} icons${matches.length ? ` · ${start + 1}–${Math.min(start + size, matches.length)}` : ""}`;
    renderPagination(totalPages);
  }

  function renderPagination(totalPages) {
    byId("page-label").textContent = matches.length ? `Page ${page + 1} of ${totalPages}` : "No pages";
    byId("first").disabled = byId("previous").disabled = page === 0;
    byId("last").disabled = byId("next").disabled = page + 1 >= totalPages;
    const numbers = byId("page-numbers");
    const hadFocus = numbers.contains(document.activeElement);
    const fragment = document.createDocumentFragment();
    let previous = -1;
    for (let index = 0; matches.length && index < totalPages; index++) {
      const visible = totalPages <= 7 || index === 0 || index === totalPages - 1
        || (page <= 3 ? index <= 4 : page >= totalPages - 4 ? index >= totalPages - 5 : Math.abs(index - page) <= 1);
      if (!visible) continue;
      if (index - previous > 1) {
        const gap = document.createElement("span");
        gap.className = "page-gap";
        gap.textContent = "…";
        gap.setAttribute("aria-hidden", "true");
        fragment.append(gap);
      }
      const button = document.createElement("button");
      button.type = "button";
      button.dataset.page = index;
      button.textContent = index + 1;
      button.setAttribute("aria-label", `Page ${index + 1}`);
      if (index === page) button.setAttribute("aria-current", "page");
      button.addEventListener("click", () => goToPage(index));
      fragment.append(button);
      previous = index;
    }
    numbers.replaceChildren(fragment);
    if (hadFocus) numbers.querySelector('[aria-current="page"]')?.focus({ preventScroll: true });
  }

  function goToPage(target) {
    page = target;
    renderPage();
    byId("search").scrollIntoView({ block: "start" });
  }

  function filter() {
    const terms = byId("search").value.trim().toLowerCase().split(/\s+/).filter(Boolean);
    const group = byId("group").value;
    matches = atlases.get(activeAtlas).filter(icon =>
      (!group || icon.group === group) && terms.every(term =>
        /^#?\d+$/.test(term) ? icon.index === Number(term.replace("#", "")) : searchText.get(icon.id).includes(term)
      ));
    page = 0;
    renderPage();
  }

  function chooseAtlas(src) {
    activeAtlas = src;
    for (const tab of byId("tabs").children) tab.setAttribute("aria-pressed", String(tab.dataset.src === src));
    const group = byId("group");
    group.replaceChildren(new Option("All groups", ""));
    const groups = [...new Set(atlases.get(src).map(icon => icon.group))].sort();
    for (const name of groups) group.add(new Option(name, name));
    selected = null;
    byId("selection").hidden = true;
    byId("preview-placeholder").hidden = false;
    byId("selected-size").textContent = "No icon";
    const canvas = byId("preview");
    canvas.dataset.icon = "";
    canvas.getContext("2d").clearRect(0, 0, canvas.width, canvas.height);
    filter();
  }

  for (const [src, icons] of atlases) {
    const tab = document.createElement("button");
    tab.type = "button";
    tab.className = "tab";
    tab.dataset.src = src;
    tab.textContent = src.split("/").pop();
    const subtitle = document.createElement("small");
    subtitle.textContent = `${icons[0].set} · ${icons.length.toLocaleString()} icons`;
    tab.append(subtitle);
    tab.addEventListener("click", () => chooseAtlas(src));
    byId("tabs").append(tab);
  }
  byId("search").addEventListener("input", filter);
  byId("group").addEventListener("change", filter);
  byId("first").addEventListener("click", () => goToPage(0));
  byId("last").addEventListener("click", () => goToPage(Math.ceil(matches.length / effectivePageSize()) - 1));
  for (const [id, delta] of [["previous", -1], ["next", 1]]) {
    byId(id).addEventListener("click", () => goToPage(page + delta));
  }
  byId("page-size").addEventListener("change", () => {
    const firstVisible = page * effectivePageSize();
    pageSize = byId("page-size").value;
    goToPage(Math.floor(firstVisible / effectivePageSize()));
  });
  byId("copy-reference").addEventListener("click", () => selected && copy(selected.reference, "Reference"));
  byId("copy-index").addEventListener("click", () => selected && copy(String(selected.index), "Index"));
  byId("copy-key").addEventListener("click", () => selected && copy(lookupKey(selected), "Lookup key"));
  byId("zoom").addEventListener("change", () => selected && drawIcon(byId("preview"), selected, Number(byId("zoom").value)));
  byId("background").addEventListener("change", () => { byId("preview-wrap").className = `preview-wrap ${byId("background").value}`; });
  document.addEventListener("keydown", event => {
    if (event.key === "/" && !["INPUT", "TEXTAREA", "SELECT"].includes(document.activeElement.tagName)) {
      event.preventDefault();
      byId("search").focus();
    }
  });
  chooseAtlas(activeAtlas);
})();
