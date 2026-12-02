import {afterEach, describe, expect, it, vi} from 'vitest';

import {SelectedEntryFollower} from './selected-entry-follower.svelte';
import {flushSync} from 'svelte';

const ROW_HEIGHT = 50;
const VIEWPORT_HEIGHT = 300;

let cleanup: (() => void) | undefined;
afterEach(() => {
  cleanup?.();
  cleanup = undefined;
});

async function settle(): Promise<void> {
  flushSync();
  await new Promise(resolve => setTimeout(resolve));
  flushSync();
}

async function setup(entryCount = 100) {
  let ids = Array.from({length: entryCount}, (_, i) => `e${i}`);
  let scrollOffset = 0;
  const state = $state({selectedEntryId: undefined as string | undefined, search: '', loading: true, generation: 0});

  const list = {
    getScrollOffset: () => scrollOffset,
    getViewportSize: () => VIEWPORT_HEIGHT,
    getItemOffset: (index: number) => index * ROW_HEIGHT,
    getItemSize: () => ROW_HEIGHT,
    scrollTo: vi.fn((offset: number) => { scrollOffset = offset; }),
    scrollToIndex: vi.fn((index: number) => { scrollOffset = index * ROW_HEIGHT; }),
  };
  const loader = {
    get loading() { return state.loading; },
    get generation() { return state.generation; },
    get totalCount() { return ids.length; },
    getOrLoadEntryIndex: (id: string) => Promise.resolve(ids.indexOf(id)),
    getCachedEntryIndex: (id: string) => ids.includes(id) ? ids.indexOf(id) : undefined,
  };
  const elem = document.createElement('div');

  let follower!: SelectedEntryFollower;
  cleanup = $effect.root(() => {
    follower = new SelectedEntryFollower({
      list: () => list,
      loader: () => loader,
      selectedEntryId: () => state.selectedEntryId,
      searchKey: () => state.search,
    });
    return follower.listenForUserScrollInput(elem);
  });

  async function load(change: {search?: string, ids?: string[]} = {}) {
    state.loading = true;
    if (change.search !== undefined) state.search = change.search;
    await settle();
    if (change.ids) ids = change.ids;
    state.generation++;
    state.loading = false;
    await settle();
  }

  async function select(id: string) {
    state.selectedEntryId = id;
    await settle();
  }

  async function userScrollTo(offset: number) {
    elem.dispatchEvent(new Event('wheel'));
    scrollOffset = offset;
    follower.onScroll();
    follower.onScrollEnd();
    await settle();
  }

  await load();
  return {follower, list, load, select, userScrollTo, scrollOffset: () => scrollOffset};
}

describe('SelectedEntryFollower', () => {
  it('centers a newly selected entry that is off screen', async () => {
    const {list, select} = await setup();
    await select('e50');
    expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(50, {align: 'center'});
  });

  it('leaves the list alone when the newly selected entry is already visible', async () => {
    const {list, select} = await setup();
    await select('e3');
    expect(list.scrollToIndex).not.toHaveBeenCalled();
  });

  it('scrolls just enough when the selection is an expected step', async () => {
    const {follower, list, select} = await setup();
    follower.expectStepTo('e50');
    await select('e50');
    expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(50, {align: 'nearest'});
  });

  it('stops following once the user scrolls the selected entry off screen, until Show selected', async () => {
    const {follower, list, select, userScrollTo} = await setup();
    await select('e3');
    await userScrollTo(1000);
    expect(follower.showSelectedDirection).toBe('above');

    follower.onResize();
    await settle();
    expect(list.scrollToIndex).not.toHaveBeenCalled();

    expect(await follower.showSelected()).toBe(true);
    expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(3, {align: 'center'});
    follower.onScrollEnd();
    flushSync();
    expect(follower.showSelectedDirection).toBeUndefined();
  });

  it('keeps following when a scroll without user input ends off the selected entry', async () => {
    const {follower, select, list} = await setup();
    await select('e3');
    list.scrollTo(1000);
    follower.onScroll();
    follower.onScrollEnd();
    flushSync();
    expect(follower.showSelectedDirection).toBeUndefined();
  });

  it('scrolls a followed entry back when a layout change pushes it off screen', async () => {
    const {follower, list, select} = await setup();
    await select('e3');
    list.scrollTo(1000);
    follower.onScrollEnd();
    follower.onResize();
    await settle();
    expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(3, {align: 'nearest'});
  });

  it('keeps a followed entry centered after a filter load', async () => {
    const {list, load, select, scrollOffset} = await setup();
    await select('e50');
    list.scrollToIndex.mockClear();
    await load({ids: Array.from({length: 40}, (_, i) => `e${i + 30}`)});
    expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(20, {align: 'center'});
    expect(scrollOffset()).toBe(20 * ROW_HEIGHT);
  });

  it('starts a new search at the top and offers Show selected when the entry is further down', async () => {
    const {follower, list, load, select, scrollOffset} = await setup();
    await select('e50');
    list.scrollToIndex.mockClear();
    await load({search: 'e'});
    expect(scrollOffset()).toBe(0);
    expect(list.scrollToIndex).not.toHaveBeenCalled();
    expect(follower.showSelectedDirection).toBe('below');
  });

  it('keeps following after a new search that puts the entry on the first screen', async () => {
    const {follower, load, select, scrollOffset} = await setup();
    await select('e50');
    await load({search: 'e5', ids: ['e5', 'e50', 'e51']});
    expect(scrollOffset()).toBe(0);
    expect(follower.showSelectedDirection).toBeUndefined();
  });
});
