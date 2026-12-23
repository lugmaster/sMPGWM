import {DraftWorkspace} from './drafts.js';
import {createForm, defaultValue, schemaAtPointer, validateDocument} from './forms.js';
import {NodeBoard} from './graph.js';
import {relationChoices, valueAt} from './relations.js';
import {renderStatBrowser} from './stat-browser.js';

const $ = id => document.getElementById(id);
const categoryDocument = 'items/item_category_definitions.yml';
let snapshot;
let workspace;
let board;
let stale = false;
let busy = false;
let createFormView;
let createDocument;
let createCollection;
let storageWarning = false;
let viewKey;

function notify(message, error = false) {
  const notice = document.createElement('div');
  notice.className = `notification${error ? ' error' : ''}`;
  const text = document.createElement('span');
  text.textContent = message;
  const close = document.createElement('button');
  close.textContent = '×';
  close.setAttribute('aria-label', 'Dismiss notification');
  close.onclick = () => notice.remove();
  notice.append(text, close);
  $('notifications').append(notice);
  while ($('notifications').children.length > 3) $('notifications').firstElementChild.remove();
  if (!error) setTimeout(() => notice.remove(), 8000);
}

async function request(path, body) {
  const response = await fetch(path, body === undefined ? {cache: 'no-store'} : {
    method: 'POST', headers: {'Content-Type': 'application/json'}, body: JSON.stringify(body),
  });
  const data = await response.json();
  if (!response.ok) {
    const message = typeof data.detail === 'string' ? data.detail : JSON.stringify(data.detail ?? data);
    if (response.status === 409 && message.toLowerCase().includes('stale')) markStale();
    throw new Error(message);
  }
  return data;
}

function markStale() {
  stale = true;
  updateControls();
}

function persist(action) {
  try { action(); }
  catch (error) {
    if (!storageWarning) notify(`Drafts could not be stored in this browser. Keep this tab open until you commit. ${error.message}`, true);
    storageWarning = true;
    $('draft-policy').textContent = 'Drafts are held in this tab only';
  }
}

function recordById(id) { return snapshot.records.find(record => String(record.id) === String(id)); }
function documentByPath(path) { return snapshot.documents.find(item => item.path === path); }
function draftValue(id) { return workspace.drafts.get(String(id))?.value; }
function recordValue(id) { return draftValue(id) ?? recordById(id)?.value; }
function recordSchema(record) { return schemaAtPointer(documentByPath(record.document).schema, record.pointer); }

function invalidDrafts() {
  const result = new Map();
  if (!workspace) return result;
  const collections = new Map();
  for (const draft of workspace.drafts.values()) {
    const record = recordById(draft.id);
    if (!record) continue;
    const definition = documentByPath(record.document);
    const validation = validateDocument(recordSchema(record), draft.value, definition.schema);
    if (!validation.valid) result.set(String(record.id), validation.errors);
    const index = record.pointer.at(-1);
    if (typeof index !== 'number') continue;
    const pointer = record.pointer.slice(0, -1);
    const {items, ...rules} = schemaAtPointer(definition.schema, pointer);
    if (!rules.contains && !rules.uniqueItems) continue;
    const key = [record.document, ...pointer].join('/');
    if (!collections.has(key)) collections.set(key, {
      rules, schema: definition.schema, values: valueAt(definition.value, pointer).slice(), ids: [],
    });
    const collection = collections.get(key);
    collection.values[index] = draft.value;
    collection.ids.push(String(record.id));
  }
  for (const {rules, schema, values, ids} of collections.values()) {
    const validation = validateDocument(rules, values, schema);
    if (!validation.valid) {
      for (const id of ids) if (!result.has(id)) result.set(id, validation.errors);
    }
  }
  return result;
}

function setBusy(value) {
  busy = value;
  $('board').inert = value;
  for (const id of ['create-dialog', 'drafts-dialog', 'restore-dialog']) $(id).inert = value;
  updateControls();
}

