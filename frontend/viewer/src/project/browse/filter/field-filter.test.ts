import {describe, expect, it} from 'vitest';
import {escapeGridifyValue, fieldFilterClause} from './field-filter';

describe('fieldFilterClause', () => {
  it.each([
    ['starts-with', false, 'LexemeForm[en]#di^ab'],
    ['contains', false, 'LexemeForm[en]#di*ab'],
    ['ends-with', false, 'LexemeForm[en]#di$ab'],
    ['starts-with', true, 'LexemeForm[en]#i^ab'],
    ['contains', true, 'LexemeForm[en]#i*ab'],
    ['ends-with', true, 'LexemeForm[en]#i$ab'],
    ['equals', false, 'LexemeForm[en]=ab'],
    ['equals', true, 'LexemeForm[en]=ab'],
    ['not-equals', false, 'LexemeForm[en]!=ab'],
    ['not-equals', true, 'LexemeForm[en]!=ab'],
  ] as const)('%s with matchDiacritics %s', (op, matchDiacritics, expected) => {
    expect(fieldFilterClause('LexemeForm', ['en'], op, 'ab', matchDiacritics)).toBe(`(${expected})`);
  });

  it('ors the writing systems', () => {
    expect(fieldFilterClause('Senses.Gloss', ['en', 'fr'], 'contains', 'ab', false))
      .toBe('(Senses.Gloss[en]#di*ab|Senses.Gloss[fr]#di*ab)');
  });

  it('escapes the value', () => {
    expect(fieldFilterClause('LexemeForm', ['en'], 'equals', '*kata', false)).toBe('(LexemeForm[en]=\\*kata)');
  });
});

describe('escapeGridifyValue', () => {
  it.each([
    ['a(b)c', 'a\\(b\\)c'],
    ['a,b|c', 'a\\,b\\|c'],
    ['a\\b', 'a\\\\b'],
    ['#*starred', '\\#\\*starred'],
    ['=PL', '\\=PL'],
    ['<archaic>', '\\<archaic\\>'],
    ['!^$', '\\!\\^\\$'],
    ['word/i', 'word\\/i'],
    ['plain text', 'plain text'],
  ])('%s', (value, expected) => {
    expect(escapeGridifyValue(value)).toBe(expected);
  });
});
