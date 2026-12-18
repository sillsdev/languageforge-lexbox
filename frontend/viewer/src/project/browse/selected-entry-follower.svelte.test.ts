import {afterEach, describe, expect, it, vi} from 'vitest';

import {SelectedEntryFollower} from './selected-entry-follower.svelte';
import type {EntryResults} from '$lib/services/entry-loader-service.svelte';
import {flushSync} from 'svelte';

const ROW_HEIGHT = 50;
const VIEWPORT_HEIGHT = 300;
const BATCH_SIZE = 50;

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

function makeResults(refreshId: number, ids: string[], loadedIds: string[]): EntryResults {
  return {
    query: {search: '', sort: undefined, gridifyFilter: undefined, matchDiacritics: false},
    count: ids.length,
    entries: new Map(),
    indexById: new Map(loadedIds.map(id => [id, ids.indexOf(id)])),
    refreshId,
  };
}

async function setup({search = '', selectedEntryId = undefined as string | undefined} = {}) {
  let ids = entryIds(100);
  let scrollOffset = 0;
  let latestRefreshId = 0;
  const state = $state({selectedEntryId, search, loading: true, error: undefined as Error | undefined, selectionNotifications: 0});
  let results = $state.raw<EntryResults>();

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
    get error() { return state.error; },
    get results() { return results; },
    get latestRefreshId() { return latestRefreshId; },
    getOrLoadEntryIndex: vi.fn((id: string) => Promise.resolve(ids.indexOf(id))),
  };
  const elem = document.createElement('div');

  let follower!: SelectedEntryFollower;
  cleanup = $effect.root(() => {
    follower = new SelectedEntryFollower({
      list: () => list,
      loader: () => loader,
      selectedEntryId: () => {
        void state.selectionNotifications;
        return state.selectedEntryId;
      },
      searchKey: () => state.search,
    });
    return follower.listenForUserScrollInput(elem);
  });

  /** A query load: like the real loader, the new results come with their first batch of rows. */
  async function load(change: {search?: string, ids?: string[]} = {}) {
    state.loading = true;
    if (change.search !== undefined) state.search = change.search;
    await settle();
    if (change.ids) ids = change.ids;
    results = makeResults(++latestRefreshId, ids, ids.slice(0, BATCH_SIZE));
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
    follower.onLayoutChange();
    follower.onScrollEnd();
    await settle();
  }

  /** A refresh without a loading state; its results land when `land` is called. */
  function startRefresh() {
    const refreshId = ++latestRefreshId;
    return async (change: {ids: string[], loadedIds?: string[]}) => {
      ids = change.ids;
      results = makeResults(refreshId, ids, change.loadedIds ?? []);
      await settle();
    };
  }

  async function dataChange(change: {ids: string[], loadedIds?: string[]}, selectedMayHaveMoved: boolean) {
    follower.onDataChange(selectedMayHaveMoved);
    await startRefresh()(change);
  }

  async function ownScrollEnds() {
    follower.onScrollEnd();
    await settle();
  }

  await load();
  loader.getOrLoadEntryIndex.mockClear();
  return {follower, list, loader, elem, state, load, select, userScrollTo, startRefresh, dataChange, ownScrollEnds, scrollOffset: () => scrollOffset};
}

function entryIds(count: number, first = 0): string[] {
  return Array.from({length: count}, (_, i) => `e${i + first}`);
}

