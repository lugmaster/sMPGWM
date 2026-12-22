const NODE_WIDTH = 420;
const MIN_ZOOM = 0.12;
const MAX_ZOOM = 2;

const recordId = value => String(value);
const ownValue = (record, getValue) => getValue?.(record.id) ?? record.value;

export function matchesPath(pattern, pointer, patternIndex = 0, pointerIndex = 0) {
    if (patternIndex === pattern.length) return pointerIndex === pointer.length;
    const part = pattern[patternIndex];
    if (part === '**') {
        for (let index = pointerIndex; index <= pointer.length; index++) {
            if (matchesPath(pattern, pointer, patternIndex + 1, index)) return true;
        }
        return false;
    }
    return pointerIndex < pointer.length && (part === '*' || String(part) === String(pointer[pointerIndex]))
        && matchesPath(pattern, pointer, patternIndex + 1, pointerIndex + 1);
}

function fieldLabel(pointer) {
    let result = '';
    for (const part of pointer) {
        result += typeof part === 'number' ? `[${part + 1}]` : `${result ? '.' : ''}${part}`;
    }
    return result;
}

export function displayName(record, value = record.value) {
    return String(value?.DisplayName || value?.Name || value?.[record.key_field] || record.key || record.document);
}

export function buildGraphIndex(snapshot, getValue) {
    const records = new Map();
    const identities = new Map();
    const edges = new Map();
    const rules = new Map();
    for (const record of snapshot.records || []) {
        records.set(recordId(record.id), record);
        identities.set(`${record.kind}\0${record.key}`, record);
        const value = ownValue(record, getValue);
        if (record.key_field && (typeof value?.[record.key_field] === 'string' || Number.isSafeInteger(value?.[record.key_field]))) {
            identities.set(`${record.kind}\0${value[record.key_field]}`, record);
        }
        edges.set(recordId(record.id), []);
    }
    for (const rule of snapshot.reference_rules || []) {
        if (!rules.has(rule.document)) rules.set(rule.document, []);
        rules.get(rule.document).push(rule);
    }
    const add = (source, pointer, target) => {
        if (!target) return;
        const list = edges.get(recordId(source.id));
        const edgeKey = `reference:${JSON.stringify(pointer)}`;
        if (list.some(edge => edge.key === edgeKey && edge.targetId === recordId(target.id))) return;
        list.push({key: edgeKey, sourceId: recordId(source.id), targetId: recordId(target.id),
            pointer, label: fieldLabel(pointer), reverse: false});
    };
    for (const source of records.values()) {
        const sourceRules = rules.get(source.document) || [];
        const walk = (value, pointer, parent) => {
            const absolute = [...source.pointer, ...pointer];
            for (const rule of sourceRules) {
                if (!matchesPath(rule.path, absolute)) continue;
                if (rule.when && parent?.[rule.when.sibling] !== rule.when.equals) continue;
                if (typeof value !== 'string' && !Number.isSafeInteger(value)) continue;
                if (rule.target_field) {
                    for (const target of records.values()) {
                        if (target.kind !== rule.target_kind) continue;
                        if (target.value[rule.target_field] === value || ownValue(target, getValue)[rule.target_field] === value)
                            add(source, pointer, target);
                    }
                } else {
                    add(source, pointer, identities.get(`${rule.target_kind}\0${value}`));
                }
            }
            if (Array.isArray(value)) {
                for (let index = 0; index < value.length; index++) walk(value[index], [...pointer, index], value);
            } else if (value && typeof value === 'object') {
                for (const [key, child] of Object.entries(value)) walk(child, [...pointer, key], value);
            }
        };
        walk(ownValue(source, getValue), [], null);
    }
    for (const recipe of records.values()) {
        if (recipe.kind !== 'recipes') continue;
        const targetId = recordId(recipe.id);
        const products = new Set();
        for (const edge of edges.get(targetId)) {
            if (edge.pointer[0] === 'Output' || edge.pointer[0] === 'AdditionalOutputs') products.add(edge.targetId);
        }
        for (const sourceId of products) {
            edges.get(sourceId).push({
                key: `producer:${recipe.id}`, sourceId, targetId, pointer: null, label: 'Produced by', reverse: true,
            });
        }
    }
    return {records, edges};
}

export function expansionKey(path, edge) {
    return JSON.stringify([...path, edge.key, recordId(edge.targetId)]);
}