function updateControls() {
  const loaded = Boolean(snapshot && workspace);
  const count = workspace?.drafts.size ?? 0;
  const blocked = !loaded || busy || stale || workspace.blocked || invalidDrafts().size > 0 || count === 0;
  $('commit').disabled = blocked;
  $('drafts-commit').disabled = blocked;
  $('export-current').disabled = !loaded || busy || count > 0;
  $('export-current').title = count > 0
    ? 'Use Commit drafts to save pending changes and export them together.'
    : 'Export all saved entries to the next minor version.';
  $('draft-count').textContent = count;
  $('create-open').disabled = !loaded || busy || $('entity-select').value === categoryDocument;
  for (const id of ['refresh', 'drafts-open', 'restore-open', 'entity-select', 'stats-open',
    'tier-filter', 'subtype-filter', 'clear-filters']) $(id).disabled = !loaded || busy;
  $('discard-all').disabled = !count || busy;
  $('restore-submit').disabled = busy || !$('restore-confirm').checked || !$('restore-version').value || stale;
  if (loaded) {
    $('version-label').textContent = `Export ${snapshot.status.last_export ? 'v' + snapshot.status.last_export : 'none'}`;
  }
  const conflicts = workspace?.blocked;
  $('board-notice').hidden = !stale && !conflicts;
  $('board-notice').textContent = stale ? 'Stale data found — hit Refresh! Your local drafts are retained.' : 'Some drafts conflict with saved data or refer to missing entries. Open Drafts to resolve them.';
}

function subtypeLabel(key) {
  if (key === 'Canon') return 'Heavy Cannon';
  return key.replaceAll('_', ' ').replace(/([a-z])([A-Z])/g, '$1 $2').replace(/\b[a-z]/g, c => c.toUpperCase());
}

function updateFilter(select, all, values, label, selected) {
  select.hidden = values.length === 0;
  if (select.options.length !== values.length + 1 || values.some((value, i) => select.options[i + 1].value !== value)) {
    select.replaceChildren(new Option(all, ''), ...values.map(value => new Option(label(value), value)));
  }
  select.value = selected;
  select.classList.toggle('filtered', Boolean(selected));
}

function showFilters({roots, total, tiers, subtypes, tier, subtype}) {
  updateFilter($('tier-filter'), 'All tiers', tiers, value => `Tier ${value}`, tier);
  updateFilter($('subtype-filter'), 'All subtypes', subtypes, subtypeLabel, subtype);
  const active = Boolean(tier || subtype);
  $('clear-filters').hidden = !active;
  $('entry-count').textContent = `${active ? roots.length + ' of ' : ''}${total} ${total === 1 ? 'entry' : 'entries'}`;
}

function refreshAfterEdit() {
  board.render();
}

function editRecord(id, value) {
  const before = recordValue(id);
  persist(() => workspace.edit(recordById(id), value));
  const editor = $('editor-dialog');
  const input = document.activeElement;
  // Keep the live form mounted until the user finishes editing a filter key.
  if (editor.open) editor.addEventListener('close', refreshAfterEdit, {once: true});
  else if (input instanceof HTMLInputElement && (value.Tier !== before.Tier || value.Archetype !== before.Archetype))
    input.addEventListener('blur', refreshAfterEdit, {once: true});
  else board.refreshRecord(id);
  updateControls();
}

function itemOptions() {
  return {
    textures: snapshot.drop_textures,
    dropPresentation(id) {
      const record = snapshot.records.find(row => row.kind === 'item_drop_presentations' && row.key === id);
      return record && (draftValue(record.id) ?? record.value);
    },
  };
}

function renderFields(container, record) {
  const definition = documentByPath(record.document);
  return createForm(container, {
    schema: recordSchema(record), rootSchema: definition.schema, value: recordValue(record.id),
    pathPrefix: record.pointer, compact: true, ...itemOptions(),
    relationOptions: relationChoices(snapshot, record.document, record.pointer, draftValue),
    onChange: value => editRecord(record.id, value),
  });
}

function expandEditor(record, fields, form) {
  const dialog = $('editor-dialog');
  const filter = $('field-filter');
  filter.oninput = () => {
    form.filterFields(filter.value);
    fields.scrollTop = 0;
  };
  $('editor-kind').textContent = record.kind.replaceAll('_', ' ');
  $('editor-title').textContent = record.key;
  const scrollTop = fields.scrollTop;
  const top = fields.getBoundingClientRect().top;
  const anchor = scrollTop && [...fields.querySelectorAll('[data-path]')].find(input => input.getBoundingClientRect().bottom > top);

  // Keep the node's footprint while its live form is in the dialog.
  const spacer = document.createElement('div');
  spacer.style.height = `${fields.offsetHeight}px`;
  fields.replaceWith(spacer);
  dialog.append(fields);
  dialog.addEventListener('close', () => {
    filter.oninput = null;
    filter.value = '';
    form.filterFields('');
    spacer.replaceWith(fields);
    fields.scrollTop = scrollTop;
  }, {once: true});
  dialog.showModal();
  if (anchor) anchor.closest('.schema-field').scrollIntoView({block: 'start'});
}

