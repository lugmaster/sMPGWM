import {
    allowsProperty, defaultValue, effectiveSchema, effectVariants, fieldType, mergeSchemas, resolveSchema,
    schemaAtPointer, validateDocument, variantIndex, variantLabel, variantValue,
} from './schema.js';
import {syncWeaponGroups, weaponGroups} from './equipment.js';
import {effectiveTexture, previewTexture, texturePicker} from './drop-textures.js';

export {defaultValue, schemaAtPointer, validateDocument};

const copy = value => value === undefined ? undefined : structuredClone(value);
const pointerKey = path => '/' + path.map(part => String(part).replaceAll('~', '~0').replaceAll('/', '~1')).join('/');
const safeKey = key => key && !['__proto__', 'constructor', 'prototype'].includes(key);
const magazineFields = ['AmmoCapacity', 'ReloadDuration'];
const complexEngineFields = ['EngineIdleId', 'EngineAcceleratingId', 'EngineAfterburnerId'];
const targetFields = ['Targets', 'AffectedTargets'];
let formSequence = 0;

function element(tag, className, text) {
    const node = document.createElement(tag);
    if (className) node.className = className;
    if (text !== undefined) node.textContent = text;
    return node;
}

function button(text, action, className = '') {
    const node = element('button', `schema-button ${className}`, text);
    node.type = 'button';
    node.addEventListener('click', action);
    return node;
}

function get(value, path) {
    for (const part of path) value = value?.[part];
    return value;
}

