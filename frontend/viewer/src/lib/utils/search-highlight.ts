import type {Attachment} from 'svelte/attachments';

import {findTextMatches, type TextMatchOptions} from './text-match';

/** The name styled by `::highlight(search-match)` in app.css */
export const SEARCH_HIGHLIGHT_NAME = 'search-match';

/** Put on an element to keep its text (and its descendants') out of search highlighting. */
export const NO_SEARCH_HIGHLIGHT_ATTRIBUTE = 'data-no-search-highlight';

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
 * A Range for each occurrence of `search` in the text under `root`. Each text node is searched on
 * its own, so a match never spans two elements (e.g. the end of a gloss and the start of a definition).
 */
export function findSearchMatchRanges(root: Node, search: string | readonly string[], options: TextMatchOptions = {}): Range[] {
  const ranges: Range[] = [];
  const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
  for (let node = walker.nextNode(); node; node = walker.nextNode()) {
    const matches = findTextMatches(node.nodeValue ?? '', search, options);
    if (!matches.length || node.parentElement?.closest(`[${NO_SEARCH_HIGHLIGHT_ATTRIBUTE}]`)) continue;
    for (const {start, end} of matches) {
      const range = new Range();
      range.setStart(node, start);
      range.setEnd(node, end);
      ranges.push(range);
    }
  }
  return ranges;
}

/**
 * Highlights every occurrence of `search` in the element's text using the CSS Custom Highlight
 * API, which paints ranges without touching the (Svelte-owned) DOM. Follows later changes to the
 * element's content, and removes its ranges when the element goes away.
 * Several searches (e.g. the query with and without morph tokens) are highlighted together.
 *
 * Usage: `{@attach highlightSearchMatches(search, {matchDiacritics})}`
 */
export function highlightSearchMatches(search: string | readonly string[] | undefined, options: TextMatchOptions = {}): Attachment {
  // the search box value: surrounding whitespace is not part of what the user is looking for
  const queries = (typeof search === 'string' ? [search] : search ?? []).map(query => query.trim()).filter(query => !!query);
  return (element) => {
    if (!queries.length) return;
    const highlight = sharedHighlight();
    if (!highlight) return;
    return keepHighlighted(element, highlight, queries, options);
  };
}

function keepHighlighted(element: Element, highlight: Highlight, queries: readonly string[], options: TextMatchOptions): () => void {
  let ranges: Range[] = [];
  function clear() {
    for (const range of ranges) highlight.delete(range);
    ranges = [];
  }
  function update() {
    clear();
    ranges = findSearchMatchRanges(element, queries, options);
    for (const range of ranges) highlight.add(range);
  }

  update();
  const observer = new MutationObserver(update);
  observer.observe(element, {childList: true, subtree: true, characterData: true});
  return () => {
    observer.disconnect();
    clear();
  };
}
