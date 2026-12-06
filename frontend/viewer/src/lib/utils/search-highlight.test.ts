import {afterEach, beforeEach, describe, expect, it, vi} from 'vitest';

import {
  findSearchMatchRanges,
  highlightSearchMatches,
  SEARCH_FIELD_ATTRIBUTE,
  SEARCH_HIGHLIGHT_NAME,
} from './search-highlight';

function render(html: string): HTMLElement {
  const element = document.createElement('div');
  element.innerHTML = html;
  document.body.append(element);
  return element;
}

/** An element marked as showing `field` */
function field(name: string, content: string, tag = 'span'): string {
  return `<${tag} ${SEARCH_FIELD_ATTRIBUTE}="${name}">${content}</${tag}>`;
}

afterEach(() => {
  document.body.replaceChildren();
});

describe('findSearchMatchRanges', () => {
  it('returns a range per match, within the text node it was found in', () => {
    const element = render(`${field('headword', 'Kabáná', 'strong')} ${field('gloss', 'a banana')}`);
    const ranges = findSearchMatchRanges(element, {headword: 'bana', gloss: 'bana'});
    expect(ranges.map(range => range.toString())).toEqual(['báná', 'bana']);
    expect(ranges[0].startContainer).toBe(element.querySelector('strong')!.firstChild);
    expect(ranges[1].startContainer).toBe(element.querySelector('span')!.firstChild);
  });

  it('respects matchDiacritics', () => {
    const element = render(`${field('headword', 'Kabáná')} ${field('gloss', 'a banana')}`);
    const ranges = findSearchMatchRanges(element, {headword: 'bana', gloss: 'bana'}, {matchDiacritics: true});
    expect(ranges.map(range => range.toString())).toEqual(['bana']);
  });

  it('does not match across elements', () => {
    const element = render(field('headword', '<span>ka</span><span>bana</span>'));
    expect(findSearchMatchRanges(element, {headword: 'kabana'})).toEqual([]);
  });

  it('only searches the fields it is given a search for', () => {
    const element = render(`${field('gloss', 'hen')} ${field('definition', 'a female chicken')}`);
    expect(findSearchMatchRanges(element, {gloss: 'en'}).map(range => range.toString())).toEqual(['en']);
    expect(findSearchMatchRanges(element, {definition: 'en'}).map(range => range.toString())).toEqual(['en']);
    expect(findSearchMatchRanges(element, {definition: 'en'})[0].startContainer.nodeValue).toBe('a female chicken');
  });

  it('skips text that is not in a field', () => {
    const element = render(`<sub>En</sub>${field('gloss', 'hen')}<i>pending</i>`);
    expect(findSearchMatchRanges(element, {gloss: 'en'}).map(range => range.startContainer.nodeValue)).toEqual(['hen']);
  });

  it('searches a field through the elements nested in it', () => {
    const element = render(field('gloss', 'a <b>hen</b>'));
    expect(findSearchMatchRanges(element, {gloss: 'en'}).map(range => range.toString())).toEqual(['en']);
  });

  it('searches each field with its own search', () => {
    const element = render(`${field('headword', '-ing')} ${field('gloss', 'forming gerunds')}`);
    const ranges = findSearchMatchRanges(element, {headword: ['-ing', 'ing'], gloss: '-ing'});
    expect(ranges.map(range => range.toString())).toEqual(['-ing']);
  });

  it('ignores a field name it does not know', () => {
    const element = render(field('constructor', 'hen'));
    expect(findSearchMatchRanges(element, {gloss: 'en'})).toEqual([]);
  });
});

describe('highlightSearchMatches', () => {
  it('does nothing where the CSS Custom Highlight API is missing', () => {
    // jsdom has neither CSS.highlights nor Highlight
    expect(globalThis.CSS?.highlights).toBeUndefined();
    const element = render(field('gloss', 'banana'));
    expect(highlightSearchMatches({gloss: 'ban'})(element)).toBeUndefined();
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
      const first = render(field('gloss', 'banana'));
      const second = render(field('gloss', 'Bandana'));
      const cleanupFirst = highlightSearchMatches({gloss: ' ban '})(first);
      const cleanupSecond = highlightSearchMatches({gloss: 'ban'})(second);
      expect(highlighted()).toEqual(['ban', 'Ban']);

      cleanupFirst?.();
      expect(highlighted()).toEqual(['Ban']);
      cleanupSecond?.();
      expect(highlighted()).toEqual([]);
    });

    it('highlights several searches of a field together', () => {
      const element = render(`${field('headword', '-ing', 'strong')} ${field('headword', 'singing')}`);
      const cleanup = highlightSearchMatches({headword: ['-ing', 'ing', ' ']})(element);
      expect(highlighted()).toEqual(['-ing', 'ing', 'ing']);
      cleanup?.();
    });

    it('does nothing for an empty search', () => {
      const element = render(field('gloss', 'banana'));
      expect(highlightSearchMatches({gloss: '  '})(element)).toBeUndefined();
      expect(highlightSearchMatches({gloss: ['', ' ']})(element)).toBeUndefined();
      expect(highlightSearchMatches({})(element)).toBeUndefined();
      expect(highlighted()).toEqual([]);
    });

    it('follows changes to the content', async () => {
      const element = render(field('gloss', 'banana'));
      const gloss = element.querySelector('span')!;
      const cleanup = highlightSearchMatches({gloss: 'an'})(element);
      expect(highlighted()).toEqual(['an', 'an']);

      gloss.firstChild!.nodeValue = 'pan';
      await vi.waitFor(() => expect(highlighted()).toEqual(['an']));

      gloss.append('AN');
      await vi.waitFor(() => expect(highlighted()).toEqual(['an', 'AN']));
      cleanup?.();
    });

    it('follows a change of the field an element shows', async () => {
      const element = render(field('definition', 'banana'));
      const cleanup = highlightSearchMatches({gloss: 'ban'})(element);
      expect(highlighted()).toEqual([]);

      element.querySelector('span')!.setAttribute(SEARCH_FIELD_ATTRIBUTE, 'gloss');
      await vi.waitFor(() => expect(highlighted()).toEqual(['ban']));
      cleanup?.();
    });
  });
});
