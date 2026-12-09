export function pathMatches(pattern, path, i = 0, j = 0) {
  if (i === pattern.length) return j === path.length;
  if (pattern[i] === '**') return pathMatches(pattern, path, i + 1, j) || (j < path.length && pathMatches(pattern, path, i, j + 1));
  return j < path.length && (pattern[i] === '*' || String(pattern[i]) === String(path[j])) && pathMatches(pattern, path, i + 1, j + 1);
}

export function valueAt(value, pointer) {
  for (const part of pointer) value = value?.[part];
  return value;
}

export function relationChoices(snapshot, document, prefix) {
  return (path, formValue) => {
    for (const rule of snapshot.reference_rules) {
      if (rule.document !== document || !pathMatches(rule.path, path)) continue;
      if (rule.when && valueAt(formValue, [...path.slice(prefix.length, -1), rule.when.sibling]) !== rule.when.equals) continue;
      return snapshot.records.filter(record => record.kind === rule.target_kind &&
        (!rule.target_where || record.value[rule.target_where.field] === rule.target_where.equals)).map(record => ({
        value: record.key,
        label: record.value.DisplayName || record.value.Name ? `${record.value.DisplayName || record.value.Name} (${record.key})` : String(record.key),
      }));
    }
    return null;
  };
}
