// PROTOTYPE (search-more-fields proposal): finds the one field value that explains why an entry is in the search results,
// for rows that do not show a match themselves.
import type {IEntry} from '$lib/dotnet-types';
import {findTextMatches, type TextMatchOptions} from '$lib/utils/text-match';
import {asString} from '$project/data/writing-system-service.svelte';

export type MatchField = 'lexemeForm' | 'citationForm' | 'gloss' | 'definition' | 'example' | 'translation';
export const coreMatchFields: MatchField[] = ['lexemeForm', 'citationForm', 'gloss'];
export const otherMatchFields: MatchField[] = ['definition', 'example', 'translation'];

export interface EntryMatchLine {
  field: MatchField;
  wsId: string;
  /** the value, or a window around the first match when it is long */
  text: string;
}

export interface EntryMatchOptions extends TextMatchOptions {
  /** the search text as typed */
  query: string;
  /** the search text without morph tokens: what lexeme forms are matched with */
  lexemeQuery: string;
  /** the fields the search of this section covers, in priority order */
  fields: readonly MatchField[];
  /** non-audio writing systems, in project order */
  vernacular: readonly string[];
  analysis: readonly string[];
  /** what the row already shows: if one of these has a match, no line is needed */
  visible: readonly (string | undefined)[];
}

const MAX_LENGTH = 80;
// short enough that the match lands inside the two lines the row shows, after the label, on a narrow list
const LEAD = 24;

export function findEntryMatchLine(entry: IEntry, options: EntryMatchOptions): EntryMatchLine | undefined {
  const {query, lexemeQuery, fields, vernacular, analysis, visible} = options;
  if (!query.trim()) return undefined;
  if (visible.some(text => text && findTextMatches(text, [query, lexemeQuery], options).length)) return undefined;

  function* candidates(): Generator<[MatchField, string, string | undefined, string]> {
    for (const field of fields) {
      switch (field) {
        case 'lexemeForm':
          for (const ws of vernacular) yield [field, ws, entry.lexemeForm?.[ws], lexemeQuery];
          break;
        case 'citationForm':
          for (const ws of vernacular) yield [field, ws, entry.citationForm?.[ws], query];
          break;
        case 'gloss':
          for (const sense of entry.senses) for (const ws of analysis) yield [field, ws, sense.gloss?.[ws], query];
          break;
        case 'definition':
          for (const sense of entry.senses) for (const ws of analysis) yield [field, ws, asString(sense.definition?.[ws]), query];
          break;
        case 'example':
          for (const sense of entry.senses) for (const example of sense.exampleSentences)
            for (const ws of vernacular) yield [field, ws, asString(example.sentence?.[ws]), query];
          break;
        case 'translation':
          for (const sense of entry.senses) for (const example of sense.exampleSentences) for (const translation of example.translations)
            for (const ws of analysis) yield [field, ws, asString(translation.text?.[ws]), query];
          break;
      }
    }
  }

  for (const [field, wsId, text, needle] of candidates()) {
    if (!text || !needle) continue;
    const match = findTextMatches(text, needle, options)[0];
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
  return (start > 0 ? '…' : '') + text.slice(start, end) + (end < text.length ? '…' : '');
}

// don't cut between a base character and its combining marks, or inside a surrogate pair
function avoidSplit(text: string, index: number): number {
  while (index < text.length && /[\p{M}\uDC00-\uDFFF]/u.test(text.charAt(index))) index++;
  return index;
}
