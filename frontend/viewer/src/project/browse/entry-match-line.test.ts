import {describe, expect, it} from 'vitest';

import type {IEntry, IExampleSentence, ISense} from '$lib/dotnet-types';
import {findEntryMatchLine, snippetAround} from './entry-match-line';

function rich(text: string, ws: string) {
  return {spans: [{text, ws}]};
}

function example(sentence: string, translation?: string): IExampleSentence {
  return {
    id: crypto.randomUUID(),
    senseId: '',
    sentence: {seh: rich(sentence, 'seh')},
    translations: translation ? [{id: crypto.randomUUID(), text: {en: rich(translation, 'en')}}] : [],
  };
}

function sense(definition: string, examples: IExampleSentence[] = [], definitionWs = 'en'): ISense {
  return {
    id: crypto.randomUUID(),
    entryId: '',
    gloss: {},
    definition: definition ? {[definitionWs]: rich(definition, definitionWs)} : {},
    semanticDomains: [],
    exampleSentences: examples,
  } as unknown as ISense;
}

function entry(...senses: ISense[]): IEntry {
  return {id: crypto.randomUUID(), lexemeForm: {seh: 'mtsuko'}, citationForm: {}, senses} as unknown as IEntry;
}

const writingSystems = {vernacular: ['seh'], analysis: ['en', 'pt']};

describe('findEntryMatchLine', () => {
  it('finds a definition', () => {
    const line = findEntryMatchLine(entry(sense('a clay container for carrying water')), {query: 'water', ...writingSystems});
    expect(line).toEqual({field: 'definition', wsId: 'en', text: 'a clay container for carrying water'});
  });

  it('finds an example sentence in a vernacular writing system', () => {
    const line = findEntryMatchLine(entry(sense('to draw', [example('Iye atunga pa mcera')])), {query: 'mcera', ...writingSystems});
    expect(line).toEqual({field: 'example', wsId: 'seh', text: 'Iye atunga pa mcera'});
  });

  it('finds a translation of an example', () => {
    const line = findEntryMatchLine(entry(sense('to draw', [example('Iye atunga pa mcera', 'She drew water at the well')])), {query: 'water', ...writingSystems});
    expect(line).toEqual({field: 'translation', wsId: 'en', text: 'She drew water at the well'});
  });

  it('takes the first match in sense order, the definition before the examples', () => {
    const first = sense('to drink', [example('Mwana amwa', 'The child drinks water')]);
    const second = sense('to take in water');
    expect(findEntryMatchLine(entry(first, second), {query: 'water', ...writingSystems})?.field).toBe('translation');
    expect(findEntryMatchLine(entry(second, first), {query: 'water', ...writingSystems})?.field).toBe('definition');
  });

  it('prefers the first analysis writing system that matches', () => {
    const both = sense('');
    both.definition = {pt: rich('recipiente de agua', 'pt'), en: rich('container, see agua', 'en')};
    expect(findEntryMatchLine(entry(both), {query: 'agua', ...writingSystems})?.wsId).toBe('en');
  });

  it('skips writing systems the caller did not list (audio ones)', () => {
    const line = findEntryMatchLine(entry(sense('water.wav', [], 'en-Zxxx-x-audio')), {query: 'water', ...writingSystems});
    expect(line).toBeUndefined();
  });

  it('ignores case and diacritics unless told to match diacritics', () => {
    const e = entry(sense('um café pequeno'));
    expect(findEntryMatchLine(e, {query: 'CAFE', ...writingSystems})?.field).toBe('definition');
    expect(findEntryMatchLine(e, {query: 'cafe', matchDiacritics: true, ...writingSystems})).toBeUndefined();
  });

  it('ignores whitespace around the search text and finds nothing for an empty one', () => {
    const e = entry(sense('a clay container'));
    expect(findEntryMatchLine(e, {query: ' clay ', ...writingSystems})?.field).toBe('definition');
    expect(findEntryMatchLine(e, {query: '  ', ...writingSystems})).toBeUndefined();
  });

  it('finds nothing when only a core field matches', () => {
    expect(findEntryMatchLine(entry(sense('pot')), {query: 'mtsuko', ...writingSystems})).toBeUndefined();
  });

  it('cuts a long value to a window around the match', () => {
    const long = `${'word '.repeat(30)}the needle is here ${'word '.repeat(30)}`.trim();
    const line = findEntryMatchLine(entry(sense(long)), {query: 'needle', ...writingSystems});
    expect(line?.text).toContain('needle');
    expect(line?.text.length).toBeLessThanOrEqual(86);
    expect(line?.text.startsWith('...')).toBe(true);
    expect(line?.text.endsWith('...')).toBe(true);
  });
});

describe('snippetAround', () => {
  it('returns a short text whole', () => {
    expect(snippetAround('a short text', 2, 7)).toBe('a short text');
  });

  it('keeps the start of the text when the match is near it', () => {
    const text = `needle ${'word '.repeat(40)}`.trim();
    const snippet = snippetAround(text, 0, 6);
    expect(snippet.startsWith('needle word')).toBe(true);
    expect(snippet.endsWith('...')).toBe(true);
  });

  it('starts and ends at spaces', () => {
    const text = `${'alpha '.repeat(20)}needle ${'omega '.repeat(20)}`.trim();
    const start = text.indexOf('needle');
    const snippet = snippetAround(text, start, start + 6);
    expect(snippet).toMatch(/^\.\.\.alpha (alpha )*needle (omega ?)+\.\.\.$/);
  });

  it('keeps a match that is longer than the window whole', () => {
    const match = 'x'.repeat(120);
    const text = `${'word '.repeat(20)}${match} ${'word '.repeat(20)}`;
    const start = text.indexOf(match);
    expect(snippetAround(text, start, start + match.length)).toContain(match);
  });

  it('does not cut a base letter from its combining marks when there is no space to cut at', () => {
    const text = `${'a\u0301'.repeat(60)}needle${'e\u0301'.repeat(60)}`;
    const start = text.indexOf('needle');
    const snippet = snippetAround(text, start, start + 6).replaceAll('...', '');
    expect(/^\p{M}/u.test(snippet)).toBe(false);
    expect(text.charAt(text.indexOf(snippet) + snippet.length)).not.toMatch(/\p{M}/u);
  });
});