export function createForm(container, {
    schema, rootSchema = schema, value, onChange = () => {}, relationOptions = () => null,
    pathPrefix = [], compact = false, textures, defaultTexture, itemKind,
}) {
    let data = copy(value === undefined ? defaultValue(schema, rootSchema) : value);
    let destroyed = false;
    let controls = new Map();
    const liveChoices = [];
    let showErrors = false;
    const enemyWeapon = pathPrefix[0] === 'Enemies' && schema.properties?.Weapon;
    const weaponItem = pathPrefix[0] === 'Items' && schema.properties?.DeliveryType;
    const loadout = pathPrefix[0] === 'Loadouts';
    const category = pathPrefix[0] === 'Categories' && schema.properties?.ItemKind;
    const sharedTexture = pathPrefix[0] === 'DefaultDropTexturePath';
    const consumable = pathPrefix[0] === 'Items' && schema.properties?.EffectColor;
    let inherited, textureCount;
    const effects = pathPrefix[0] === 'EffectDefinitions' && effectVariants(schema, rootSchema);
    const equipmentField = path => loadout && path[0] === 'Equipment' && path.length === 3
        && (path[2] === 'Slot' || path[2] === 'ItemId');
    const instanceId = `schema-form-${++formSequence}`;
    const host = element('div', `schema-form${compact ? ' schema-form--compact' : ''}`);
    const fields = element('div', 'schema-form-fields');
    let filter = '';
    const empty = element('p', 'schema-empty', 'No matching fields. Clear the filter to see all fields.');
    empty.hidden = true;
    const errorBox = element('div', 'schema-errors');
    errorBox.setAttribute('role', 'status');
    host.append(fields, empty, errorBox);
    container.replaceChildren(host);

    function filterFields(query) {
        if (!query && !filter) return;
        const normalize = text => text.toLowerCase().replace(/[\s_/-]+/g, '');
        filter = normalize(query);
        let matched = false;
        for (const row of fields.querySelectorAll('.schema-add-row')) {
            const select = row.querySelector('select');
            if (!select) {
                row.hidden = Boolean(filter);
                continue;
            }
            let first;
            for (const option of select.options) {
                option.hidden = !normalize(option.value).includes(filter);
                if (!option.hidden) first ??= option;
            }
            row.hidden = !first;
            if (first) {
                matched = true;
                if (select.selectedOptions[0]?.hidden) select.value = first.value;
            }
        }
        // Visit children first so matching nested fields keep their parent sections.
        const labels = fields.querySelectorAll('.schema-label');
        for (let i = labels.length - 1; i >= 0; i--) {
            const label = labels[i];
            const field = label.closest('.schema-field');
            const path = label.htmlFor.slice(instanceId.length);
            field.hidden = Boolean(filter) && !normalize(path).includes(filter)
                && !normalize(label.textContent).includes(filter)
                && !field.querySelector('.schema-field:not([hidden]), .schema-add-row:not([hidden])');
            if (!field.hidden) matched = true;
        }
        empty.hidden = !filter || matched;
        fields.hidden = !empty.hidden;
    }

    function assign(path, replacement, rerender = false) {
        if (path.length === 0) data = replacement;
        else {
            let parent = data;
            for (const part of path.slice(0, -1)) parent = parent[part];
            const previous = parent[path.at(-1)];
            parent[path.at(-1)] = replacement;
            if (equipmentField(path) && path[2] === 'Slot') {
                const choices = relationOptions(pathPrefix.concat('Equipment', path[1], 'ItemId'), data);
                if (parent.ItemId && choices && !choices.some(option => option.value === parent.ItemId)) {
                    parent.ItemId = '';
                    delete parent.RuntimeIds;
                }
                syncWeaponGroups(data, previous, replacement);
            }
            if (equipmentField(path) && path[2] === 'ItemId') {
                for (const field of weaponGroups) {
                    if (data[field].length < 2 || !data[field].includes(parent.Slot)) continue;
                    const choices = relationOptions(pathPrefix.concat(field), data);
                    if (choices?.some(option => option.incompatible))
                        data[field] = data[field].filter(slot => slot !== parent.Slot);
                }
            }
            if (path.at(-2) === 'StackingPolicy' && path.at(-1) === 'Mode' && replacement !== 'IndependentStacks')
                delete parent.MaxStacks;
            if (path.at(-1) === 'EngineMode' && replacement === 'simple') {
                for (const key of complexEngineFields) delete parent[key];
            }
            if (path.at(-1) === 'DeliveryType') {
                if (replacement === 'Projectile' && weaponItem && parent === data) delete parent.Range;
                if (replacement === 'HitScan') {
                    delete parent.ProjectileId;
                    delete parent.AffectedTargets;
                }
            }
            if (category && parent === data && path[0] === 'ItemKind' && replacement === 'turret') {
                for (const key of ['EquipmentCategoryId', 'TabCategoryId', 'CanStack', 'StackLimit']) delete parent[key];
            }
            if (path.at(-1) === 'CategoryId' && parent === data && consumable) {
                if (itemKind(replacement) === 'kit') {
                    delete parent.Targets;
                    delete parent.AffectedTargets;
                } else if (itemKind(replacement) === 'drone') {
                    parent.Targets ??= defaultValue(schema.properties.Targets, rootSchema);
                }
            }
            if (enemyWeapon && parent === data.Weapon && path.at(-1) === 'SupplyMode') {
                const active = effectiveSchema(enemyWeapon, parent, rootSchema);
                for (const key of magazineFields) {
                    if (replacement === 'Energy') delete parent[key];
                    else parent[key] = defaultValue(active.properties[key], rootSchema);
                }
            }
        }
        if (rerender) render();
        updateValidation(false);
        onChange(copy(data));
    }

    function remove(path) {
        const parent = get(data, path.slice(0, -1));
        if (Array.isArray(parent)) parent.splice(path.at(-1), 1);
        else delete parent[path.at(-1)];
        if (loadout && parent === data.Equipment) syncWeaponGroups(data);
        render();
        updateValidation(false);
        onChange(copy(data));
    }

    function watchCondition(control, path) {
        if (path.length !== 1) return;
        const key = path[0];
        for (const rule of [schema, ...schema.allOf ?? []]) {
            if (!rule.if?.properties?.[key]) continue;
            const initial = validateDocument(rule.if, data, rootSchema).valid;
            control.addEventListener('change', () => {
                if (initial === validateDocument(rule.if, data, rootSchema).valid) return;
                const active = effectiveSchema(schema, data, rootSchema);
                for (const name of Object.keys(data)) {
                    if (!allowsProperty(active, {}, name, rootSchema)) {
                        delete data[name];
                        continue;
                    }
                    const field = resolveSchema(active.properties[name], rootSchema);
                    if (Object.hasOwn(field, 'const') || field.type === 'null' ||
                        (data[name] === null && field.type === 'string')) {
                        data[name] = defaultValue(field, rootSchema);
                    }
                }
                assign([], data, true);
            });
        }
    }

    function updateValidation(reveal) {
        if (reveal) showErrors = true;
        const result = validateDocument(schema, data, rootSchema);
        for (const [path, control] of controls) {
            control.setCustomValidity('');
            control.removeAttribute('aria-invalid');
            if (control.tagName === 'SELECT' && control.value === 'missing') {
                result.valid = false;
                result.errors.push({path, message: 'Choose an available reference or remove this field.'});
            }
        }
        for (const error of result.errors) {
            const control = controls.get(error.path);
            if (control) {
                control.setCustomValidity(error.message);
                if (showErrors) control.setAttribute('aria-invalid', 'true');
            }
        }
        errorBox.replaceChildren();
        errorBox.hidden = result.valid || !showErrors;
        if (showErrors && !result.valid) {
            errorBox.append(element('strong', '', 'Check these values'));
            const list = element('ul');
            for (const error of result.errors.slice(0, 8)) {
                list.append(element('li', '', `${error.path || 'Entry'}: ${error.message}`));
            }
            if (result.errors.length > 8) list.append(element('li', '', `${result.errors.length - 8} more validation messages`));
            errorBox.append(list);
        }
        host.dataset.valid = String(result.valid);
        return result;
    }

    function labelFor(label, path, required, description) {
        const row = element('div', 'schema-label-row');
        const labelNode = element('label', 'schema-label', label);
        labelNode.htmlFor = instanceId + pointerKey(path);
        if (description) labelNode.title = description;
        if (required) {
            const marker = element('span', 'schema-required', ' *');
            marker.setAttribute('aria-label', 'required');
            labelNode.append(marker);
        }
        row.append(labelNode);
        return row;
    }

    function register(control, path) {
        control.id = instanceId + pointerKey(path);
        control.dataset.path = JSON.stringify(pathPrefix.concat(path));
        controls.set(path.length ? pointerKey(path) : '', control);
    }

    function nullableSwitch(wrapper, resolved, current, path) {
        if (!Array.isArray(resolved.type) || !resolved.type.includes('null')) return false;
        const row = element('label', 'schema-null-toggle');
        const checkbox = element('input');
        checkbox.type = 'checkbox';
        checkbox.checked = current === null;
        checkbox.addEventListener('change', () => assign(path,
            checkbox.checked ? null : defaultValue({...resolved, type: resolved.type.filter(type => type !== 'null')}, rootSchema), true));
        const runtimeSlot = path.at(-2) === 'RuntimeIds';
        row.append(checkbox, document.createTextNode(runtimeSlot ? 'Empty slot' : 'Null'));
        wrapper.append(row);
        return current === null;
    }

    function renderNode(parent, fieldSchema, path, label, required = false, removable = false) {
        const current = get(data, path);
        const resolved = effectiveSchema(fieldSchema, current, rootSchema);
        const wrapper = element('div', 'schema-field');
        const pickup = sharedTexture || (category && label === 'DropTexturePath');
        const title = sharedTexture ? 'Default pickup sprite' : pickup ? 'Pickup sprite' : resolved.title ?? label;
        const labelRow = labelFor(title, path, required, resolved.description);
        if (pickup) {
            const fallback = sharedTexture ? null : path.length === 1 ? inherited : effectiveTexture(inherited, data);
            wrapper.append(labelRow);
            const select = texturePicker(wrapper, textures, current, fallback,
                value => value ? assign(path, value, true) : remove(path));
            register(select, path);
            parent.append(wrapper);
            return;
        }
        if (removable) labelRow.append(button('Remove', () => remove(path), 'schema-remove'));
        wrapper.append(labelRow);
        parent.append(wrapper);

        const variants = resolved.oneOf ?? resolved.anyOf;
        if (variants) {
            const {oneOf, anyOf, ...base} = resolved;
            function variantFields(index) {
                const fields = mergeSchemas(base, effectiveSchema(variants[index], current, rootSchema));
                if (pathPrefix[0] === 'WeaponPresentations' && !path.length) {
                    const unused = fields.required.includes('Projectile') ? 'Tracer' : 'Projectile';
                    delete fields.properties[unused];
                    for (const [key, dependencies] of Object.entries(fields.dependencies)) {
                        if (dependencies.includes(unused)) delete fields.properties[key];
                    }
                }
                return fields;
            }
            const selected = variantIndex(variants, current, rootSchema);
            const select = element('select', 'schema-input schema-variant');
            select.setAttribute('aria-label', `${label} variant`);
            variants.forEach((variant, index) => {
                const option = element('option', '', variantLabel(variant, rootSchema, index));
                option.value = String(index);
                select.append(option);
            });
            select.value = String(selected);
            select.addEventListener('change', () => {
                const chosen = variantFields(Number(select.value));
                assign(path, variantValue(chosen, current, rootSchema), true);
            });
            wrapper.append(select);
            renderValue(wrapper, variantFields(selected), path, label);
            return;
        }
        renderValue(wrapper, resolved, path, label);
    }

    function choiceInput(path, choices, reference, resolved) {
        const control = element('select', 'schema-input');
        const placeholder = element('option', '', reference ? 'Choose reference…' : 'Choose value…');
        placeholder.value = '';
        placeholder.disabled = true;
        const equipment = reference && equipmentField(path);
        if (equipment && path[2] === 'Slot') placeholder.textContent = 'Choose slot…';
        if (equipment && path[2] === 'ItemId' && !data.Equipment[path[1]].Slot) {
            placeholder.textContent = 'Choose a slot first…';
            control.disabled = true;
        }

        let items, missing;
        function refresh() {
            const current = get(data, path);
            let selected = '';
            if (items?.length !== choices.length) {
                items = choices.map((_, index) => new Option('', String(index)));
                control.replaceChildren(placeholder, ...items);
            }
            choices.forEach((choice, index) => {
                const item = items[index];
                const label = choice.label;
                if (item.textContent !== label) item.textContent = label;
                if (Object.is(choice.value, current)) selected = item.value;
            });
            if (selected === '' && current !== undefined && current !== '') {
                missing ??= new Option('', 'missing');
                missing.disabled = true;
                missing.textContent = `${String(current)} (unavailable)`;
                control.append(missing);
                selected = 'missing';
            } else {
                missing?.remove();
            }
            if (control.value !== selected) control.value = selected;
        }
        refresh();
        if (pathPrefix[0] === 'SpawningDefinitions' && path.at(-1) === 'ShipId') liveChoices.push(refresh);
        if (equipment || reference && (category || path.at(-1) === 'CategoryId')) liveChoices.push(() => {
            const next = relationOptions(pathPrefix.concat(path), data);
            if (next.length === choices.length && next.every((option, i) =>
                option.value === choices[i].value && option.label === choices[i].label)) return;
            choices = next.filter(option => validateDocument(resolved, option.value, rootSchema).valid);
            refresh();
        });
        control.addEventListener('change', () => {
            const option = choices[Number(control.value)];
            if (option) assign(path, copy(option.value), true);
        });
        return control;
    }

    function renderValue(wrapper, resolved, path, label) {
        const current = get(data, path);
        if (resolved.type === 'null' || nullableSwitch(wrapper, resolved, current, path)) {
            if (path.at(-2) !== 'RuntimeIds') wrapper.append(element('span', 'schema-null-value', 'null'));
            return;
        }
        const type = fieldType(resolved, current);
        if (type === 'object') { renderObject(wrapper, resolved, path); return; }
        if (type === 'array') { renderArray(wrapper, resolved, path); return; }

        const relation = relationOptions(pathPrefix.concat(path), data) ?? null;
        const choices = relation !== null
            ? relation.filter(option => validateDocument(resolved, option.value, rootSchema).valid)
            : resolved.enum?.map(option => ({value: option, label: String(option)}));
        let control;
        if (effects && path.length === 1 && path[0] === 'Kind') {
            control = element('select', 'schema-input');
            for (const kind of effects.keys()) control.add(new Option(kind, kind));
            control.value = current;
            control.addEventListener('change', () => assign([], variantValue(effects.get(control.value), data, rootSchema), true));
        } else if (Object.hasOwn(resolved, 'const')) {
            control = element('input', 'schema-input schema-constant');
            control.type = 'text';
            control.value = current === undefined ? String(resolved.const) : String(current);
            control.readOnly = true;
            control.title = 'Fixed by the schema';
        } else if (choices) {
            control = choiceInput(path, choices, relation !== null, resolved);
        } else if (type === 'boolean') {
            control = element('select', 'schema-input');
            for (const value of [true, false]) {
                const option = element('option', '', value ? 'True' : 'False');
                option.value = String(value);
                control.append(option);
            }
            control.value = String(current ?? false);
            control.addEventListener('change', () => assign(path, control.value === 'true', true));
        } else if (type === 'number' || type === 'integer') {
            control = element('input', 'schema-input');
            control.type = 'number';
            control.step = resolved.multipleOf ?? (type === 'integer' ? '1' : 'any');
            const integer = type === 'integer';
            const min = Math.max(resolved.minimum ?? -Infinity, resolved.exclusiveMinimum ?? -Infinity);
            const max = Math.min(resolved.maximum ?? Infinity, resolved.exclusiveMaximum ?? Infinity);
            if (integer) {
                control.min = String(Math.max(Number.MIN_SAFE_INTEGER,
                    min === resolved.exclusiveMinimum ? Math.floor(min) + 1 : Math.ceil(min)));
                control.max = String(Math.min(Number.MAX_SAFE_INTEGER,
                    max === resolved.exclusiveMaximum ? Math.ceil(max) - 1 : Math.floor(max)));
            } else {
                if (Number.isFinite(min)) control.min = String(min);
                if (Number.isFinite(max)) control.max = String(max);
                if (min === resolved.exclusiveMinimum) control.title = `Must be greater than ${min}`;
                if (max === resolved.exclusiveMaximum) control.title += ` Must be less than ${max}`;
            }
            control.value = current === undefined || current === null ? '' : String(current);
            control.addEventListener('input', () => {
                const number = control.valueAsNumber;
                const validNumber = Number.isFinite(number) && (type !== 'integer' || Number.isSafeInteger(number));
                assign(path, validNumber ? number : control.value);
            });
        } else {
            control = element(label === 'Description' || (typeof current === 'string' && current.includes('\n')) ? 'textarea' : 'input', 'schema-input');
            if (control.tagName === 'INPUT') control.type = 'text';
            if (control.tagName === 'TEXTAREA') control.rows = compact ? 2 : 3;
            control.value = current === undefined || current === null ? '' : String(current);
            if (resolved.minLength !== undefined) control.minLength = resolved.minLength;
            if (resolved.maxLength !== undefined) control.maxLength = resolved.maxLength;
            control.addEventListener('input', () => assign(path, control.value));
        }
        if (control.tagName === 'INPUT' && !control.readOnly) watchCondition(control, path);
        register(control, path);
        control.addEventListener('blur', () => updateValidation(true));
        wrapper.append(control);
        if (!compact && resolved.description) wrapper.append(element('p', 'schema-hint', resolved.description));
    }

    function renderObject(wrapper, resolved, path) {
        const current = get(data, path);
        if (!current || typeof current !== 'object' || Array.isArray(current)) {
            wrapper.append(button('Set object', () => assign(path, defaultValue({...resolved, type: 'object'}, rootSchema), true)));
            return;
        }
        const body = element('div', 'schema-object');
        wrapper.append(body);
        const properties = resolved.properties ?? {};
        const required = new Set(resolved.required ?? []);
        const kind = consumable && !path.length && itemKind(current.CategoryId);
        if (kind === 'drone') required.add('Targets');
        const hideMagazine = enemyWeapon && current === data.Weapon && current.SupplyMode === 'Energy';
        const names = Object.keys(properties).filter(key => Object.hasOwn(current, key) || required.has(key)
            || category && key === 'DropTexturePath');
        for (const key of Object.keys(current)) if (!names.includes(key)) names.push(key);
        if (effects && !path.length) {
            body.classList.add('schema-effect');
            const order = key => key === 'Kind' ? 0 : key === 'Description' ? 2 : 1;
            names.sort((a, b) => order(a) - order(b));
        } else if (!path.length) {
            const nested = key => current[key] != null && typeof current[key] === 'object';
            names.sort((a, b) => nested(a) - nested(b));
        }
        for (const key of names) {
            if (hideMagazine && magazineFields.includes(key)) continue;
            const field = resolved.const && Object.hasOwn(resolved.const, key) ? {const: resolved.const[key]}
                : properties[key] ?? (typeof resolved.additionalProperties === 'object' ? resolved.additionalProperties : {});
            renderNode(body, field, path.concat(key), key, required.has(key), !required.has(key));
        }
        if (category && path.at(-2) === 'Members') {
            const preview = element('div', 'drop-member');
            const refresh = () => {
                preview.replaceChildren();
                previewTexture(preview, effectiveTexture(inherited, data, data.DropGroups[path[1]]), current.Tint);
                preview.append(element('span', 'schema-hint', current.Tint ? 'Tinted' : 'Original colors'));
            };
            refresh();
            body.addEventListener('input', refresh);
            body.prepend(preview);
        }
        if (category && path.length === 2 && current.Members.some(member => member.Tint)) {
            body.insertBefore(button('Clear group tints', () => {
                for (const member of current.Members) delete member.Tint;
                assign(path, current, true);
            }, 'drop-clear-tints'), body.lastChild);
        }
        const missing = Object.keys(properties).filter(key => !Object.hasOwn(current, key) && !required.has(key)
            && !(category && key === 'DropTexturePath')
            && !(kind === 'kit' && targetFields.includes(key))
            && allowsProperty(resolved, current, key, rootSchema)
            && !(hideMagazine && magazineFields.includes(key))
            && relationOptions(pathPrefix.concat(path, key), data)?.length !== 0);
        if (missing.length) {
            const row = element('div', 'schema-add-row');
            const select = element('select', 'schema-input');
            select.setAttribute('aria-label', 'Optional field');
            for (const key of missing) {
                const option = element('option', '', key);
                option.value = key;
                select.append(option);
            }
            row.append(select, button('Add field', () => assign(path.concat(select.value), defaultValue(properties[select.value], rootSchema), true)));
            body.append(row);
        }
        if (resolved.additionalProperties !== false && (typeof resolved.additionalProperties === 'object' || Object.keys(properties).length === 0)) {
            const row = element('div', 'schema-add-row');
            const keyInput = element('input', 'schema-input');
            keyInput.placeholder = 'New property name';
            keyInput.setAttribute('aria-label', 'New property name');
            row.append(keyInput, button('Add property', () => {
                const key = keyInput.value.trim();
                if (!safeKey(key) || Object.hasOwn(current, key)) {
                    keyInput.setCustomValidity('Enter a unique property name');
                    keyInput.reportValidity();
                    return;
                }
                assign(path.concat(key), defaultValue(resolved.additionalProperties || {type: 'string'}, rootSchema), true);
            }));
            body.append(row);
        }
        if (!names.length) body.append(element('span', 'schema-empty', 'No fields set'));
    }

    function renderArray(wrapper, resolved, path) {
        const current = get(data, path);
        if (!Array.isArray(current)) {
            wrapper.append(button('Set list', () => assign(path, defaultValue({...resolved, type: 'array'}, rootSchema), true)));
            return;
        }
        const categories = targetFields.includes(path.at(-1)) && resolveSchema(resolved.items, rootSchema).enum;
        const weaponGroup = loadout && weaponGroups.includes(path[0]);
        let choices;
        if (weaponGroup) choices = relationOptions(pathPrefix.concat(path), data);
        else if (categories && current.every(value => categories.includes(value)))
            choices = categories.map(value => ({value, label: value}));
        if (choices) {
            const group = element('div', 'schema-targets');
            group.setAttribute('role', 'group');
            group.setAttribute('aria-label', path.at(-1));
            if (!choices.length) group.append(element('span', 'schema-empty', 'Equip a weapon to assign it here.'));
            for (const option of choices) {
                const key = option.value;
                const label = element('label');
                const choice = element('input');
                choice.type = 'checkbox';
                choice.checked = current.includes(key);
                choice.disabled = choices.length === 1 && resolved.minItems === 1;
                register(choice, path.concat(key));
                choice.addEventListener('change', () => {
                    const selected = get(data, path);
                    assign(path, choice.checked ? [...selected, key] : selected.filter(value => value !== key), weaponGroup);
                });
                const text = document.createTextNode(option.label);
                if (weaponGroup) {
                    const refresh = () => {
                        choice.disabled = !choice.checked && option.incompatible;
                        label.title = option.incompatible ? 'Pair light or medium weapons of the same archetype.' : '';
                        if (text.data !== option.label) text.data = option.label;
                    };
                    refresh();
                    liveChoices.push(refresh);
                }
                label.append(choice, text);
                group.append(label);
            }
            wrapper.append(group);
            return;
        }
        const body = element('div', 'schema-array');
        if (category && path.at(-1) === 'Tint') body.classList.add('drop-tint');
        wrapper.append(body);
        for (let index = 0; index < current.length; index++) {
            const itemSchema = Array.isArray(resolved.items) ? resolved.items[index] ?? resolved.additionalItems ?? {} : resolved.items ?? {};
            const runtime = path.at(-1) === 'RuntimeIds';
            const label = runtime ? `Runtime slot ${index + 1}`
                : category && path.at(-1) === 'Tint' ? ['Red', 'Green', 'Blue'][index]
                : category && path.at(-1) === 'DropGroups' ? `Group ${index + 1}`
                : `[${index}]`;
            const removable = current.length > (resolved.minItems ?? 0) && (!runtime || index === current.length - 1);
            renderNode(body, itemSchema, path.concat(index), label, false, removable);
        }
        const maximum = resolved.maxItems ?? (Array.isArray(resolved.items) && resolved.additionalItems === false ? resolved.items.length : Infinity);
        const addButton = button('Add item', () => {
            const itemSchema = Array.isArray(resolved.items) ? resolved.items[current.length] ?? resolved.additionalItems ?? {} : resolved.items ?? {};
            assign(path, [...current, defaultValue(itemSchema, rootSchema)], true);
        });
        addButton.disabled = current.length >= maximum;
        body.append(addButton);
        if (!current.length) body.prepend(element('span', 'schema-empty', 'Empty list'));
    }

    function render() {
        if (destroyed) return;
        if (category) inherited = defaultTexture();
        if (category || sharedTexture) textureCount = textures.length;
        controls = new Map();
        liveChoices.length = 0;
        fields.replaceChildren();
        const active = effects ? effects.get(data.Kind) ?? schema.oneOf[0] : schema;
        const resolved = effectiveSchema(active, data, rootSchema);
        if (fieldType(resolved, data) === 'object' && !resolved.oneOf && !resolved.anyOf) renderObject(fields, resolved, []);
        else renderNode(fields, schema, [], 'Value');
        if (filter) filterFields(filter);
    }

    render();
    updateValidation(false);
    return {
        getValue: () => copy(data),
        filterFields,
        refreshRelations() {
            if ((category || sharedTexture) && textureCount !== textures.length || category && inherited !== defaultTexture()) render();
            for (const refresh of liveChoices) refresh();
        },
        validate: () => updateValidation(true),
        setValue(next) { data = copy(next); render(); updateValidation(false); },
        destroy() { destroyed = true; host.remove(); controls.clear(); },
    };
}
