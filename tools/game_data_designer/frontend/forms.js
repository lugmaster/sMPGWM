import {
    defaultValue, effectiveSchema, fieldType, mergeSchemas, resolveSchema,
    schemaAtPointer, validateDocument, variantIndex, variantLabel,
} from './schema.js';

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
    pathPrefix = [], compact = false, spawnerShip,
}) {
    let data = copy(value === undefined ? defaultValue(schema, rootSchema) : value);
    let destroyed = false;
    let controls = new Map();
    const liveChoices = [];
    let showErrors = false;
    const enemyWeapon = pathPrefix[0] === 'Enemies' && schema.properties?.Weapon;
    const weaponItem = pathPrefix[0] === 'Items' && schema.properties?.DeliveryType;
    const instanceId = `schema-form-${++formSequence}`;
    const host = element('div', `schema-form${compact ? ' schema-form--compact' : ''}`);
    const fields = element('div', 'schema-form-fields');
    const errorBox = element('div', 'schema-errors');
    errorBox.setAttribute('role', 'status');
    host.append(fields, errorBox);
    container.replaceChildren(host);

    function assign(path, replacement, rerender = false) {
        if (path.length === 0) data = replacement;
        else {
            let parent = data;
            for (const part of path.slice(0, -1)) parent = parent[part];
            parent[path.at(-1)] = replacement;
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
            if (path.at(-1) === 'CategoryId' && parent === data && schema.properties?.EffectColor) {
                if (replacement === 'kit') {
                    delete parent.Targets;
                    delete parent.AffectedTargets;
                } else if (replacement === 'drone') {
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
        render();
        updateValidation(false);
        onChange(copy(data));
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
        const labelRow = labelFor(resolved.title ?? label, path, required, resolved.description);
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
                const replacement = defaultValue(chosen, rootSchema);
                if (replacement && typeof replacement === 'object' && !Array.isArray(replacement)) {
                    for (const key of Object.keys(current ?? {})) {
                        if (chosen.properties?.[key] && validateDocument(chosen.properties[key], current[key], rootSchema).valid) {
                            replacement[key] = copy(current[key]);
                        }
                    }
                }
                assign(path, replacement, true);
            });
            wrapper.append(select);
            renderValue(wrapper, variantFields(selected), path, label);
            return;
        }
        renderValue(wrapper, resolved, path, label);
    }

    function choiceInput({choices, value, getValue, reference = true, onChange}) {
        const control = element('select', 'schema-input');
        const placeholder = element('option', '', reference ? 'Choose reference…' : 'Choose value…');
        placeholder.value = '';
        placeholder.disabled = true;
        control.append(placeholder);
        const items = choices.map((_, index) => new Option('', String(index)));
        control.append(...items);

        let missing;
        function refresh() {
            const current = getValue ? getValue() : value;
            let selected = '';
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
        if (getValue) liveChoices.push(refresh);
        control.addEventListener('change', () => {
            const option = choices[Number(control.value)];
            if (option) onChange(copy(option.value));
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
        if (Object.hasOwn(resolved, 'const')) {
            control = element('input', 'schema-input schema-constant');
            control.type = 'text';
            control.value = current === undefined ? String(resolved.const) : String(current);
            control.readOnly = true;
            control.title = 'Fixed by the schema';
        } else if (choices) {
            const ship = pathPrefix[0] === 'AgentSpawners' && label === 'ShipId';
            control = choiceInput({
                choices, value: current, reference: relation !== null,
                getValue: ship ? () => get(data, path) : undefined,
                onChange: value => assign(path, value, true),
            });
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
            if (resolved.minimum !== undefined) control.min = String(resolved.minimum);
            if (resolved.maximum !== undefined) control.max = String(resolved.maximum);
            if (type === 'integer') control.max = String(Math.min(resolved.maximum ?? Number.MAX_SAFE_INTEGER, Number.MAX_SAFE_INTEGER));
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
            if (pathPrefix[0] === 'Types' && path[0] === 'Id' && schema.properties?.ResourceItemId) {
                control.addEventListener('change', () => {
                    const {ResourceItemId, ResourceAmount} = effectiveSchema(schema, data, rootSchema).properties;
                    if ((ResourceItemId.type === 'null') === (data.ResourceItemId === null)) return;
                    if (ResourceAmount.const) data.ResourceAmount = copy(ResourceAmount.const);
                    assign(['ResourceItemId'], defaultValue(ResourceItemId, rootSchema), true);
                });
            }
        }
        register(control, path);
        control.addEventListener('blur', () => updateValidation(true));
        wrapper.append(control);
        if (path.at(-2) === 'SpawnerIds' && current && spawnerShip) {
            const ship = spawnerShip(current);
            if (ship) {
                const picker = choiceInput(ship);
                picker.id = control.id + '/ShipId';
                picker.setAttribute('aria-label', `Spawned ship and tier for ${current}`);
                wrapper.append(labelFor('Spawned ship and tier', path.concat('ShipId')), picker);
            }
        }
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
        const hideMagazine = enemyWeapon && current === data.Weapon && current.SupplyMode === 'Energy';
        const hideRange = weaponItem && current === data && current.DeliveryType === 'Projectile';
        const names = [...Object.keys(properties).filter(key => Object.hasOwn(current, key) || required.has(key))];
        for (const key of Object.keys(current)) if (!names.includes(key)) names.push(key);
        for (const key of names) {
            if (hideMagazine && magazineFields.includes(key)) continue;
            const field = resolved.const && Object.hasOwn(resolved.const, key) ? {const: resolved.const[key]}
                : properties[key] ?? (typeof resolved.additionalProperties === 'object' ? resolved.additionalProperties : {});
            renderNode(body, field, path.concat(key), key, required.has(key), !required.has(key));
        }
        const missing = Object.keys(properties).filter(key => !Object.hasOwn(current, key) && !required.has(key)
            && !(key === 'MaxStacks' && path.at(-1) === 'StackingPolicy' && current.Mode !== 'IndependentStacks')
            && !(hideRange && key === 'Range')
            && !(hideMagazine && magazineFields.includes(key))
            && !(current.EngineMode === 'simple' && complexEngineFields.includes(key))
            && !(current.CategoryId === 'kit' && targetFields.includes(key))
            && !(current.DeliveryType === 'HitScan' && (key === 'ProjectileId' || key === 'AffectedTargets'))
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
        if (categories && current.every(value => categories.includes(value))) {
            const group = element('div', 'schema-targets');
            group.setAttribute('role', 'group');
            group.setAttribute('aria-label', path.at(-1));
            for (const category of categories) {
                const label = element('label');
                const choice = element('input');
                choice.type = 'checkbox';
                choice.checked = current.includes(category);
                choice.disabled = categories.length === 1 && resolved.minItems === 1;
                register(choice, path.concat(category));
                choice.addEventListener('change', () => {
                    const selected = get(data, path);
                    assign(path, choice.checked ? [...selected, category] : selected.filter(value => value !== category));
                });
                label.append(choice, document.createTextNode(category));
                group.append(label);
            }
            wrapper.append(group);
            return;
        }
        if (path.at(-1) === 'SpawnerIds' && spawnerShip && current.length) {
            const hint = 'Each slot has its own timer and live ship limit. Slots with the same ID share the ship and tier across stations.';
            wrapper.append(element('p', 'schema-hint', compact ? hint : hint + ' Ship and tier changes go to Drafts when you create the station.'));
        }
        const body = element('div', 'schema-array');
        wrapper.append(body);
        for (let index = 0; index < current.length; index++) {
            const itemSchema = Array.isArray(resolved.items) ? resolved.items[index] ?? resolved.additionalItems ?? {} : resolved.items ?? {};
            const runtime = path.at(-1) === 'RuntimeIds';
            const label = runtime ? `Runtime slot ${index + 1}` : `[${index}]`;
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
        controls = new Map();
        liveChoices.length = 0;
        fields.replaceChildren();
        const resolved = effectiveSchema(schema, data, rootSchema);
        if (fieldType(resolved, data) === 'object' && !resolved.oneOf && !resolved.anyOf) renderObject(fields, resolved, []);
        else renderNode(fields, schema, [], 'Value');
    }

    render();
    updateValidation(false);
    return {
        getValue: () => copy(data),
        refreshRelations() { for (const refresh of liveChoices) refresh(); },
        validate: () => updateValidation(true),
        setValue(next) { data = copy(next); render(); updateValidation(false); },
        destroy() { destroyed = true; host.remove(); controls.clear(); },
    };
}
