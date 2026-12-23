import Ajv from './vendor/ajv7.js';

const ajv = new Ajv({allErrors: true, verbose: true, strict: false, strictNumbers: true, validateFormats: false, unicodeRegExp: false});
const validators = new Map();
const clone = value => value === undefined ? undefined : structuredClone(value);

function scoped(schema, rootSchema) {
    if (typeof schema === 'boolean') return schema;
    return {...schema, definitions: rootSchema?.definitions ?? schema.definitions,
        $defs: rootSchema?.$defs ?? schema.$defs};
}

function compiled(schema, rootSchema) {
    const value = scoped(schema, rootSchema);
    const key = JSON.stringify(value);
    if (!validators.has(key)) validators.set(key, ajv.compile(value));
    return validators.get(key);
}

export function validateDocument(schema, value, rootSchema = schema) {
    try {
        const validate = compiled(schema, rootSchema);
        const valid = validate(value);
        const errors = [];
        const issues = validate.errors ?? [];
        const branches = [];
        for (const issue of issues) {
            if (issue.keyword === 'oneOf' && !issue.params.passingSchemas) {
                const index = variantIndex(issue.schema, issue.data, rootSchema);
                branches.push({path: issue.instancePath, prefix: issue.schemaPath + '/', index});
            }
        }
        for (const error of issues) {
            if (branches.some(({path, prefix, index}) =>
                (error.instancePath === path || error.instancePath.startsWith(path + '/')) &&
                error.schemaPath.startsWith(prefix) && !error.schemaPath.startsWith(prefix + index + '/'))) continue;
            if (error.schemaPath.includes('/contains/')) continue;
            let path = error.instancePath;
            if (error.keyword === 'required') path += '/' + error.params.missingProperty;
            if (error.keyword === 'additionalProperties') path += '/' + error.params.additionalProperty;
            const message = error.keyword === 'contains'
                ? `Must include an entry matching ${variantLabel(error.schema, rootSchema, 0)}`
                : error.message ?? 'Invalid value';
            errors.push({path, message});
        }
        return {valid, errors};
    } catch (error) {
        return {valid: false, errors: [{path: '', message: `Schema could not be validated: ${error.message}`}]};
    }
}

export function resolveSchema(schema, rootSchema = schema) {
    let result = schema;
    const seen = new Set();
    while (result && typeof result === 'object' && result.$ref) {
        if (!result.$ref.startsWith('#/')) throw new Error('Only local schema references are supported');
        if (seen.has(result.$ref)) throw new Error('Recursive form schema');
        seen.add(result.$ref);
        let target = rootSchema;
        for (const token of result.$ref.slice(2).split('/')) {
            target = target?.[token.replaceAll('~1', '/').replaceAll('~0', '~')];
        }
        if (target === undefined) throw new Error(`Unknown schema reference: ${result.$ref}`);
        const {$ref, ...rest} = result;
        result = typeof target === 'boolean' ? target : {...target, ...rest};
    }
    return result ?? {};
}

export function mergeSchemas(left, right) {
    if (left === false || right === false) return false;
    if (left === true) return right;
    if (right === true) return left;
    const result = {...left, ...right};
    if (left.not && right.not) result.not = {anyOf: [left.not, right.not]};
    if (left.properties || right.properties) {
        result.properties = {...left.properties};
        for (const [key, schema] of Object.entries(right.properties ?? {})) {
            result.properties[key] = left.properties?.[key]
                ? mergeSchemas(left.properties[key], schema) : schema;
        }
    }
    if (left.required || right.required) result.required = [...new Set([...(left.required ?? []), ...(right.required ?? [])])];
    for (const name of ['minimum', 'exclusiveMinimum', 'minItems', 'minLength', 'minProperties']) {
        if (left[name] !== undefined && right[name] !== undefined) result[name] = Math.max(left[name], right[name]);
    }
    for (const name of ['maximum', 'exclusiveMaximum', 'maxItems', 'maxLength', 'maxProperties']) {
        if (left[name] !== undefined && right[name] !== undefined) result[name] = Math.min(left[name], right[name]);
    }
    return result;
}

export function effectiveSchema(schema, value, rootSchema = schema) {
    const source = resolveSchema(schema, rootSchema);
    if (typeof source === 'boolean') return source;
    const {allOf, if: condition, then, else: otherwise, ...base} = source;
    let result = base;
    for (const part of allOf ?? []) result = mergeSchemas(result, effectiveSchema(part, value, rootSchema));
    if (condition) {
        const branch = validateDocument(condition, value, rootSchema).valid ? then : otherwise;
        if (branch) result = mergeSchemas(result, effectiveSchema(branch, value, rootSchema));
    }
    return result;
}

export function allowsProperty(schema, value, name, rootSchema) {
    return !schema.not || !validateDocument(schema.not, {...value, [name]: null}, rootSchema).valid;
}

export function variantIndex(variants, value, rootSchema) {
    let bestIndex = 0;
    let bestScore = -Infinity;
    for (let index = 0; index < variants.length; index++) {
        const schema = resolveSchema(variants[index], rootSchema);
        if (validateDocument(schema, value, rootSchema).valid) return index;
        let score = 0;
        for (const [key, property] of Object.entries(schema.properties ?? {})) {
            const field = resolveSchema(property, rootSchema);
            if (value && Object.hasOwn(value, key)) {
                score += 1;
                if (Object.hasOwn(field, 'const')) score += value[key] === field.const ? 100 : -100;
                if (field.enum?.length === 1) score += value[key] === field.enum[0] ? 100 : -100;
            }
        }
        if (score > bestScore) { bestScore = score; bestIndex = index; }
    }
    return bestIndex;
}

