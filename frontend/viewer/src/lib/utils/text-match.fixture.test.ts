import {describe, expect, it} from 'vitest';

import {findTextMatches} from './text-match';
import cases from './text-match.fixture.json';

interface FixtureCase {
  text: string;
  query: string;
  matchDiacritics: boolean;
  /** The backend's answer, checked by MiniLcm.Tests/TextMatchFixtureTests.cs */
  matches: boolean;
  /** Set where the viewer is known to answer differently: the reason */
  clientDiffers?: string;
}

// The backend decides which entries a search lists; the viewer highlights the matches itself.
// Both run this fixture, so a rule that changes on one side only fails a test.
describe('findTextMatches agrees with the backend (text-match.fixture.json)', () => {
  it.each<FixtureCase>(cases)('"$text" / "$query" (matchDiacritics: $matchDiacritics)', ({text, query, matchDiacritics, matches, clientDiffers}) => {
    const found = findTextMatches(text, query, {matchDiacritics}).length > 0;
    // a known difference is asserted too: closing it has to be recorded in the fixture
    expect(found).toBe(clientDiffers ? !matches : matches);
  });
});
