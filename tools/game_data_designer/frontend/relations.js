export function pathMatches(pattern, path, i = 0, j = 0) {
  if (i === pattern.length) return j === path.length;
  if (pattern[i] === '**') return pathMatches(pattern, path, i + 1, j) || (j < path.length && pathMatches(pattern, path, i, j + 1));
  return j < path.length && (pattern[i] === '*' || String(pattern[i]) === String(path[j])) && pathMatches(pattern, path, i + 1, j + 1);
}

export function valueAt(value, pointer) {
  for (const part of pointer) value = value?.[part];
  return value;
}

export function relationChoices(snapshot, document, prefix, getDraft) {
  const rules = snapshot.reference_rules.filter(rule => rule.document === document);
  return (path, formValue) => {
    let restricted = false;
    for (const rule of rules) {
      if (!pathMatches(rule.path, path)) continue;
      if (rule.when && valueAt(formValue, [...path.slice(prefix.length, -1), rule.when.sibling]) !== rule.when.equals) {
        if (rule.only_when) restricted = true;
        continue;
      }
      const where = rule.target_where;
      const targets = snapshot.records.filter(record => record.kind === rule.target_kind &&
        (!where || (where.in ?? [where.equals]).includes(record.value[where.field])));
      if (rule.target_field) {
        const values = new Set(targets.map(record => record.value[rule.target_field]));
        return [...values].map(value => ({value, label: String(value)}));
      }
      if (rule.target_kind === 'enemies') {
        return targets.map(record => ({
          value: record.key,
          get label() {
            const enemy = getDraft?.(record.id) ?? record.value;
            return `Tier ${enemy.Tier || '?'} · ${enemy.Name || record.key}`;
          },
        }));
      }
      return targets.map(record => ({
        value: record.key,
        label: record.value.DisplayName || record.value.Name ? `${record.value.DisplayName || record.value.Name} (${record.key})` : String(record.key),
      }));
    }
    return restricted ? [] : null;
  };
}
