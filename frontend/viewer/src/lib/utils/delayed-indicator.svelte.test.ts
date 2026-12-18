import {afterEach, beforeEach, describe, expect, it, vi} from 'vitest';

import {flushSync} from 'svelte';
import {useDelayedIndicator} from './delayed-indicator.svelte';

const SHOW_DELAY = 400;
const MIN_VISIBLE = 200;

describe('useDelayedIndicator', () => {
  let cleanup: () => void;
  let indicator: {readonly visible: boolean};
  let active = $state(false);

  function setActive(value: boolean) {
    active = value;
    flushSync();
  }

  beforeEach(() => {
    vi.useFakeTimers();
    active = false;
    cleanup = $effect.root(() => {
      indicator = useDelayedIndicator(() => active, {showDelay: SHOW_DELAY, minVisible: MIN_VISIBLE});
    });
    flushSync();
  });

  afterEach(() => {
    cleanup();
    vi.useRealTimers();
  });

  it('stays hidden when the work finishes before the show delay', () => {
    setActive(true);
    vi.advanceTimersByTime(SHOW_DELAY - 1);
    setActive(false);
    vi.advanceTimersByTime(SHOW_DELAY * 2);
    expect(indicator.visible).toBe(false);
  });

  it('shows once the work has lasted the show delay', () => {
    setActive(true);
    vi.advanceTimersByTime(SHOW_DELAY - 1);
    expect(indicator.visible).toBe(false);
    vi.advanceTimersByTime(1);
    expect(indicator.visible).toBe(true);
  });

  it('stays visible for the minimum time when the work finishes right after it shows', () => {
    setActive(true);
    vi.advanceTimersByTime(SHOW_DELAY + 50);
    setActive(false);
    vi.advanceTimersByTime(MIN_VISIBLE - 51);
    expect(indicator.visible).toBe(true);
    vi.advanceTimersByTime(1);
    expect(indicator.visible).toBe(false);
  });

  it('hides at once when it has already been visible long enough', () => {
    setActive(true);
    vi.advanceTimersByTime(SHOW_DELAY + MIN_VISIBLE);
    setActive(false);
    vi.advanceTimersByTime(0);
    expect(indicator.visible).toBe(false);
  });

  it('stays visible when new work starts before it hides', () => {
    setActive(true);
    vi.advanceTimersByTime(SHOW_DELAY + 50);
    setActive(false);
    vi.advanceTimersByTime(MIN_VISIBLE - 100);
    setActive(true);
    vi.advanceTimersByTime(MIN_VISIBLE * 2);
    expect(indicator.visible).toBe(true);
  });
});
