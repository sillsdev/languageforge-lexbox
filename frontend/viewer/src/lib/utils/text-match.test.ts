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

  it('folds a stroke through a letter like a diacritic', () => {
    expect(foldText('Đà Nẵng')).toBe('da nang');
    expect(foldText('søt łan')).toBe('sot lan');
    expect(foldText('đ', {matchDiacritics: true})).toBe('đ');
  });

  it('folds letters that count as two, unless diacritics have to match', () => {
    expect(foldText('Straße')).toBe('strasse');
    expect(foldText('STRAẞE')).toBe('strasse');
    expect(foldText('Æsir œuf')).toBe('aesir oeuf');
    expect(foldText('Straße', {matchDiacritics: true})).toBe('straße');
  });

  it('folds ligatures and modifier letters, with or without diacritics', () => {
    for (const matchDiacritics of [false, true]) {
      expect(foldText('ﬁsh', {matchDiacritics})).toBe('fish');
      expect(foldText('kʰat', {matchDiacritics})).toBe('khat');
    }
  });

  it('keeps full-width forms apart from the plain letters', () => {
    expect(foldText('ＡＢＣ')).toBe('ａｂｃ');
  });

  it('drops characters that count for nothing', () => {
    const softHyphen = '\u00AD';
    const zeroWidthJoiner = '\u200D';
    for (const matchDiacritics of [false, true]) {
      expect(foldText(`wa${softHyphen}t${zeroWidthJoiner}er`, {matchDiacritics})).toBe('water');
    }
  });

  it('folds typographic quotes and spaces', () => {
    expect(foldText('don’t “say”')).toBe('don\'t "say"');
    expect(foldText('don’t', {matchDiacritics: true})).toBe('don’t');
    const noBreakSpace = '\u00A0';
    expect(foldText(`a${noBreakSpace}b`, {matchDiacritics: true})).toBe('a b');
  });

  it('does not take the modifier apostrophe for a quote', () => {
    expect(foldText('ʼa')).toBe('ʼa');
  });

  it('keeps a letter that only looks like a letter with a diacritic', () => {
    // Cyrillic й is not и with a breve, but ё is е with a diaeresis
    expect(foldText(nfc('Мой'))).toBe(nfc('мой'));
    expect(foldText(nfd('Мой'))).toBe(nfc('мой'));
    expect(foldText(nfc('ёж'))).toBe('еж');
  });

  it('keeps marks that are letters, and drops the ones that are diacritics', () => {
    // Thai: sara i is a vowel, mai ek a tone mark
    expect(foldText('กิน')).toBe('กิน');
    expect(foldText('ก่า')).toBe('กา');
    expect(foldText('ก่า', {matchDiacritics: true})).toBe('ก่า');
    // Hebrew points
    expect(foldText('שָׁלוֹם')).toBe('שלומ');
  });

  it('folds Hebrew final forms, with or without diacritics', () => {
    expect(foldText('מלך')).toBe('מלכ');
    expect(foldText('מלך', {matchDiacritics: true})).toBe('מלכ');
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

  describe('characters that fold to several, or to nothing', () => {
    it('matches a character that folds to several as a whole', () => {
      expect(matched('Straße', 'ss')).toEqual(['ß']);
      expect(matched('Straße', 'strasse')).toEqual(['Straße']);
      expect(matched('Strasse', 'ß')).toEqual(['ss']);
      expect(findTextMatches('ﬁsh', 'fish')).toEqual([{start: 0, end: 3}]);
    });

    it('does not match part of such a character', () => {
      expect(matched('Straße', 'stras')).toEqual([]);
      expect(matched('ﬁsh', 'is')).toEqual([]);
      // the "s" on its own is still found
      expect(findTextMatches('Straße', 's')).toEqual([{start: 0, end: 1}]);
    });

    it('covers an ignored character inside a match, but not next to it', () => {
      const text = 'a wa\u00ADter\u00AD';
      expect(findTextMatches(text, 'water')).toEqual([{start: 2, end: 8}]);
      expect(findTextMatches(text, 'ter')).toEqual([{start: 5, end: 8}]);
      expect(findTextMatches(text, 'wa')).toEqual([{start: 2, end: 4}]);
    });

    it('finds a search that has an ignored character in it', () => {
      expect(matched('water', 'wa\u00ADter')).toEqual(['water']);
    });

    it('returns nothing for a search of only ignored characters', () => {
      expect(findTextMatches('wa\u00ADter', '\u00AD')).toEqual([]);
    });
  });

  it('matches a stroke letter by its plain letter, covering its marks too', () => {
    const text = nfd('Đà Nẵng');
    expect(matched(text, 'da nang')).toEqual([text]);
    expect(matched(text, 'da', true)).toEqual([]);
  });

  it('does not match a vowel sign away from its consonant', () => {
    // Thai sara i is a mark, but a letter all the same: "กน" is not in "กิน", nor is "ก" on its own
    expect(matched('กิน', 'กน')).toEqual([]);
    expect(matched('กิน', 'ก')).toEqual([]);
    expect(matched('กิน', 'กิ')).toEqual(['กิ']);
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