export function pruneExpanded(expanded, records) {
    const retained = new Set();
    for (const key of expanded) {
        try {
            const path = JSON.parse(key);
            if (!Array.isArray(path) || path.length < 3 || path.length % 2 !== 1) continue;
            let valid = true;
            for (let index = 0; index < path.length; index += 2) {
                if (!records.has(recordId(path[index]))) valid = false;
            }
            if (valid) retained.add(key);
        } catch { /* Ignore incomplete browser state. */ }
    }
    return retained;
}

function subtypeOf(path, value) {
    if (path === 'items/hull.yml' || path === 'items/consumable.yml') return value.CategoryId;
    if (path.endsWith('_weapon.yml') || path === 'items/turrets.yml') return value.Archetype;
    return '';
}

export function filterEntries(records, path, selected = {}, getValue) {
    const tiers = new Set();
    const subtypes = new Set();
    const entries = [];
    for (const record of records) {
        if (record.document !== path) continue;
        const value = ownValue(record, getValue);
        const tier = Number.isInteger(value?.Tier) ? String(value.Tier) : '';
        const subtype = value && subtypeOf(path, value);
        if (tier) tiers.add(tier);
        if (subtype) subtypes.add(subtype);
        entries.push({record, tier, subtype});
    }
    const tier = tiers.has(selected?.tier) ? selected.tier : '';
    const subtype = subtypes.has(selected?.subtype) ? selected.subtype : '';
    const roots = [];
    for (const entry of entries) {
        if ((tier && entry.tier !== tier) || (subtype && entry.subtype !== subtype)) continue;
        roots.push(entry.record);
    }
    return {roots, total: entries.length, tier, subtype,
        tiers: [...tiers].sort((a, b) => Number(a) - Number(b)), subtypes: [...subtypes]};
}

export function buildForest(index, roots, expanded) {
    const visit = (record, path, ancestors, incoming = null) => {
        const id = recordId(record.id);
        const key = JSON.stringify(path);
        const ancestorKey = ancestors.get(id);
        const node = {key, path, record, incoming, depth: (path.length - 1) / 2,
            cycle: ancestorKey !== undefined, ancestorKey, children: []};
        if (node.cycle) return node;
        const nextAncestors = new Map(ancestors);
        nextAncestors.set(id, key);
        for (const edge of index.edges.get(id) || []) {
            const childKey = expansionKey(path, edge);
            if (expanded.has(childKey)) {
                node.children.push(visit(index.records.get(edge.targetId), JSON.parse(childKey), nextAncestors, edge));
            }
        }
        return node;
    };
    return roots.map(record => visit(record, [recordId(record.id)], new Map()));
}

export function layoutForest(forest, heights, options = {}) {
    const nodeWidth = options.nodeWidth || NODE_WIDTH;
    const horizontalGap = options.horizontalGap ?? 42;
    const verticalGap = options.verticalGap ?? 100;
    const widths = new Map();
    const depthHeights = [];
    const measure = node => {
        const height = heights.get(node.key) || 200;
        depthHeights[node.depth] = Math.max(depthHeights[node.depth] || 0, height);
        let childrenWidth = 0;
        for (const child of node.children) childrenWidth += measure(child);
        if (node.children.length > 1) childrenWidth += horizontalGap * (node.children.length - 1);
        const width = Math.max(nodeWidth, childrenWidth);
        widths.set(node.key, width);
        return width;
    };
    for (const node of forest) measure(node);
    const depthY = [0];
    for (let index = 1; index < depthHeights.length; index++) {
        depthY[index] = depthY[index - 1] + depthHeights[index - 1] + verticalGap;
    }
    const positions = new Map();
    const place = (node, left) => {
        const width = widths.get(node.key);
        positions.set(node.key, {x: left + (width - nodeWidth) / 2, y: depthY[node.depth],
            width: nodeWidth, height: heights.get(node.key) || 200});
        let childWidth = 0;
        for (const child of node.children) childWidth += widths.get(child.key);
        childWidth += Math.max(0, node.children.length - 1) * horizontalGap;
        let childLeft = left + (width - childWidth) / 2;
        for (const child of node.children) {
            place(child, childLeft);
            childLeft += widths.get(child.key) + horizontalGap;
        }
    };
    let left = 0;
    for (const root of forest) {
        place(root, left);
        left += widths.get(root.key) + horizontalGap;
    }
    const width = Math.max(0, left - horizontalGap);
    const depth = depthHeights.length - 1;
    return {positions, width, height: depth < 0 ? 0 : depthY[depth] + depthHeights[depth]};
}