describe('SelectedEntryFollower', () => {
  it('centers a newly selected entry that is far off screen', async () => {
    const {list, select} = await setup();
    await select('e50');
    expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(50, {align: 'center'});
  });

  it('ignores a re-notification of the same selected entry', async () => {
    const {list, state, select, userScrollTo} = await setup();
    await select('e50');
    await userScrollTo(0);
    list.scrollToIndex.mockClear();

    state.selectionNotifications++;
    await settle();

    expect(list.scrollToIndex).not.toHaveBeenCalled();
  });

  it('leaves the list alone when the newly selected entry is already visible', async () => {
    const {list, select} = await setup();
    await select('e3');
    expect(list.scrollToIndex).not.toHaveBeenCalled();
  });

  it('offers Show selected once the entry is scrolled off screen, and scrolls back to it', async () => {
    const {follower, list, select, userScrollTo, ownScrollEnds} = await setup();
    await select('e3');
    expect(follower.showSelectedDirection).toBeUndefined();
    await userScrollTo(1000);
    expect(follower.showSelectedDirection).toBe('above');

    expect(await follower.showSelected()).toBe(true);
    expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(3, {align: 'center'});
    await ownScrollEnds();
    expect(follower.showSelectedDirection).toBeUndefined();
  });

  it('does not offer Show selected while its own scroll to the entry is under way', async () => {
    const {follower, list, select} = await setup();
    // the offset only catches up when the scroll ends
    list.scrollToIndex.mockImplementation(() => {});
    await select('e50');
    expect(list.scrollToIndex).toHaveBeenCalledOnce();
    expect(follower.showSelectedDirection).toBeUndefined();
  });

  it('offers Show selected again when its own scroll never moved the list', async () => {
    const {follower, list, select} = await setup();
    list.scrollToIndex.mockImplementation(() => {});
    await select('e50');
    await new Promise(resolve => setTimeout(resolve, 400));
    flushSync();
    expect(follower.showSelectedDirection).toBe('below');
  });

  it('keeps the last decision when a load starts during its own scroll', async () => {
    const {list, load, select, ownScrollEnds, userScrollTo} = await setup();
    await select('e3');
    await userScrollTo(2000);
    // a scroll back to the entry whose offset hasn't caught up yet still reads as off screen
    list.scrollToIndex.mockImplementation(() => {});
    await select('e4');
    list.scrollToIndex.mockClear();
    await load({ids: entryIds(80)});
    expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(4, {align: 'center'});
    await ownScrollEnds();
  });

  it('reports that there is nothing to show when the entry is not in the results', async () => {
    const {follower, load, select} = await setup();
    await select('e3');
    await load({ids: entryIds(40, 30)});
    expect(await follower.showSelected()).toBe(false);
    expect(follower.showSelectedDirection).toBeUndefined();
  });

  it('keeps an on-screen entry in view after a filter load', async () => {
    const {list, load, select, ownScrollEnds} = await setup();
    await select('e50');
    await ownScrollEnds();
    list.scrollToIndex.mockClear();
    await load({ids: entryIds(40, 30)});
    expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(20, {align: 'center'});
  });

  it('goes to the top while it looks up an on-screen entry beyond the first loaded rows', async () => {
    const {list, loader, load, select, ownScrollEnds, scrollOffset} = await setup();
    await select('e70');
    await ownScrollEnds();
    list.scrollToIndex.mockClear();
    const lookup = Promise.withResolvers<number>();
    loader.getOrLoadEntryIndex.mockReturnValueOnce(lookup.promise);
    await load({ids: entryIds(90, 10)});
    expect(scrollOffset()).toBe(0);
    expect(list.scrollToIndex).not.toHaveBeenCalled();

    lookup.resolve(60);
    await settle();
    expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(60, {align: 'center'});
  });

  it('goes to the top after a filter load when the entry was scrolled off screen', async () => {
    const {list, load, select, userScrollTo, scrollOffset} = await setup();
    await select('e3');
    await userScrollTo(2000);
    await load({ids: entryIds(80)});
    expect(list.scrollToIndex).not.toHaveBeenCalled();
    expect(scrollOffset()).toBe(0);

    // and stays off the entry on later loads
    await userScrollTo(1000);
    await load({ids: entryIds(60)});
    expect(list.scrollToIndex).not.toHaveBeenCalled();
    expect(scrollOffset()).toBe(0);
  });

  it('goes to the top after a filter load that drops the entry from the results', async () => {
    const {list, load, select, ownScrollEnds, scrollOffset} = await setup();
    await select('e50');
    await ownScrollEnds();
    list.scrollToIndex.mockClear();
    await load({ids: entryIds(40)});
    expect(scrollOffset()).toBe(0);

    await ownScrollEnds();
    await load({ids: entryIds(100)});
    expect(list.scrollToIndex).not.toHaveBeenCalled();
    expect(scrollOffset()).toBe(0);
  });

  it('shows an entry selected while a load is under way once the load ends', async () => {
    const {list, state, select, load} = await setup();
    state.loading = true;
    await select('e50');
    expect(list.scrollToIndex).not.toHaveBeenCalled();
    await load();
    expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(50, {align: 'center'});
  });

  it('starts a new search at the top and offers Show selected when the entry is further down', async () => {
    const {follower, list, load, select, ownScrollEnds, scrollOffset} = await setup();
    await select('e50');
    await ownScrollEnds();
    list.scrollToIndex.mockClear();
    await load({search: 'e'});
    expect(scrollOffset()).toBe(0);
    expect(list.scrollToIndex).not.toHaveBeenCalled();
    await ownScrollEnds();
    expect(follower.showSelectedDirection).toBe('below');

    await load({search: ''});
    expect(scrollOffset()).toBe(0);
    expect(list.scrollToIndex).not.toHaveBeenCalled();
    expect(follower.showSelectedDirection).toBe('below');
  });

  it('shows the selected entry when the list first loads with a search', async () => {
    const {list} = await setup({search: 'e', selectedEntryId: 'e50'});
    expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(50, {align: 'center'});
  });

  it('stays at the top when a search is cleared before the entry was found in its results', async () => {
    const {list, loader, load, select, ownScrollEnds, scrollOffset} = await setup();
    await select('e50');
    await ownScrollEnds();
    list.scrollToIndex.mockClear();
    loader.getOrLoadEntryIndex.mockReturnValueOnce(new Promise<number>(() => {}));
    await load({search: 'e'});
    await ownScrollEnds();

    await load({search: ''});
    expect(list.scrollToIndex).not.toHaveBeenCalled();
    expect(scrollOffset()).toBe(0);
  });

  it('starts a new search at the top even when a lookup for the selected entry is still running', async () => {
    const {list, loader, load, select, scrollOffset} = await setup();
    const lookup = Promise.withResolvers<number>();
    loader.getOrLoadEntryIndex.mockReturnValueOnce(lookup.promise);
    await select('e50');
    await load({search: 'e'});
    lookup.resolve(50);
    await settle();
    expect(list.scrollToIndex).not.toHaveBeenCalled();
    expect(scrollOffset()).toBe(0);
  });

  it('does not scroll to the top when a new search finds the list already there', async () => {
    const {list, load, select} = await setup();
    await select('e3');
    await load({search: 'e'});
    expect(list.scrollTo).not.toHaveBeenCalled();
  });

  it('shows the entry in context when a search it was selected in is cleared', async () => {
    const {list, load, select} = await setup();
    await load({search: 'e5', ids: ['e5', 'e50', 'e51']});
    await select('e50');
    expect(list.scrollToIndex).not.toHaveBeenCalled();
    await load({search: '', ids: entryIds(100)});
    expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(50, {align: 'center'});
  });

  it.each(['wheel', 'touchstart', 'pointerdown', 'keydown'])('leaves the list alone on %s during the index lookup', async (event) => {
    const {list, loader, elem, select} = await setup();
    const lookup = Promise.withResolvers<number>();
    loader.getOrLoadEntryIndex.mockReturnValueOnce(lookup.promise);
    await select('e50');
    elem.dispatchEvent(new Event(event));
    lookup.resolve(50);
    await settle();
    expect(list.scrollToIndex).not.toHaveBeenCalled();
  });

  it('stops counting scroll input once the listener is removed', async () => {
    const {follower, list, loader, select} = await setup();
    const other = document.createElement('div');
    follower.listenForUserScrollInput(other)();
    const lookup = Promise.withResolvers<number>();
    loader.getOrLoadEntryIndex.mockReturnValueOnce(lookup.promise);
    await select('e50');
    other.dispatchEvent(new Event('wheel'));
    lookup.resolve(50);
    await settle();
    expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(50, {align: 'center'});
  });

  it('leaves the list alone when the user scrolls during the lookup after a filter load', async () => {
    const {list, loader, elem, select, ownScrollEnds, scrollOffset, load} = await setup();
    await select('e5');
    await ownScrollEnds();
    list.scrollToIndex.mockClear();
    const offset = scrollOffset();

    const lookup = Promise.withResolvers<number>();
    loader.getOrLoadEntryIndex.mockReturnValueOnce(lookup.promise);
    // the filter moved the entry far down, but still within the first batch, so the list doesn't jump to the top first
    await load({ids: [...entryIds(100).filter(id => id !== 'e5').slice(0, 48), 'e5']});
    elem.dispatchEvent(new Event('wheel'));
    lookup.resolve(48);
    await settle();

    expect(list.scrollToIndex).not.toHaveBeenCalled();
    expect(list.scrollTo).not.toHaveBeenCalled();
    expect(scrollOffset()).toBe(offset);
  });

  it('stays put when a search goes back to the shown one before anything loads', async () => {
    const {list, state, select, userScrollTo, scrollOffset} = await setup();
    await select('e3');
    await userScrollTo(1000);
    state.search = 'k';
    state.loading = true;
    await settle();
    state.search = '';
    state.loading = false;
    await settle();
    expect(scrollOffset()).toBe(1000);
    expect(list.scrollTo).not.toHaveBeenCalled();
  });

  it('still follows a moved entry when a search goes back to the shown one before the refresh lands', async () => {
    const {follower, list, state, select, startRefresh} = await setup();
    await select('e3');
    follower.onDataChange(true);
    const landRefresh = startRefresh();
    state.loading = true;
    await settle();
    state.loading = false;
    await settle();
    await landRefresh({ids: [...entryIds(100).filter(id => id !== 'e3'), 'e3']});
    expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(99, {align: 'center'});
  });

  it('scrolls to a newly selected entry while a failed search keeps the old results on screen', async () => {
    const {list, state, select} = await setup();
    state.search = 'k';
    state.loading = true;
    await settle();
    state.error = new Error('boom');
    await settle();
    await select('e50');
    expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(50, {align: 'center'});
  });

  it('ignores a late lookup for an entry that is no longer selected', async () => {
    const {list, loader, select} = await setup();
    const lookup = Promise.withResolvers<number>();
    loader.getOrLoadEntryIndex.mockReturnValueOnce(lookup.promise);
    await select('e50');
    await select('e60');
    lookup.resolve(50);
    await settle();
    expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(60, {align: 'center'});
  });

  it('looks the index up again when a data change lands during the lookup', async () => {
    const {list, loader, select, startRefresh} = await setup();
    const lookup = Promise.withResolvers<number>();
    loader.getOrLoadEntryIndex.mockReturnValueOnce(lookup.promise);
    await select('e50');
    await startRefresh()({ids: entryIds(100)});
    // what the real loader answers once a refresh has replaced the results it asked about
    lookup.resolve(-1);
    await settle();
    expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(50, {align: 'center'});
  });

  describe('after a data change', () => {
    it('does not look the index up again when the selected entry did not change', async () => {
      const {follower, loader, select, userScrollTo, dataChange} = await setup();
      await select('e3');
      await userScrollTo(1000);
      loader.getOrLoadEntryIndex.mockClear();

      await dataChange({ids: ['new', ...entryIds(100)]}, false);
      expect(loader.getOrLoadEntryIndex).not.toHaveBeenCalled();
      expect(follower.showSelectedDirection).toBe('above');
    });

    it('takes the index from the reloaded rows when the selected entry is among them', async () => {
      const {follower, loader, select, userScrollTo, dataChange} = await setup();
      await select('e30');
      await userScrollTo(0);
      expect(follower.showSelectedDirection).toBe('below');
      loader.getOrLoadEntryIndex.mockClear();

      await dataChange({ids: entryIds(70, 28), loadedIds: entryIds(50, 28)}, false);
      expect(loader.getOrLoadEntryIndex).not.toHaveBeenCalled();
      // e30 is now the third row
      expect(follower.showSelectedDirection).toBeUndefined();
    });

    it('follows an on-screen selected entry that moved', async () => {
      const {list, select, dataChange} = await setup();
      await select('e3');
      await dataChange({ids: [...entryIds(100).filter(id => id !== 'e3'), 'e3']}, true);
      expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(99, {align: 'center'});
    });

    it('ignores a data change that finishes after the selection changed', async () => {
      const {follower, list, loader, select, startRefresh} = await setup();
      await select('e3');
      follower.onDataChange(true);
      await select('e4');
      // the change moved e4 far away
      loader.getOrLoadEntryIndex.mockResolvedValue(90);
      await startRefresh()({ids: entryIds(100)});
      expect(list.scrollToIndex).not.toHaveBeenCalled();
    });

    it('waits for the refresh that includes the change', async () => {
      const {follower, list, select, startRefresh} = await setup();
      await select('e3');
      const landEarlierRefresh = startRefresh();
      follower.onDataChange(true);
      await landEarlierRefresh({ids: entryIds(100)});
      expect(list.scrollToIndex).not.toHaveBeenCalled();

      await startRefresh()({ids: [...entryIds(100).filter(id => id !== 'e3'), 'e3']});
      expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(99, {align: 'center'});
    });

    it('does not let an unrelated change hold back following a move', async () => {
      const {follower, list, select, startRefresh} = await setup();
      await select('e3');
      follower.onDataChange(true);
      const landRefreshWithMove = startRefresh();
      follower.onDataChange(false);
      await landRefreshWithMove({ids: [...entryIds(100).filter(id => id !== 'e3'), 'e3']});
      expect(list.scrollToIndex).toHaveBeenCalledExactlyOnceWith(99, {align: 'center'});
    });

    it('stops offering Show selected once the selected entry is deleted', async () => {
      const {follower, list, select, userScrollTo, dataChange, scrollOffset} = await setup();
      await select('e3');
      await userScrollTo(1000);
      expect(follower.showSelectedDirection).toBe('above');
      await dataChange({ids: entryIds(100).filter(id => id !== 'e3')}, true);
      expect(follower.showSelectedDirection).toBeUndefined();
      expect(list.scrollToIndex).not.toHaveBeenCalled();
      expect(scrollOffset()).toBe(1000);
    });

    it('stays put when the selected entry moved while scrolled off screen', async () => {
      const {follower, list, select, userScrollTo, dataChange} = await setup();
      await select('e3');
      await userScrollTo(1000);
      await dataChange({ids: [...entryIds(100).filter(id => id !== 'e3'), 'e3']}, true);
      expect(list.scrollToIndex).not.toHaveBeenCalled();
      expect(follower.showSelectedDirection).toBe('below');
    });
  });
});
