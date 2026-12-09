/**
 * Text folding and substring matching shared by the UI: case-insensitive, canonical-equivalence
 * aware (precomposed and combining spellings compare equal) and optionally diacritic-insensitive.
 * Mirrors the backend search rules (MiniLcm `StringExtensions.DiacriticMatchOptions`) closely
 * enough for display purposes; it is not a collation.
 */

export interface TextMatchOptions {
  /** false (default) ignores nonspacing marks, like the backend's `IgnoreNonSpace` */
  matchDiacritics?: boolean;
}

/** UTF-16 offsets into the original (unfolded) text; `end` is exclusive. */
export interface TextMatch {
  start: number;
  end: number;
}

const NONSPACING_MARKS = /\p{Mn}/gu;
// A code point plus the nonspacing marks that follow it (or stray leading marks). Canonical reordering
// and composition never cross these boundaries, so folding per cluster equals folding the whole string.
// Spacing marks (Mc, e.g. Devanagari vowel signs) start their own cluster, so "क" can match inside "का" like on the backend.
const CLUSTERS = /\P{Mn}\p{Mn}*|\p{Mn}+/gu;

/**
 * Folds text for comparison: NFD, lower-cased, nonspacing marks removed unless `matchDiacritics`.
 * Two strings match when their folded forms are equal.
 */
export function foldText(text: string, options: TextMatchOptions = {}): string {
  const folded = text.normalize('NFD').toLowerCase()
    // toLowerCase picks ς or σ by word position, which would make folding context-dependent
    .replaceAll('ς', 'σ');
  return options.matchDiacritics ? folded : folded.replace(NONSPACING_MARKS, '');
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
    const foldedCluster = foldText(cluster[0], options);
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
 * "e" matches all of "é"; matching diacritics, "e" does not match inside "é" at all.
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