function element(tag, className, text) {
    const result = document.createElement(tag);
    if (className) result.className = className;
    if (text !== undefined) result.textContent = text;
    return result;
}

export class NodeBoard {
    constructor(container, options = {}) {
        this.container = container;
        this.options = options;
        this.snapshot = {records: [], references: []};
        this.selectedDocument = '';
        this.expanded = new Set();
        this.pan = {x: 40, y: 48};
        this.zoom = 0.85;
        this.cards = new Map();
        this.scrollPositions = new Map();
        this.views = {};
        this.filters = {};
        this.forest = [];
        this.abort = new AbortController();
        container.classList.add('node-board');
        container.tabIndex = 0;
        container.setAttribute('aria-label', 'Entity relationship board. Drag the background to pan; use the mouse wheel to zoom.');
        this.scene = element('div', 'graph-scene');
        this.lines = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
        this.lines.classList.add('graph-connections');
        this.lines.setAttribute('aria-hidden', 'true');
        this.nodes = element('div', 'graph-nodes');
        this.scene.append(this.lines, this.nodes);
        this.empty = element('div', 'graph-empty');
        this.empty.append(element('strong', '', 'Choose an entity to explore'),
            element('span', '', 'Its entries appear here. Expand a relationship to follow its connections.'));
        container.replaceChildren(this.scene, this.empty);
        this.resizeObserver = new ResizeObserver(() => this.scheduleLayout());
        this._bindNavigation();
        this._applyTransform();
    }

    setSnapshot(snapshot, selectedDocument = this.selectedDocument) {
        if (snapshot !== this.snapshot) {
            for (const [key, card] of this.cards) {
                this.scrollPositions.set(key, {fields: card.body.scrollTop, relations: card.footer.scrollTop});
                this.resizeObserver.unobserve(card.element);
                card.form?.destroy?.();
                card.element.remove();
            }
            this.cards.clear();
        }
        if (selectedDocument !== this.selectedDocument) {
            if (this.selectedDocument) this.views[this.selectedDocument] = {pan: {...this.pan}, zoom: this.zoom};
            const view = this.views[selectedDocument];
            this.pan = view ? {...view.pan} : {x: 40, y: 48};
            this.zoom = view?.zoom || 0.85;
        }
        this.snapshot = snapshot;
        this.selectedDocument = selectedDocument;
        const index = buildGraphIndex(snapshot, this.options.getValue);
        this.expanded = pruneExpanded(this.expanded, index.records);
        this.render();
        this._changed();
    }

    getState() {
        return {selectedDocument: this.selectedDocument, expanded: [...this.expanded],
            pan: {...this.pan}, zoom: this.zoom, views: {...this.views}, filters: {...this.filters}};
    }

    setState(state = {}) {
        this.selectedDocument = typeof state.selectedDocument === 'string' ? state.selectedDocument : '';
        this.expanded = new Set(Array.isArray(state.expanded) ? state.expanded.filter(key => typeof key === 'string') : []);
        if (Number.isFinite(state.pan?.x) && Number.isFinite(state.pan?.y)) this.pan = {...state.pan};
        if (Number.isFinite(state.zoom)) this.zoom = Math.max(MIN_ZOOM, Math.min(MAX_ZOOM, state.zoom));
        this.views = state.views && typeof state.views === 'object' ? {...state.views} : {};
        this.filters = state.filters && typeof state.filters === 'object' ? {...state.filters} : {};
        this._applyTransform();
    }

    setFilters(tier, subtype) {
        this.filters[this.selectedDocument] = {tier, subtype};
        this.render();
        this.resetView();
    }

