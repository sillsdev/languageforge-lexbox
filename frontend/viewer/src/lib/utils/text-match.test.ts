import {describe, expect, it} from 'vitest';

import {findTextMatches, foldText} from './text-match';

function nfc(s: string): string {
  return s.normalize('NFC');
}
function nfd(s: string): string {
  return s.normalize('NFD');
}

/** The matched slices of the original text, which is what a highlight would cover. */
function matched(text: string, query: string, matchDiacritics = false): string[] {
  return findTextMatches(text, query, {matchDiacritics}).map(({start, end}) => text.slice(start, end));
}

describe('foldText', () => {
  it('lower-cases and strips diacritics by default', () => {
    expect(foldText('Ñumbá')).toBe('numba');
    expect(foldText('CAFÉ')).toBe('cafe');
  });

  it('keeps diacritics (decomposed) when matching them', () => {
    expect(foldText(nfc('CAFÉ'), {matchDiacritics: true})).toBe(nfd('café'));
    expect(foldText(nfd('CAFÉ'), {matchDiacritics: true})).toBe(nfd('café'));
  });

  it('folds final sigma the same wherever it stands', () => {
    expect(foldText('ΟΔΟΣ')).toBe(foldText('οδος'));
    expect(foldText('ΟΔΟΣ', {matchDiacritics: true})).toBe(foldText('οδος', {matchDiacritics: true}));
  });
});

