// Evaluated by browser_smoke.py with a fresh workspace and no board filters.
async () => {
    const app = document.querySelector('script[type=module]').src;
    const {schemaAtPointer, effectiveSchema, mergeSchemas, variantIndex, validateDocument} =
        await import(new URL('schema.js', app));
    const {relationChoices} = await import(new URL('relations.js', app));
    const snapshot = await (await fetch('/designer/snapshot')).json();
    const picker = document.getElementById('entity-select');
    for (const {path, schema, value} of snapshot.documents) {
        picker.value = path;
        picker.dispatchEvent(new Event('change'));
        const records = snapshot.records.filter(record => record.document === path);
        if (!records.length || picker.value !== path || !validateDocument(schema, value).valid)
            throw new Error(`Invalid or missing document: ${path}`);
        for (const record of records) {
            const node = document.querySelector(`article[data-record-id="${record.id}"]`);
            if (node?.querySelector('.schema-form')?.dataset.valid !== 'true')
                throw new Error(`Invalid or missing form: ${path} / ${record.key}`);
            const controls = new Map(Array.from(node.querySelectorAll('[data-path]'), el => [el.dataset.path, el]));
            const choices = relationChoices(snapshot, path, record.pointer);
            function check(field, current, pointer) {
                const key = JSON.stringify(pointer);
                const fail = reason => { throw new Error(`${path} ${key}: ${reason}`); };
                let active = effectiveSchema(field, current, schema);
                if (active.oneOf) {
                    const index = variantIndex(active.oneOf, current, schema);
                    active = mergeSchemas(active, effectiveSchema(active.oneOf[index], current, schema));
                }
                if (Array.isArray(current)) {
                    const list = node.querySelector(`label[for$="/${pointer.slice(record.pointer.length).join('/')}"]`)
                        ?.closest('.schema-field');
                    if (!list?.checkVisibility()) fail('missing list');
                    const group = list.querySelector(':scope > .schema-targets');
                    if (group) {
                        const selected = group.querySelectorAll('input:checked');
                        if (selected.length !== current.length || current.some(item =>
                            !controls.get(JSON.stringify([...pointer, item]))?.checked)) fail('incorrect selection');
                    } else {
                        const add = list.querySelector(':scope > .schema-array > button');
                        if (!add || add.disabled !== (current.length >= active.maxItems)) fail('list capacity');
                        current.forEach((item, index) => check(Array.isArray(active.items) ? active.items[index] : active.items,
                            item, [...pointer, index]));
                    }
                    return;
                }
                if (current && typeof current === 'object') {
                    for (const [name, item] of Object.entries(current)) {
                        const child = active.const ? {const: active.const[name]} : active.properties?.[name] ?? active.additionalProperties;
                        if (!child) fail(`missing schema for ${name}`);
                        check(child, item, [...pointer, name]);
                    }
                    return;
                }
                if (current === null && active.type === 'null') {
                    if (!node.querySelector('.schema-null-value')) fail('missing fixed null');
                    return;
                }
                const control = controls.get(key);
                if (!control?.checkVisibility() || control.disabled || !control.checkValidity()) fail('missing or invalid control');
                if (record.kind === 'effects' && pointer.length === record.pointer.length + 1 && pointer.at(-1) === 'Kind') {
                    if (control.tagName !== 'SELECT' || control.value !== current) fail('incorrect effect kind');
                    return;
                }
                const fixedId = record.kind === 'categories' && pointer.length === record.pointer.length + 1 && pointer.at(-1) === 'Id';
                if (Boolean(control.readOnly) !== (fixedId || Object.hasOwn(active, 'const'))) fail('incorrect editability');
                if (control.tagName === 'SELECT') {
                    if (!control.value || control.selectedOptions[0].disabled) fail('unavailable choice');
                    if (record.kind === 'item_drop_presentations' && pointer.at(-1) === 'TexturePath') {
                        if (control.value !== current || !snapshot.drop_textures.includes(current)) fail('incorrect pickup sprite');
                        return;
                    }
                    const options = choices(pointer, record.value)?.filter(option => validateDocument(active, option.value, schema).valid);
                    const selected = options ? options[control.value].value :
                        active.enum ? active.enum[control.value] : control.value === 'true';
                    if (selected !== current) fail('incorrect selection');
                } else if (control.value !== String(current)) fail('incorrect value');
                if (active.maxLength !== undefined && control.tagName !== 'SELECT' && control.maxLength !== active.maxLength)
                    fail('maximum string length');
                if (control.type === 'number') {
                    if (control.step !== String(active.multipleOf ?? (active.type === 'integer' ? 1 : 'any'))) fail('step');
                    if (active.minimum !== undefined && control.min !== String(active.minimum)) fail('minimum');
                    if (active.maximum !== undefined && Number(control.max) !==
                        Math.min(active.maximum, active.type === 'integer' ? Number.MAX_SAFE_INTEGER : Infinity)) fail('maximum');
                }
            }
            check(schemaAtPointer(schema, record.pointer), record.value, record.pointer);
        }
    }
}
