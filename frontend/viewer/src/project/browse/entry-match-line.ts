// Finds the field value that explains why an entry is among the results from definitions and examples,
// for a row that doesn't show the match itself.
import type {IEntry} from '$lib/dotnet-types';
import {findTextMatches, type TextMatchOptions} from '$lib/utils/text-match';
import {asString} from '$project/data/writing-system-service.svelte';

export type MatchField = 'definition' | 'example' | 'translation';

export interface EntryMatchLine {
  field: MatchField;
  wsId: string;
  /** The value, or a window around its first match when it is long. */
  text: string;
}

export interface EntryMatchOptions extends TextMatchOptions {
  /** The search text. */
  query: string;
  /** Non-audio writing systems, in project order. */
  vernacular: readonly string[];
  analysis: readonly string[];
}

const MAX_LENGTH = 80;
// Short enough that the match lands inside the two lines the row shows, after the label, on a narrow list.
const LEAD = 24;

/** The first match in sense order: per sense its definition, then its examples, each followed by its translations. */
export function findEntryMatchLine(entry: IEntry, options: EntryMatchOptions): EntryMatchLine | undefined {
  const query = options.query.trim();
  if (!query) return undefined;
  const {vernacular, analysis} = options;

  function* candidates(): Generator<[MatchField, string, string | undefined]> {
    for (const sense of entry.senses) {
      for (const ws of analysis) yield ['definition', ws, asString(sense.definition?.[ws])];
      for (const example of sense.exampleSentences) {
        for (const ws of vernacular) yield ['example', ws, asString(example.sentence?.[ws])];
        for (const translation of example.translations) {
          for (const ws of analysis) yield ['translation', ws, asString(translation.text?.[ws])];
        }
      }
    }
  }

  for (const [field, wsId, text] of candidates()) {
    if (!text) continue;
    const match = findTextMatches(text, query, options)[0];
    if (match) return {field, wsId, text: snippetAround(text, match.start, match.end)};
  }
  return undefined;
}

/** The whole text when short; otherwise a window that starts a few words before the match. Cuts at spaces where it can. */
export function snippetAround(text: string, matchStart: number, matchEnd: number): string {
  if (text.length <= MAX_LENGTH) return text;
  let start = Math.max(0, matchStart - LEAD);
  if (start > 0) {
    const space = text.indexOf(' ', start);
    start = space >= 0 && space < matchStart ? space + 1 : avoidSplit(text, start);
  }
  let end = Math.min(text.length, Math.max(start + MAX_LENGTH, matchEnd));
  if (end < text.length) {
    const space = text.lastIndexOf(' ', end);
    end = space > matchEnd ? space : avoidSplit(text, end);
  }
  return (start > 0 ? '...' : '') + text.slice(start, end) + (end < text.length ? '...' : '');
}

// Don't cut between a base character and its combining marks, or inside a surrogate pair.
function avoidSplit(text: string, index: number): number {
  while (index < text.length && /[\p{M}\uDC00-\uDFFF]/u.test(text.charAt(index))) index++;
  return index;
}
