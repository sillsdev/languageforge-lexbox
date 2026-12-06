/**
 * Text folding and substring matching shared by the UI: case-insensitive, canonical-equivalence
 * aware (precomposed and combining spellings compare equal) and optionally diacritic-insensitive.
 *
 * The backend decides what a search finds, with an ICU comparison (MiniLcm `ContainsDiacriticMatch`:
 * `IgnoreCase`, plus `IgnoreNonSpace` unless diacritics have to match). This follows the same rules
 * so the UI can show where a result matched. text-match.fixture.json holds cases both sides run,
 * including the differences that are left.
 */

export interface TextMatchOptions {
  /** false (default) ignores diacritics, like the backend's `IgnoreNonSpace` */
  matchDiacritics?: boolean;
}

/** UTF-16 offsets into the original (unfolded) text; `end` is exclusive. */
export interface TextMatch {
  start: number;
  end: number;
}

// A code point plus the marks that follow it (or stray leading marks). Canonical reordering and
// composition never cross these boundaries, so folding per cluster equals folding the whole string.
const CLUSTERS = /\P{M}\p{M}*|\p{M}+/gu;
const MARK = /\p{M}/u;
const SPACE = /\p{Zs}/u;
// Compatibility forms (ligatures, superscript and modifier letters, presentation forms) count as the
// characters they stand for. Not the full- and half-width forms, which the backend keeps apart, nor
// Thai and Lao sara am, which it treats as a vowel of its own.
const COMPATIBILITY_FORM = /[\p{L}\p{N}]/u;
const KEEPS_COMPATIBILITY_FORM = /[ำຳ＀-￯]/u;

// Differences the backend ignores unless diacritics have to match, that are not combining marks:
// strokes through a letter, letters that count as two, and typographic quotes.
const WITHOUT_DIACRITICS = new Map([
  ['ß', 'ss'], ['æ', 'ae'], ['œ', 'oe'],
  ['ð', 'd'], ['đ', 'd'], ['ħ', 'h'], ['ł', 'l'], ['ø', 'o'], ['ґ', 'г'],
  ['‘', '\''], ['’', '\''], ['‚', '\''], ['‛', '\''],
  ['“', '"'], ['”', '"'], ['„', '"'], ['‟', '"'],
]);
// Hebrew final forms equal their regular letters, with or without diacritics
const POSITIONAL_FORMS = new Map([['ך', 'כ'], ['ם', 'מ'], ['ן', 'נ'], ['ף', 'פ'], ['ץ', 'צ']]);

/**
 * The browser has the collation data the backend compares with, so single characters are put to it:
 * 'base' compares like the backend ignoring diacritics, 'accent' like the backend matching them.
 * Pinned to English, which has no rules of its own on top of the shared ones.
 */
type Sensitivity = 'base' | 'accent';
const collators: Record<Sensitivity, Intl.Collator> = {
  base: new Intl.Collator('en', {sensitivity: 'base'}),
  accent: new Intl.Collator('en', {sensitivity: 'accent'}),
};

function memoize<T>(compute: (character: string) => T): (character: string) => T {
  const cache = new Map<string, T>();
  return (character) => {
    let value = cache.get(character);
    if (value === undefined) cache.set(character, value = compute(character));
    return value;
  };
}

/**
 * Characters that count for nothing in a comparison: soft hyphens, joiners and other format and
 * control characters, and, ignoring diacritics, the marks that are diacritics. Not every mark is
 * one: a vowel sign in Thai or Devanagari is a letter to the collator, so it stays.
 */
const isIgnored: Record<Sensitivity, (character: string) => boolean> = {
  base: memoize(character => collators.base.compare(character, '') === 0),
  accent: memoize(character => collators.accent.compare(character, '') === 0),
};

/**
 * Precomposed letters that are letters of their own rather than a letter with a diacritic, such as
 * Cyrillic й (not и with a breve) and Arabic أ: ignoring diacritics must not reduce them to their base.
 */
const isOwnLetter = memoize((character: string) => {
  const [base, ...marks] = character.normalize('NFD');
  return marks.length > 0 && marks.every(mark => MARK.test(mark)) && collators.base.compare(character, base) !== 0;
});