function saveView(state) {
  $('zoom-label').textContent = `${Math.round(state.zoom * 100)}%`;
  if (viewKey) {
    try { localStorage.setItem(viewKey, JSON.stringify(state)); }
    catch { /* Board position is optional; drafts report storage failures separately. */ }
  }
}

async function refreshBoard({initial = false} = {}) {
  setBusy(true);
  try {
    const latest = await request('/designer/snapshot');
    const identityChanged = snapshot && latest.database_id !== snapshot.database_id;
    if (!workspace || identityChanged) {
      workspace = new DraftWorkspace(latest.database_id, localStorage);
      viewKey = `smpgwm.designer.board.${latest.database_id}`;
      if (identityChanged) notify('The database identity changed. Drafts for the previous database remain stored separately.', true);
    }
    snapshot = latest;
    persist(() => workspace.reconcile(snapshot.records));
    const selected = $('entity-select').value;
    $('entity-select').replaceChildren();
    for (const item of snapshot.documents) $('entity-select').add(new Option(item.path.replace(/\.yml$/, ''), item.path));
    $('entity-select').value = snapshot.documents.some(item => item.path === selected) ? selected : 'ship_definitions.yml';
    if (!$('entity-select').value) $('entity-select').selectedIndex = 0;
    if (!board || identityChanged) {
      board?.destroy();
      board = new NodeBoard($('board'), {
        renderFields, getValue: draftValue, onFilterChange: showFilters,
        onExpandEditor: expandEditor,
        onCreateFrom: openCreate,
        canCreateFrom: record => record.kind !== 'categories' && documentByPath(record.document).collections.some(collection =>
          collection.kind === record.kind &&
          collection.pointer.length === record.pointer.length - 1 &&
          collection.pointer.every((part, index) => part === record.pointer[index])),
        isDraft: id => workspace.drafts.has(String(id)), onStateChange: saveView,
      });
      try {
        const saved = JSON.parse(localStorage.getItem(viewKey) || 'null');
        if (saved && snapshot.documents.some(item => item.path === saved.selectedDocument)) {
          $('entity-select').value = saved.selectedDocument;
          board.setState(saved);
        }
      } catch { /* An unreadable view state does not affect authored data. */ }
    }
    stale = false;
    board.setSnapshot(snapshot, $('entity-select').value);
    if ($('stats-dialog').open) updateStatBrowser();
    if ($('drafts-dialog').open) renderDraftList();
    if (!initial) notify(workspace.blocked ? 'Refreshed. Review conflicting drafts before committing.' : 'Refreshed. Drafts and expanded nodes retained.', workspace.blocked);
  } catch (error) {
    notify(error.message, true);
    if (!snapshot) $('board').textContent = 'Could not load the workspace. Check the container and refresh this page.';
  } finally { setBusy(false); }
}

function showDialog(id) { $(id).showModal(); }

function validateCreate() {
  if (!createFormView) return false;
  const result = createFormView.validate();
  const value = createFormView.getValue();
  const errors = [...result.errors];
  const {maxItems} = schemaAtPointer(createDocument.schema, createCollection.pointer);
  if (valueAt(createDocument.value, createCollection.pointer).length >= maxItems) {
    errors.unshift({path: createCollection.pointer.join('/'), message: `The schema allows at most ${maxItems} entries.`});
  }
  if (snapshot.records.some(record => record.kind === createCollection.kind && record.key === value?.[createCollection.key_field])) {
    errors.push({path: createCollection.key_field, message: 'This identifier already exists.'});
  }
  $('create-errors').textContent = errors.map(error => `${error.path || 'Entry'}: ${error.message}`).join('\n');
  $('create-submit').disabled = busy || errors.length > 0;
  return errors.length === 0;
}

function buildCreateForm() {
  createFormView?.destroy();
  createFormView = null;
  $('create-form').replaceChildren();
  $('create-errors').textContent = '';
  createDocument = documentByPath($('create-entity').value);
  createCollection = createDocument.collections[Number($('create-collection').value || 0)];
  if (!createCollection) {
    $('create-form').textContent = 'This entity contains document settings. Edit its existing node in the browser.';
    $('create-submit').disabled = true;
    return;
  }
  const pointer = [...createCollection.pointer, 0];
  const schema = schemaAtPointer(createDocument.schema, pointer);
  createFormView = createForm($('create-form'), {
    ...itemOptions(),
    schema, rootSchema: createDocument.schema, value: defaultValue(schema, createDocument.schema), pathPrefix: pointer,
    relationOptions: relationChoices(snapshot, createDocument.path, pointer, draftValue),
    onChange: validateCreate,
  });
  validateCreate();
}

