import {afterEach, beforeEach, describe, expect, it, vi} from 'vitest';

import {
  findSearchMatchRanges,
  highlightSearchMatches,
  NO_SEARCH_HIGHLIGHT_ATTRIBUTE,
  SEARCH_HIGHLIGHT_NAME,
} from './search-highlight';

function render(html: string): HTMLElement {
  const element = document.createElement('div');
  element.innerHTML = html;
  document.body.append(element);
  return element;
}

afterEach(() => {
  document.body.replaceChildren();
});

describe('findSearchMatchRanges', () => {
  it('returns a range per match, within the text node it was found in', () => {
    const element = render('<strong>Kabáná</strong> <span>a banana</span>');
    const ranges = findSearchMatchRanges(element, 'bana');
    expect(ranges.map(range => range.toString())).toEqual(['báná', 'bana']);
    expect(ranges[0].startContainer).toBe(element.querySelector('strong')!.firstChild);
    expect(ranges[1].startContainer).toBe(element.querySelector('span')!.firstChild);
  });

  it('respects matchDiacritics', () => {
    const element = render('<strong>Kabáná</strong> <span>a banana</span>');
    const ranges = findSearchMatchRanges(element, 'bana', {matchDiacritics: true});
    expect(ranges.map(range => range.toString())).toEqual(['bana']);
  });

  it('does not match across elements', () => {
    const element = render('<span>ka</span><span>bana</span>');
    expect(findSearchMatchRanges(element, 'kabana')).toEqual([]);
  });

  it('skips opted-out elements', () => {
    const element = render(`<sub ${NO_SEARCH_HIGHLIGHT_ATTRIBUTE}><b>En</b></sub><span>hen</span>`);
    expect(findSearchMatchRanges(element, 'en').map(range => range.startContainer.parentElement?.tagName))
      .toEqual(['SPAN']);
  });
});

describe('highlightSearchMatches', () => {
  it('does nothing where the CSS Custom Highlight API is missing', () => {
    // jsdom has neither CSS.highlights nor Highlight
    expect(globalThis.CSS?.highlights).toBeUndefined();
    const element = render('<span>banana</span>');
    expect(highlightSearchMatches('ban')(element)).toBeUndefined();
  });

  describe('with the CSS Custom Highlight API', () => {
    beforeEach(() => {
      vi.stubGlobal('Highlight', Set);
      vi.stubGlobal('CSS', {highlights: new Map<string, Set<Range>>()});
    });

    afterEach(() => {
      vi.unstubAllGlobals();
    });

    function highlighted(): string[] {
      return [...(CSS.highlights.get(SEARCH_HIGHLIGHT_NAME) ?? [])]
        .filter(range => range instanceof Range)
        .map(range => range.toString());
    }

    it('adds its ranges to the shared highlight and removes only its own on cleanup', () => {
      const first = render('<span>banana</span>');
      const second = render('<span>Bandana</span>');
      const cleanupFirst = highlightSearchMatches(' ban ')(first);
      const cleanupSecond = highlightSearchMatches('ban')(second);
      expect(highlighted()).toEqual(['ban', 'Ban']);

      cleanupFirst?.();
      expect(highlighted()).toEqual(['Ban']);
      cleanupSecond?.();
      expect(highlighted()).toEqual([]);
    });

    it('highlights several searches together', () => {
      const element = render('<strong>-ing</strong> <span>singing</span>');
      const cleanup = highlightSearchMatches(['-ing', 'ing', ' '])(element);
      expect(highlighted()).toEqual(['-ing', 'ing', 'ing']);
      cleanup?.();
    });

    it('does nothing for an empty search', () => {
      const element = render('<span>banana</span>');
      expect(highlightSearchMatches('  ')(element)).toBeUndefined();
      expect(highlightSearchMatches(undefined)(element)).toBeUndefined();
      expect(highlighted()).toEqual([]);
    });

    it('follows changes to the content', async () => {
      const element = render('<span>banana</span>');
      const cleanup = highlightSearchMatches('an')(element);
      expect(highlighted()).toEqual(['an', 'an']);

      element.querySelector('span')!.firstChild!.nodeValue = 'pan';
      await vi.waitFor(() => expect(highlighted()).toEqual(['an']));

      element.append('AN');
      await vi.waitFor(() => expect(highlighted()).toEqual(['an', 'AN']));
      cleanup?.();
    });
  });
});
