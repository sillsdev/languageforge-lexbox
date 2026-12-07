export type Op = 'starts-with' | 'contains' | 'ends-with' | 'equals' | 'not-equals';

/**
 * A Gridify clause like (LexemeForm[en]#di*value|LexemeForm[fr]#di*value).
 * Partial matches compare like the search box; equality stays exact.
 */
export function fieldFilterClause(fieldId: string, wsIds: string[], op: Op, value: string, matchDiacritics: boolean): string {
  const ignore = matchDiacritics ? 'i' : 'di';
  const operators: Record<Op, string> = {
    'starts-with': `#${ignore}^`,
    'contains': `#${ignore}*`,
    'ends-with': `#${ignore}$`,
    'equals': '=',
    'not-equals': '!=',
  };
  const escapedValue = escapeGridifyValue(value);
  return '(' + wsIds.map(ws => `${fieldId}[${ws}]${operators[op]}${escapedValue}`).join('|') + ')';
}

export function escapeGridifyValue(value: string): string {
  // https://alirezanet.github.io/Gridify/guide/filtering#escaping
  // plus every character that starts an operator: Gridify looks for one before it reads a value
  return value.replace(/([(),|\\#=!^$<>*]|\/i)/g, '\\$1');
}