function selectCreateEntity() {
  const item = documentByPath($('create-entity').value);
  $('create-collection').replaceChildren();
  item.collections.forEach((collection, index) => $('create-collection').add(new Option(collection.pointer.join(' / '), String(index))));
  $('collection-control').hidden = item.collections.length <= 1;
  buildCreateForm();
}

function openCreate(source) {
  $('create-entity').replaceChildren();
  for (const item of snapshot.documents) {
    if (item.path !== categoryDocument) $('create-entity').add(new Option(item.path.replace(/\.yml$/, ''), item.path));
  }
  $('create-entity').value = source?.document ?? $('entity-select').value;
  selectCreateEntity();
  if (source) {
    const index = createDocument.collections.findIndex(collection =>
      collection.kind === source.kind &&
      collection.pointer.length === source.pointer.length - 1 &&
      collection.pointer.every((part, index) => part === source.pointer[index]));
    $('create-collection').value = String(index);
    buildCreateForm();
    createFormView.setValue(recordValue(source.id));
    validateCreate();
  }
  showDialog('create-dialog');
}

async function submitCreate() {
  if (!validateCreate()) return;
  const body = {document: createDocument.path, collection: createCollection.pointer.join('/'), value: createFormView.getValue()};
  setBusy(true);
  try {
    await request('/records', body);
    $('create-dialog').close();
    markStale();
    notify('Entry created. Hit Refresh to fetch the latest changes.');
  } catch (error) { $('create-errors').textContent = error.message; }
  finally { setBusy(false); }
}

function element(tag, text, className) {
  const item = document.createElement(tag);
  item.textContent = text;
  if (className) item.className = className;
  return item;
}

function renderDraftList() {
  $('draft-errors').textContent = '';
  const list = $('draft-list');
  list.replaceChildren();
  if (!workspace.drafts.size) list.append(element('p', 'No drafts. Edit a value in any node to start.', 'empty-drafts'));
  const invalid = invalidDrafts();
  for (const draft of workspace.drafts.values()) {
    const entry = element('section', '', `draft-entry${draft.conflict || draft.missing ? ' conflicted' : ''}`);
    const header = element('div', '', 'draft-entry-header');
    const title = element('div', '');
    title.append(element('h3', draft.key), element('p', draft.document, 'muted'));
    header.append(title);
    entry.append(header);
    if (draft.missing) entry.append(element('p', 'This entry no longer exists. Its draft is retained for reference but cannot be committed.', 'draft-status'));
    else if (draft.conflict) entry.append(element('p', 'Saved data changed since you started editing. Choose which whole entry to keep.', 'draft-status'));
    if (draft.conflict) {
      const comparison = element('div', '', 'draft-comparison');
      for (const [label, value] of [['Original', draft.base], ['Your draft', draft.value], ['Current saved', draft.conflict]]) {
        const column = element('div', '');
        column.append(element('h4', label), element('pre', JSON.stringify(value, null, 2)));
        comparison.append(column);
      }
      entry.append(comparison);
    } else {
      const details = document.createElement('details');
      details.append(element('summary', 'View draft values'), element('pre', JSON.stringify(draft.value, null, 2), 'draft-value'));
      entry.append(details);
    }
    if (invalid.has(String(draft.id))) entry.append(element('p', invalid.get(String(draft.id)).map(error => `${error.path}: ${error.message}`).join('\n'), 'invalid-summary'));
    const actions = element('div', '', 'draft-actions');
    if (draft.conflict && !draft.missing) {
      const keep = element('button', 'Keep my draft');
      keep.onclick = () => { persist(() => workspace.keepDraft(draft.id)); renderDraftList(); updateControls(); };
      actions.append(keep);
    }
    const discard = element('button', draft.conflict ? 'Use current saved entry' : 'Discard draft');
    discard.onclick = () => {
      persist(() => workspace.discard(draft.id));
      board.refreshRecord(draft.id);
      renderDraftList();
      updateControls();
    };
    actions.append(discard);
    entry.append(actions);
    list.append(entry);
  }
}