    render() {
        this.index = buildGraphIndex(this.snapshot, this.options.getValue);
        const entries = filterEntries(this.index.records.values(), this.selectedDocument,
            this.filters[this.selectedDocument], this.options.getValue);
        const {tier, subtype} = entries;
        this.filters[this.selectedDocument] = {tier, subtype};
        this.options.onFilterChange?.(entries);
        this.forest = buildForest(this.index, entries.roots, this.expanded);
        const visible = new Set();
        const visit = node => {
            visible.add(node.key);
            let card = this.cards.get(node.key);
            if (!card) {
                card = this._createCard(node);
                this.cards.set(node.key, card);
                this.nodes.append(card.element);
                this.resizeObserver.observe(card.element);
            }
            this._updateCard(card, node);
            if (this.scrollPositions.has(node.key)) {
                const position = this.scrollPositions.get(node.key);
                card.body.scrollTop = position.fields;
                card.footer.scrollTop = position.relations;
                this.scrollPositions.delete(node.key);
            }
            for (const child of node.children) visit(child);
        };
        for (const root of this.forest) visit(root);
        for (const [key, card] of this.cards) {
            if (visible.has(key)) continue;
            this.resizeObserver.unobserve(card.element);
            card.form?.destroy?.();
            card.element.remove();
            this.cards.delete(key);
        }
        this.empty.hidden = this.forest.length > 0;
        if (this.selectedDocument && !this.forest.length) {
            this.empty.firstElementChild.textContent = entries.total ? 'No matching entries' : 'No entries yet';
            this.empty.lastElementChild.textContent = entries.total ? 'Change or clear the filters to see more entries.'
                : 'Create an entry, then hit Refresh to see it on the board.';
        }
        this._layout();
    }

    refreshRecord(_id) {
        this.render();
    }

    _createCard(node) {
        const card = element('article', 'graph-node');
        card.style.width = `${NODE_WIDTH}px`;
        card.dataset.recordId = recordId(node.record.id);
        const header = element('header', 'graph-node-header');
        const kind = element('div', 'graph-node-kind', node.record.kind.replaceAll('_', ' '));
        const title = element('h3', 'graph-node-title');
        const identity = element('div', 'graph-node-identity');
        const badges = element('div', 'graph-node-badges');
        const summary = element('div', 'graph-node-summary');
        summary.append(kind, title, identity, badges);
        const actions = element('div', 'graph-node-actions');
        header.append(summary, actions);
        const body = element('div', 'graph-node-fields');
        body.tabIndex = 0;
        body.setAttribute('aria-label', 'Entry values');
        const footer = element('footer', 'graph-node-relations');
        card.append(header, body, footer);
        const result = {element: card, title, identity, badges, body, footer, form: null, valueJson: null, node};
        if (!node.cycle && this.options.onExpandEditor) {
            const expand = element('button', 'graph-node-expand', 'Expand');
            expand.type = 'button';
            expand.title = 'Expand editor';
            expand.setAttribute('aria-label', 'Expand editor');
            expand.setAttribute('aria-haspopup', 'dialog');
            expand.addEventListener('click', () => this.options.onExpandEditor(result.node.record, body, result.form));
            actions.append(expand);
        }
        if (this.options.onCreateFrom && this.options.canCreateFrom?.(node.record)) {
            const create = element('button', 'graph-node-create', '+');
            create.type = 'button';
            create.title = 'Create from this entry';
            create.setAttribute('aria-label', 'Create from this entry');
            create.addEventListener('click', () => this.options.onCreateFrom(result.node.record));
            actions.append(create);
        }
        if (node.cycle) {
            card.classList.add('graph-node-cycle');
            const message = element('p', 'graph-cycle-message', 'This entry already appears higher in this branch.');
            const focus = element('button', 'graph-cycle-focus', 'Focus earlier entry');
            focus.type = 'button';
            focus.addEventListener('click', () => this.focusOccurrence(result.node.ancestorKey));
            body.append(message, focus);
        } else if (this.options.renderFields) {
            result.form = this.options.renderFields(body, {...node.record, value: ownValue(node.record, this.options.getValue)});
        } else {
            body.append(element('pre', 'graph-value-fallback', JSON.stringify(node.record.value, null, 2)));
        }
        return result;
    }

