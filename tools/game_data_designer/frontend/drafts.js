import {syncWeaponGroups} from './equipment.js';

export function equalValue(left, right) {
  if (left === right) return true;
  if (!left || !right || typeof left !== 'object' || typeof right !== 'object') return false;
  if (Array.isArray(left) !== Array.isArray(right)) return false;
  const keys = Object.keys(left);
  return keys.length === Object.keys(right).length && keys.every(key => Object.hasOwn(right, key) && equalValue(left[key], right[key]));
}

export class DraftWorkspace {
  constructor(databaseId, storage) {
    this.storage = storage;
    this.storageKey = `smpgwm.designer.drafts.${databaseId}`;
    this.databaseId = databaseId;
    this.drafts = new Map();
    this.unsaved = false;
    this.refreshShared();
  }

  refreshShared() {
    if (this.unsaved) return;
    const saved = this.storage.getItem(this.storageKey);
    if (saved) {
      const state = JSON.parse(saved);
      if (state.database_id !== this.databaseId || !Array.isArray(state.drafts)) throw new Error('Stored drafts cannot be read. They have been left untouched.');
      this.drafts.clear();
      for (const draft of state.drafts) this.drafts.set(String(draft.id), draft);
    }
  }

  persist() {
    try {
      this.storage.setItem(this.storageKey, JSON.stringify({database_id: this.databaseId, drafts: [...this.drafts.values()]}));
      this.unsaved = false;
    } catch (error) {
      this.unsaved = true;
      throw error;
    }
  }

  edit(record, value) {
    this.refreshShared();
    const key = String(record.id);
    const existing = this.drafts.get(key);
    const base = existing?.base ?? record.value;
    if (equalValue(value, base) && !existing?.conflict && !existing?.missing) {
      this.drafts.delete(key);
    } else {
      this.drafts.set(key, {
        ...existing, id: record.id, document: record.document, key: record.key,
        base: structuredClone(base), value: structuredClone(value),
        conflict: existing?.conflict ?? null, missing: existing?.missing ?? false,
      });
    }
    this.persist();
  }

  reconcile(records) {
    this.refreshShared();
    const current = new Map(records.map(record => [String(record.id), record]));
    for (const [id, draft] of this.drafts) {
      const record = current.get(id);
      if (record?.kind === 'loadouts' && equalValue(draft.base, record.value)) syncWeaponGroups(draft.value);
      if (!record) {
        draft.missing = true;
        draft.conflict = null;
      } else if (equalValue(draft.value, record.value)) {
        this.drafts.delete(id);
      } else {
        draft.missing = false;
        draft.conflict = equalValue(draft.base, record.value) ? null : structuredClone(record.value);
      }
    }
    this.persist();
  }

  keepDraft(id) {
    this.refreshShared();
    const draft = this.drafts.get(String(id));
    if (!draft || draft.missing || !draft.conflict) return;
    draft.base = structuredClone(draft.conflict);
    draft.conflict = null;
    this.persist();
  }

  discard(id) {
    this.refreshShared();
    this.drafts.delete(String(id));
    this.persist();
  }

  clear() {
    this.drafts.clear();
    this.persist();
  }

  clearCommitted(submitted) {
    this.refreshShared();
    for (const {id, value} of submitted) {
      const current = this.drafts.get(String(id));
      if (current && equalValue(current.value, value)) this.drafts.delete(String(id));
    }
    this.persist();
  }

  get blocked() {
    return [...this.drafts.values()].some(draft => draft.missing || draft.conflict);
  }

  payload() {
    return [...this.drafts.values()].map(({id, value}) => ({id, value}));
  }
}