async function commitDrafts() {
  if (busy) return;
  if (stale) { notify('Stale data found — hit Refresh!', true); return; }
  if (!workspace.drafts.size || workspace.blocked || invalidDrafts().size) return;
  const body = {database_id: snapshot.database_id, revision: snapshot.revision, drafts: workspace.payload()};
  setBusy(true);
  try {
    const result = await request('/designer/commit', body);
    persist(() => workspace.clearCommitted(body.drafts));
    $('drafts-dialog').close();
    notify(`Committed all drafts. Export ${result.export.directory} created.`);
    await refreshBoard({initial: true});
  } catch (error) {
    $('draft-errors').textContent = error.message;
    notify(error.message, true);
  }
  finally { setBusy(false); }
}

async function exportCurrentState() {
  if (!snapshot || !workspace || busy || workspace.drafts.size) return;
  setBusy(true);
  try {
    const result = await request('/exports', {});
    snapshot.status.last_export = result.version;
    notify(`Export v${result.version} created in exports/${result.directory}.`);
  } catch (error) { notify(error.message, true); }
  finally { setBusy(false); }
}

async function openRestore() {
  $('restore-errors').textContent = '';
  $('restore-confirm').checked = false;
  $('restore-version').replaceChildren();
  showDialog('restore-dialog');
  updateControls();
  try {
    const options = await request('/designer/restore-options');
    for (const option of options) $('restore-version').add(new Option(`${option.directory} · ${option.file_count} files`, option.directory));
    if (!options.length) $('restore-errors').textContent = 'No export folders are available yet. Commit drafts or call the export API to create one.';
  } catch (error) { $('restore-errors').textContent = error.message; }
  updateControls();
}

async function restoreExport() {
  if (!$('restore-confirm').checked || !$('restore-version').value || stale || busy) return;
  setBusy(true);
  try {
    const result = await request('/designer/restore', {
      database_id: snapshot.database_id, revision: snapshot.revision, directory: $('restore-version').value,
    });
    $('restore-dialog').close();
    markStale();
    notify(`Restored ${result.directory}. Hit Refresh to load restored entries and check your drafts.`);
  } catch (error) { $('restore-errors').textContent = error.message; }
  finally { setBusy(false); }
}

$('refresh').onclick = () => refreshBoard();
function updateStatBrowser() {
  renderStatBrowser(snapshot, workspace.drafts, invalidDrafts(), stale);
}
$('stats-open').onclick = () => {
  updateStatBrowser();
  showDialog('stats-dialog');
};
$('stats-drafts').onchange = updateStatBrowser;
$('entity-select').onchange = () => { board.setSnapshot(snapshot, $('entity-select').value); updateControls(); };
$('tier-filter').onchange = $('subtype-filter').onchange = () =>
  board.setFilters($('tier-filter').value, $('subtype-filter').value);
$('clear-filters').onclick = () => board.setFilters('', '');
$('create-open').onclick = () => openCreate();
$('create-entity').onchange = selectCreateEntity;
$('create-collection').onchange = buildCreateForm;
$('create-submit').onclick = submitCreate;
$('drafts-open').onclick = () => { renderDraftList(); showDialog('drafts-dialog'); };
$('commit').onclick = commitDrafts;
$('drafts-commit').onclick = commitDrafts;
$('export-current').onclick = exportCurrentState;
$('restore-open').onclick = openRestore;
$('restore-submit').onclick = restoreExport;
$('restore-confirm').onchange = updateControls;
$('restore-version').onchange = updateControls;
$('discard-all').onclick = () => {
  if (!confirm('Discard all local drafts? Saved database entries will stay as they are.')) return;
  persist(() => workspace.clear());
  board.render();
  renderDraftList();
  updateControls();
};
for (const button of document.querySelectorAll('[data-close]')) button.onclick = () => $(button.dataset.close).close();
$('zoom-in').onclick = () => board?.zoomBy(1.2);
$('zoom-out').onclick = () => board?.zoomBy(1 / 1.2);
$('reset').onclick = () => board?.resetView();
$('fit').onclick = () => board?.fit();
window.addEventListener('storage', event => {
  if (!workspace || event.key !== workspace.storageKey || busy) return;
  try {
    workspace = new DraftWorkspace(snapshot.database_id, localStorage);
    board.render();
    if ($('create-dialog').open) createFormView?.refreshRelations();
    updateControls();
    if ($('stats-dialog').open) updateStatBrowser();
    if ($('drafts-dialog').open) renderDraftList();
    notify('Local drafts updated by another tab.');
  } catch (error) { notify(error.message, true); }
});
await refreshBoard({initial: true});
