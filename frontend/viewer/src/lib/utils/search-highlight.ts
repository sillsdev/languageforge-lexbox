import type {Attachment} from 'svelte/attachments';

import {findTextMatches, type TextMatchOptions} from './text-match';

/** The name styled by `::highlight(search-match)` in app.css */
export const SEARCH_HIGHLIGHT_NAME = 'search-match';

/** Marks an element with the entry field its text shows: `data-search-field="gloss"`. */
export const SEARCH_FIELD_ATTRIBUTE = 'data-search-field';

/** The entry fields a row can show that a search may cover. */
export type SearchField = 'headword' | 'gloss' | 'definition' | 'example' | 'translation';

/**
 * What to highlight in each field: one search or several (e.g. with and without morph tokens).
 * A highlight says "this is why the entry was found", so only the fields the search covered are
 * listed. Text of other fields, and text that is no field at all (labels, writing-system
 * abbreviations, homograph numbers), is never highlighted.
 */
export type FieldSearches = Partial<Record<SearchField, string | readonly string[]>>;

/**
 * The single registered Highlight every attachment adds its ranges to.
 * Undefined where the CSS Custom Highlight API is missing (older WebKit, jsdom): no highlighting there.
 */
function sharedHighlight(): Highlight | undefined {
  if (typeof CSS === 'undefined' || !CSS.highlights || typeof Highlight === 'undefined') return undefined;
  let highlight = CSS.highlights.get(SEARCH_HIGHLIGHT_NAME);
  if (!highlight) {
    highlight = new Highlight();
    CSS.highlights.set(SEARCH_HIGHLIGHT_NAME, highlight);
  }
  return highlight;
}

/**
 * A Range for each occurrence of a field's search in the text of the elements under `root` marked
 * with that field. Each text node is searched on its own, so a match never spans two elements
 * (e.g. the end of a gloss and the start of a definition).
 */
export function findSearchMatchRanges(root: Node, searches: FieldSearches, options: TextMatchOptions = {}): Range[] {
  const ranges: Range[] = [];
  const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
  for (let node = walker.nextNode(); node; node = walker.nextNode()) {
    const field = node.parentElement?.closest(`[${SEARCH_FIELD_ATTRIBUTE}]`)?.getAttribute(SEARCH_FIELD_ATTRIBUTE);
    const search = field && Object.hasOwn(searches, field) ? searches[field as SearchField] : undefined;
    if (!search) continue;
    for (const {start, end} of findTextMatches(node.nodeValue ?? '', search, options)) {
      const range = new Range();
      range.setStart(node, start);
      range.setEnd(node, end);
      ranges.push(range);
    }
  }
  return ranges;
}

/**
 * Highlights the matches of each field's search in the element's text using the CSS Custom
 * Highlight API, which paints ranges without touching the (Svelte-owned) DOM. Follows later changes
 * to the element's content, and removes its ranges when the element goes away.
 *
 * The highlight is decoration only: it adds nothing to the DOM or the accessibility tree, so
 * nothing may depend on it to be understood.
 *
 * Usage: `{@attach highlightSearchMatches({headword: search, gloss: search}, {matchDiacritics})}`
 */
export function highlightSearchMatches(searches: FieldSearches, options: TextMatchOptions = {}): Attachment {
  const trimmed: FieldSearches = {};
  for (const [field, search] of Object.entries(searches)) {
    // the search box value: surrounding whitespace is not part of what the user is looking for
    const queries = (typeof search === 'string' ? [search] : search).map(query => query.trim()).filter(query => !!query);
    if (queries.length) trimmed[field as SearchField] = queries;
  }
  return (element) => {
    if (!Object.keys(trimmed).length) return;
    const highlight = sharedHighlight();
    if (!highlight) return;
    return keepHighlighted(element, highlight, trimmed, options);
  };
}

function keepHighlighted(element: Element, highlight: Highlight, searches: FieldSearches, options: TextMatchOptions): () => void {
  let ranges: Range[] = [];
  function clear() {
    for (const range of ranges) highlight.delete(range);
    ranges = [];
  }
  function update() {
    clear();
    ranges = findSearchMatchRanges(element, searches, options);
    for (const range of ranges) highlight.add(range);
  }

  update();
  const observer = new MutationObserver(update);
  observer.observe(element, {childList: true, subtree: true, characterData: true, attributeFilter: [SEARCH_FIELD_ATTRIBUTE]});
  return () => {
    observer.disconnect();
    clear();
  };
}