export function variantLabel(schema, rootSchema, index) {
    const resolved = resolveSchema(schema, rootSchema);
    if (resolved.title) return resolved.title;
    for (const [name, fieldSchema] of Object.entries(resolved.properties ?? {})) {
        const field = resolveSchema(fieldSchema, rootSchema);
        if (Object.hasOwn(field, 'const')) return `${name}: ${field.const}`;
        if (field.enum?.length === 1) return `${name}: ${field.enum[0]}`;
    }
    return resolved.type ?? `Variant ${index + 1}`;
}

export function effectVariants(schema, rootSchema) {
    const kinds = new Map();
    for (const variant of schema.oneOf) {
        const fields = resolveSchema(variant, rootSchema);
        const kind = defaultValue(fields.properties.Kind, rootSchema);
        kinds.set(kind, fields);
    }
    return kinds;
}

export function variantValue(chosen, current, rootSchema) {
    const replacement = defaultValue(chosen, rootSchema);
    if (replacement && typeof replacement === 'object' && !Array.isArray(replacement)) {
        for (const key of Object.keys(current ?? {})) {
            if (chosen.properties?.[key] && validateDocument(chosen.properties[key], current[key], rootSchema).valid)
                replacement[key] = clone(current[key]);
        }
    }
    return replacement;
}

export function schemaAtPointer(rootSchema, pointer) {
    let current = rootSchema;
    for (const part of pointer) {
        current = effectiveSchema(current, undefined, rootSchema);
        if (typeof current === 'boolean') return current;
        if (current.oneOf || current.anyOf) {
            let combined = {};
            for (const variant of current.oneOf ?? current.anyOf) combined = mergeSchemas(combined, effectiveSchema(variant, undefined, rootSchema));
            current = mergeSchemas(current, combined);
        }
        if (typeof part === 'number' || part === '*') {
            current = Array.isArray(current.items) ? current.items[typeof part === 'number' ? part : 0] : current.items;
        } else {
            current = current.properties?.[part] ?? current.additionalProperties;
        }
        if (current === undefined) return {};
    }
    return resolveSchema(current, rootSchema);
}

export function defaultValue(schema, rootSchema = schema, depth = 0) {
    if (depth > 20) return null;
    const source = resolveSchema(schema, rootSchema);
    if (source === false) return null;
    if (Object.hasOwn(source, 'default')) return clone(source.default);
    if (Object.hasOwn(source, 'const')) return clone(source.const);
    if (source.enum?.length) return clone(source.enum[0]);
    const variants = source.oneOf ?? source.anyOf;
    if (variants) {
        const {oneOf, anyOf, ...base} = source;
        return defaultValue(mergeSchemas(base, resolveSchema(variants[0], rootSchema)), rootSchema, depth + 1);
    }
    const effective = effectiveSchema(source, undefined, rootSchema);
    const types = Array.isArray(effective.type) ? effective.type : [effective.type];
    const type = types.find(value => value !== 'null') ?? 'null';
    if (type === 'object' || effective.properties) {
        const result = {};
        for (let pass = 0; pass < 3; pass++) {
            // Initialize discriminators before testing conditions that match absent properties.
            const current = pass === 0 ? source : effectiveSchema(source, result, rootSchema);
            const required = new Set(current.required ?? []);
            for (const [key, value] of Object.entries(current.properties ?? {})) {
                if ((required.has(key) || Object.hasOwn(resolveSchema(value, rootSchema), 'const')) && !Object.hasOwn(result, key)) {
                    result[key] = defaultValue(value, rootSchema, depth + 1);
                }
            }
        }
        return result;
    }
    if (type === 'array' || effective.items) {
        const values = [];
        for (let index = 0; index < Math.min(effective.minItems ?? 0, 100); index++) {
            values.push(defaultValue(Array.isArray(effective.items) ? effective.items[index] : effective.items ?? {}, rootSchema, depth + 1));
        }
        return values;
    }
    if (type === 'boolean') return false;
    if (type === 'integer' || type === 'number') {
        let value = Math.max(0, effective.minimum ?? 0);
        if (effective.exclusiveMinimum !== undefined && value <= effective.exclusiveMinimum) {
            value = type === 'integer' ? Math.floor(effective.exclusiveMinimum) + 1 : effective.exclusiveMinimum + Math.max(0.01, Math.abs(effective.exclusiveMinimum) * 0.01);
        }
        if (effective.multipleOf) value = Math.ceil(value / effective.multipleOf) * effective.multipleOf;
        if (effective.maximum !== undefined) value = Math.min(value, effective.maximum);
        return value;
    }
    if (type === 'null') return null;
    return '';
}

export function fieldType(schema, value) {
    if (schema.type) return Array.isArray(schema.type) ? schema.type.find(type => type !== 'null') : schema.type;
    if (schema.properties) return 'object';
    if (schema.items) return 'array';
    if (Array.isArray(value)) return 'array';
    if (value !== null && typeof value === 'object') return 'object';
    if (Object.hasOwn(schema, 'const')) return typeof schema.const;
    if (schema.enum?.length) return typeof schema.enum[0];
    return typeof value === 'undefined' || value === null ? 'string' : typeof value;
}