function foldCluster(cluster: string, matchDiacritics: boolean): string {
  if (cluster.length === 1 && cluster >= 'a' && cluster <= 'z') return cluster;
  const sensitivity: Sensitivity = matchDiacritics ? 'accent' : 'base';
  let folded = '';
  let rest = cluster;
  if (!matchDiacritics) {
    const composed = cluster.normalize('NFC');
    const first = String.fromCodePoint(composed.codePointAt(0)!);
    if (isOwnLetter(first.toLowerCase())) {
      folded = first.toLowerCase();
      rest = composed.slice(first.length);
    }
  }
  for (const canonical of rest.normalize('NFD')) {
    const characters = COMPATIBILITY_FORM.test(canonical) && !KEEPS_COMPATIBILITY_FORM.test(canonical)
      ? canonical.normalize('NFKD')
      : canonical;
    // lower-cased one character at a time, so that Σ never becomes a word-final ς
    for (const character of [...characters].flatMap(upper => [...upper.toLowerCase()])) {
      if (isIgnored[sensitivity](character)) continue;
      folded += SPACE.test(character) ? ' '
        : POSITIONAL_FORMS.get(character)
        ?? (matchDiacritics ? undefined : WITHOUT_DIACRITICS.get(character))
        ?? character;
    }
  }
  return folded.replaceAll('ς', 'σ');
}

/**
 * Folds text for comparison: decomposed, lower-cased, without the characters and differences a
 * search ignores (diacritics among them, unless `matchDiacritics`).
 * Two strings match when their folded forms are equal.
 */
export function foldText(text: string, options: TextMatchOptions = {}): string {
  return foldWithOffsets(text, options).folded;
}

interface FoldedText {
  folded: string;
  /** For each UTF-16 unit of `folded`: where the cluster it came from starts in the original text */
  starts: number[];
  /** For each UTF-16 unit of `folded`: where the cluster it came from ends (exclusive) */
  ends: number[];
}

function foldWithOffsets(text: string, options: TextMatchOptions): FoldedText {
  let folded = '';
  const starts: number[] = [];
  const ends: number[] = [];
  for (const cluster of text.matchAll(CLUSTERS)) {
    const foldedCluster = foldCluster(cluster[0], !!options.matchDiacritics);
    folded += foldedCluster;
    for (let i = 0; i < foldedCluster.length; i++) {
      starts.push(cluster.index);
      ends.push(cluster.index + cluster[0].length);
    }
  }
  return {folded, starts, ends};
}

/**
 * Finds the non-overlapping occurrences of `query` in `text` and returns them as offsets into the
 * original `text`, so they can be used for DOM ranges even though matching happens on folded text.
 *
 * A match always covers whole clusters (a base character with its marks): ignoring diacritics,
 * "e" matches all of "é"; matching diacritics, "e" does not match inside "é" at all. Likewise a
 * character that folds to several ("ß", the "ﬁ" ligature) is matched whole or not at all.
 * Ignored characters inside a match (a soft hyphen in a word) are covered by it.
 *
 * Given several queries, the matches of each are combined, in text order, with overlapping ones merged.
 */
export function findTextMatches(text: string, query: string | readonly string[], options: TextMatchOptions = {}): TextMatch[] {
  if (!text) return [];
  const queries = typeof query === 'string' ? [query] : query;
  const needles = [...new Set(queries.map(q => foldText(q, options)))].filter(needle => !!needle);
  if (!needles.length) return [];
  const haystack = foldWithOffsets(text, options);
  if (needles.length === 1) return findNeedle(haystack, needles[0]);
  return mergeOverlapping(needles.flatMap(needle => findNeedle(haystack, needle)));
}

function findNeedle({folded, starts, ends}: FoldedText, needle: string): TextMatch[] {
  function isClusterBoundary(i: number): boolean {
    return i === 0 || i === folded.length || starts[i] !== starts[i - 1];
  }

  const matches: TextMatch[] = [];
  let from = 0;
  while (from <= folded.length - needle.length) {
    const index = folded.indexOf(needle, from);
    if (index < 0) break;
    const endIndex = index + needle.length;
    if (isClusterBoundary(index) && isClusterBoundary(endIndex)) {
      matches.push({start: starts[index], end: ends[endIndex - 1]});
      from = endIndex;
    } else {
      from = index + 1;
    }
  }
  return matches;
}

function mergeOverlapping(matches: TextMatch[]): TextMatch[] {
  const merged: TextMatch[] = [];
  for (const match of matches.sort((a, b) => a.start - b.start || a.end - b.end)) {
    const previous = merged.at(-1);
    if (previous && match.start < previous.end) previous.end = Math.max(previous.end, match.end);
    else merged.push({...match});
  }
  return merged;
}