    _updateCard(card, node) {
        card.node = node;
        const value = ownValue(node.record, this.options.getValue);
        const currentKey = value?.[node.record.key_field] || node.record.key;
        card.title.textContent = displayName(node.record, value);
        card.identity.textContent = currentKey;
        card.element.setAttribute('aria-label', `${node.record.kind}: ${card.title.textContent}`);
        card.element.classList.toggle('has-draft', Boolean(this.options.isDraft?.(node.record.id)));
        card.badges.replaceChildren();
        if (this.options.isDraft?.(node.record.id)) card.badges.append(element('span', 'graph-draft-badge', 'Draft'));
        if (node.incoming?.reverse) card.badges.append(element('span', 'graph-reverse-badge',
            value.AdditionalOutputs?.length ? 'Manual recipe' : 'Producing recipe'));
        if (node.cycle) card.badges.append(element('span', 'graph-cycle-badge', 'Loop'));
        const valueJson = JSON.stringify(value);
        if (card.valueJson !== valueJson && !card.body.contains(document.activeElement)) card.form?.setValue?.(value);
        else card.form?.refreshRelations?.();
        card.valueJson = valueJson;
        card.footer.replaceChildren();
        if (node.cycle) return;
        const edges = this.index.edges.get(recordId(node.record.id)) || [];
        if (!edges.length) {
            card.footer.append(element('span', 'graph-no-relations', 'No relationships'));
            return;
        }
        card.footer.append(element('div', 'graph-relations-heading', `Relationships · ${edges.length}`));
        for (const edge of edges) {
            const target = this.index.records.get(edge.targetId);
            const key = expansionKey(node.path, edge);
            const open = this.expanded.has(key);
            const button = element('button', `graph-relation${edge.reverse ? ' is-reverse' : ''}`);
            button.type = 'button';
            button.dataset.expansionKey = key;
            button.setAttribute('aria-expanded', String(open));
            const label = element('span', 'graph-relation-label', edge.label);
            const name = displayName(target, ownValue(target, this.options.getValue));
            const destination = element('span', 'graph-relation-target', name);
            const toggle = element('span', 'graph-relation-toggle', open ? '−' : '+');
            toggle.setAttribute('aria-hidden', 'true');
            button.setAttribute('aria-label', `${open ? 'Collapse' : 'Expand'} ${edge.label}: ${name}`);
            button.append(label, destination, toggle);
            button.addEventListener('click', () => {
                if (this.expanded.has(key)) this.expanded.delete(key);
                else this.expanded.add(key);
                this.render();
                this._changed();
            });
            card.footer.append(button);
        }
    }

    scheduleLayout() {
        if (this.layoutFrame) return;
        this.layoutFrame = requestAnimationFrame(() => {
            this.layoutFrame = null;
            this._layout();
        });
    }

    _layout() {
        const heights = new Map();
        for (const [key, card] of this.cards) heights.set(key, card.element.offsetHeight || 200);
        this.layout = layoutForest(this.forest, heights);
        for (const [key, position] of this.layout.positions) {
            const card = this.cards.get(key);
            card.element.style.transform = `translate(${position.x}px, ${position.y}px)`;
        }
        this.scene.style.width = `${Math.max(1, this.layout.width)}px`;
        this.scene.style.height = `${Math.max(1, this.layout.height)}px`;
        this.lines.setAttribute('width', String(Math.max(1, this.layout.width)));
        this.lines.setAttribute('height', String(Math.max(1, this.layout.height)));
        this.lines.replaceChildren();
        const draw = parent => {
            const start = this.layout.positions.get(parent.key);
            for (const child of parent.children) {
                const end = this.layout.positions.get(child.key);
                const fromX = start.x + start.width / 2;
                const fromY = start.y + start.height;
                const toX = end.x + end.width / 2;
                const toY = end.y;
                const bend = Math.max(44, (toY - fromY) / 2);
                const line = document.createElementNS('http://www.w3.org/2000/svg', 'path');
                line.setAttribute('d', `M ${fromX} ${fromY} C ${fromX} ${fromY + bend}, ${toX} ${toY - bend}, ${toX} ${toY}`);
                if (child.incoming.reverse) line.classList.add('is-reverse');
                if (child.cycle) line.classList.add('is-cycle');
                this.lines.append(line);
                draw(child);
            }
        };
        for (const root of this.forest) draw(root);
        this._applyTransform();
    }

    _applyTransform() {
        this.scene.style.transform = `translate(${this.pan.x}px, ${this.pan.y}px) scale(${this.zoom})`;
        const grid = 28 * this.zoom;
        this.container.style.backgroundSize = `${grid}px ${grid}px`;
        this.container.style.backgroundPosition = `${this.pan.x}px ${this.pan.y}px`;
    }

    _changed() {
        if (this.selectedDocument) this.views[this.selectedDocument] = {pan: {...this.pan}, zoom: this.zoom};
        this.options.onStateChange?.(this.getState());
    }

    zoomBy(factor, point = null) {
        const next = Math.max(MIN_ZOOM, Math.min(MAX_ZOOM, this.zoom * factor));
        const anchor = point || {x: this.container.clientWidth / 2, y: this.container.clientHeight / 2};
        this.pan.x = anchor.x - (anchor.x - this.pan.x) * next / this.zoom;
        this.pan.y = anchor.y - (anchor.y - this.pan.y) * next / this.zoom;
        this.zoom = next;
        this._applyTransform();
        this._changed();
    }

