// PROTOTYPE: the same cases run against the backend matcher in MiniLcm.Tests/TextMatchFixtureTests.cs
import {describe, expect, it} from 'vitest';
import {findTextMatches} from './text-match';
import cases from './text-match.fixture.json';

describe('text-match agrees with the backend (shared fixture)', () => {
  it.each(cases)('$text / $query (matchDiacritics: $matchDiacritics)', ({text, query, matchDiacritics, matches, clientDiffers}: {text: string, query: string, matchDiacritics: boolean, matches: boolean, clientDiffers?: string}) => {
    const found = findTextMatches(text, query, {matchDiacritics}).length > 0;
    // a known difference is asserted too, so closing it (or the backend changing) is noticed
    expect(found).toBe(clientDiffers ? !matches : matches);
  });
});