describe('findTextMatches', () => {
  it('returns nothing for an empty search or empty text', () => {
    expect(findTextMatches('kabana', '')).toEqual([]);
    expect(findTextMatches('', 'a')).toEqual([]);
    // a search of only diacritics folds to nothing when they are ignored
    expect(findTextMatches(nfd('kabáná'), '́')).toEqual([]);
  });

  it('returns nothing when there is no match', () => {
    expect(findTextMatches('kabana', 'xyz')).toEqual([]);
    expect(findTextMatches('ab', 'abc')).toEqual([]);
  });

  it('returns offsets into the original text', () => {
    expect(findTextMatches('a house', 'house')).toEqual([{start: 2, end: 7}]);
  });

  it('ignores case in both directions', () => {
    expect(matched('The House', 'house')).toEqual(['House']);
    expect(matched('the house', 'HOUSE')).toEqual(['house']);
  });

  it('finds every non-overlapping match', () => {
    expect(findTextMatches('banana', 'an')).toEqual([{start: 1, end: 3}, {start: 3, end: 5}]);
    expect(findTextMatches('aaaa', 'aa')).toEqual([{start: 0, end: 2}, {start: 2, end: 4}]);
  });

  describe('ignoring diacritics', () => {
    it('matches precomposed text with a plain search', () => {
      const text = nfc('kabáná');
      expect(findTextMatches(text, 'bana')).toEqual([{start: 2, end: 6}]);
      expect(matched(text, 'bana')).toEqual([nfc('báná')]);
    });

    it('matches decomposed text and covers the combining marks', () => {
      const text = nfd('kabáná'); // k a b a ◌́ n a ◌́
      expect(text).toHaveLength(8);
      expect(findTextMatches(text, 'bana')).toEqual([{start: 2, end: 8}]);
      // the range stops after the mark, not before it
      expect(findTextMatches(text, 'ba')).toEqual([{start: 2, end: 5}]);
      // ...and a match after a stripped mark starts at the right place
      expect(findTextMatches(text, 'na')).toEqual([{start: 5, end: 8}]);
    });

    it('matches plain text with an accented search', () => {
      expect(matched('kabana', nfc('báná'))).toEqual(['bana']);
      expect(matched('kabana', nfd('báná'))).toEqual(['bana']);
    });

    it('matches text with different diacritics', () => {
      expect(matched(nfc('kabanà'), nfc('kabáná'))).toEqual([nfc('kabanà')]);
    });

    it('covers characters with several marks', () => {
      const text = nfd('tiếng'); // e + circumflex + acute
      expect(matched(text, 'tieng')).toEqual([text]);
      expect(matched(text, 'e')).toEqual([nfd('ế')]);
    });
  });

  describe('matching diacritics', () => {
    it('only matches the same diacritics', () => {
      expect(matched(nfc('kabáná'), 'bana', true)).toEqual([]);
      expect(matched(nfc('kabáná kabana'), 'bana', true)).toEqual(['bana']);
      expect(matched(nfc('kabáná'), nfc('báná'), true)).toEqual([nfc('báná')]);
    });

    it('treats precomposed and combining spellings as equal', () => {
      expect(matched(nfd('kabáná'), nfc('báná'), true)).toEqual([nfd('báná')]);
      expect(matched(nfc('kabáná'), nfd('báná'), true)).toEqual([nfc('báná')]);
    });

    it('treats differently ordered combining marks as equal', () => {
      const dotBelowThenAcute = 'ạ́';
      const acuteThenDotBelow = 'ạ́';
      expect(matched(`x${acuteThenDotBelow}x`, dotBelowThenAcute, true)).toEqual([acuteThenDotBelow]);
    });

    it('does not match a base character apart from its marks', () => {
      expect(matched(nfd('é'), 'e', true)).toEqual([]);
      expect(matched(nfc('é'), 'e', true)).toEqual([]);
      // "e" is found on its own, but not the one inside "é"
      expect(findTextMatches(nfd('née'), 'e', {matchDiacritics: true})).toEqual([{start: 3, end: 4}]);
      // a partial set of marks is not a match either
      expect(matched(nfd('tiếng'), nfc('tiêng'), true)).toEqual([]);
    });

    it('still ignores case', () => {
      expect(matched(nfc('KABÁNÁ'), nfd('báná'), true)).toEqual([nfc('BÁNÁ')]);
    });
  });

  it('matches a base character before a spacing mark', () => {
    // ा (U+093E) is a spacing vowel sign (Mc), not a diacritic
    expect(matched('कार', 'क')).toEqual(['क']);
    expect(matched('कार', 'क', true)).toEqual(['क']);
  });

  it('handles characters outside the BMP', () => {
    const text = '𐐀𐐁 𐐨𐐩'; // Deseret capitals, then the same letters in lower case
    expect(findTextMatches(text, '𐐩')).toEqual([{start: 2, end: 4}, {start: 7, end: 9}]);
  });

  it('handles characters whose folded form has a different length', () => {
    // İ lower-cases to i + combining dot above: two units from one
    const text = 'İstanbul İ';
    expect(matched(text, 'istanbul')).toEqual(['İstanbul']);
    expect(findTextMatches(text, 'bul')).toEqual([{start: 5, end: 8}]);
    // a Hangul syllable decomposes into several jamo; matches cover whole syllables
    expect(findTextMatches('a한b', 'b')).toEqual([{start: 2, end: 3}]);
    expect(matched('a한b', '한')).toEqual(['한']);
  });

  describe('several queries', () => {
    it('combines the matches of each in text order', () => {
      expect(findTextMatches('singing -ing', ['-ing', 'ing'])).toEqual([
        {start: 1, end: 4},
        {start: 4, end: 7},
        {start: 8, end: 12},
      ]);
    });

    it('merges overlapping matches but keeps adjacent ones apart', () => {
      expect(findTextMatches('abcd', ['abc', 'bcd'])).toEqual([{start: 0, end: 4}]);
      expect(findTextMatches('abcd', ['ab', 'cd'])).toEqual([{start: 0, end: 2}, {start: 2, end: 4}]);
    });

    it('ignores empty and repeated queries', () => {
      expect(findTextMatches('banana', ['an', '', 'AN'])).toEqual([{start: 1, end: 3}, {start: 3, end: 5}]);
      expect(findTextMatches('banana', ['', ''])).toEqual([]);
      expect(findTextMatches('banana', [])).toEqual([]);
    });
  });

  it('agrees with foldText: a match folds to the folded search', () => {
    const texts = [nfc('Kabáná wa Ñumbá'), nfd('Kabáná wa Ñumbá'), 'ΟΔΟΣ οδος', nfd('tiếng Việt')];
    const queries = ['a', 'ban', nfc('á'), 'ΟΣ', 'ie', nfd('ế')];
    for (const matchDiacritics of [false, true]) {
      for (const text of texts) {
        for (const query of queries) {
          for (const {start, end} of findTextMatches(text, query, {matchDiacritics})) {
            expect(foldText(text.slice(start, end), {matchDiacritics})).toBe(foldText(query, {matchDiacritics}));
          }
        }
      }
    }
  });
});
