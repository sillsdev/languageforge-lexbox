import {describe, expect, it} from 'vitest';

import {ScrollOrigin} from './scroll-origin';

function setup() {
  const origin = new ScrollOrigin();
  const elem = document.createElement('div');
  const stopListening = origin.listenForUserInput(elem);
  return {origin, elem, stopListening};
}

describe('ScrollOrigin', () => {
  it('attributes a scroll to the user only when input came before it', () => {
    const {origin, elem} = setup();
    expect(origin.scrollEnded()).toBe(false);
    elem.dispatchEvent(new Event('wheel'));
    expect(origin.scrollEnded()).toBe(true);
    expect(origin.scrollEnded()).toBe(false);
  });

  it('attributes a scroll to us when we started one after the input', () => {
    const {origin, elem} = setup();
    elem.dispatchEvent(new Event('pointerdown'));
    origin.ownScrollStarted();
    expect(origin.scrollInProgress).toBe(true);
    expect(origin.scrollEnded()).toBe(false);
    expect(origin.scrollInProgress).toBe(false);
  });

  it('counts input even when its scroll intent is discarded', () => {
    const {origin, elem} = setup();
    const before = origin.userInputCount;
    elem.dispatchEvent(new Event('keydown'));
    origin.discardUserIntent();
    expect(origin.userInputCount).toBe(before + 1);
    expect(origin.scrollEnded()).toBe(false);
  });

  it('stops listening', () => {
    const {origin, elem, stopListening} = setup();
    stopListening();
    elem.dispatchEvent(new Event('wheel'));
    expect(origin.scrollEnded()).toBe(false);
  });
});