    resetView() {
        this.pan = {x: 40, y: 48};
        this.zoom = 0.85;
        this._applyTransform();
        this._changed();
    }

    fit() {
        if (!this.layout?.positions.size) return;
        this.zoom = Math.max(MIN_ZOOM, Math.min(1, (this.container.clientWidth - 80) / this.layout.width,
            (this.container.clientHeight - 80) / this.layout.height));
        this.pan = {x: (this.container.clientWidth - this.layout.width * this.zoom) / 2,
            y: Math.max(32, (this.container.clientHeight - this.layout.height * this.zoom) / 2)};
        this._applyTransform();
        this._changed();
    }

    focusOccurrence(key) {
        const position = this.layout?.positions.get(key);
        if (!position) return;
        this.pan = {x: this.container.clientWidth / 2 - (position.x + position.width / 2) * this.zoom,
            y: 48 - position.y * this.zoom};
        this._applyTransform();
        const card = this.cards.get(key).element;
        card.classList.add('is-highlighted');
        setTimeout(() => card.classList.remove('is-highlighted'), 1400);
        this._changed();
    }

    _bindNavigation() {
        const signal = this.abort.signal;
        let drag = null;
        let space = false;
        const input = target => target.closest('input, textarea, select, [contenteditable=true]');
        this.container.addEventListener('pointerdown', event => {
            if (event.button !== 1 && !(event.button === 0 && (space || !event.target.closest('.graph-node')))) return;
            if (input(event.target) && event.button !== 1) return;
            event.preventDefault();
            this.container.focus({preventScroll: true});
            drag = {x: event.clientX, y: event.clientY, pan: {...this.pan}, pointerId: event.pointerId};
            this.container.setPointerCapture(event.pointerId);
            this.container.classList.add('is-panning');
        }, {signal});
        this.container.addEventListener('pointermove', event => {
            if (!drag || drag.pointerId !== event.pointerId) return;
            this.pan = {x: drag.pan.x + event.clientX - drag.x, y: drag.pan.y + event.clientY - drag.y};
            this._applyTransform();
        }, {signal});
        const finish = event => {
            if (!drag || drag.pointerId !== event.pointerId) return;
            drag = null;
            this.container.classList.remove('is-panning');
            if (this.container.hasPointerCapture(event.pointerId)) this.container.releasePointerCapture(event.pointerId);
            this._changed();
        };
        this.container.addEventListener('pointerup', finish, {signal});
        this.container.addEventListener('pointercancel', finish, {signal});
        this.container.addEventListener('wheel', event => {
            if (event.target.closest('.graph-node-fields, .graph-node-relations') && !event.ctrlKey) return;
            if (input(event.target) && !event.ctrlKey) return;
            event.preventDefault();
            const box = this.container.getBoundingClientRect();
            this.zoomBy(Math.exp(-event.deltaY * 0.0015), {x: event.clientX - box.left, y: event.clientY - box.top});
        }, {signal, passive: false});
        this.container.addEventListener('keydown', event => {
            if (input(event.target) || event.target.closest('button')) return;
            if (event.code === 'Space') { space = true; event.preventDefault(); }
            else if (event.key === '+' || event.key === '=') { this.zoomBy(1.2); event.preventDefault(); }
            else if (event.key === '-') { this.zoomBy(1 / 1.2); event.preventDefault(); }
            else if (event.key === '0') { this.resetView(); event.preventDefault(); }
            else if (['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown'].includes(event.key)) {
                if (event.key === 'ArrowLeft') this.pan.x += 64;
                if (event.key === 'ArrowRight') this.pan.x -= 64;
                if (event.key === 'ArrowUp') this.pan.y += 64;
                if (event.key === 'ArrowDown') this.pan.y -= 64;
                this._applyTransform(); this._changed(); event.preventDefault();
            }
        }, {signal});
        this.container.addEventListener('keyup', event => { if (event.code === 'Space') space = false; }, {signal});
        this.container.addEventListener('blur', () => { space = false; }, {signal});
    }

    destroy() {
        this.abort.abort();
        this.resizeObserver.disconnect();
        if (this.layoutFrame) cancelAnimationFrame(this.layoutFrame);
        for (const card of this.cards.values()) card.form?.destroy?.();
        this.cards.clear();
        this.container.replaceChildren();
    }
}
