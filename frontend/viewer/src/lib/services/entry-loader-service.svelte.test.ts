import {afterEach, describe, expect, it, vi} from 'vitest';

import {EntryLoaderService, ignoreDebounceCancelled} from '$lib/services/entry-loader-service.svelte';
import type {IEntry} from '$lib/dotnet-types';
import type {IMiniLcmJsInvokable} from '$lib/dotnet-types/generated-types/FwLiteShared/Services/IMiniLcmJsInvokable';
import {defaultEntry} from '$lib/utils';

const BATCH_SIZE = 50;

function makeEntry(id: string, citation?: string): IEntry {
  return {
    ...defaultEntry(),
    id,
    citationForm: citation ? {en: citation} : defaultEntry().citationForm,
  };
}

function makeEntries(total: number, prefix = 'e'): IEntry[] {
  return Array.from({length: total}, (_, i) => makeEntry(`${prefix}${i}`, `${prefix}${i}`));
}

type MiniLcmApiMock = IMiniLcmJsInvokable & {
  countEntries: ReturnType<typeof vi.fn>;
  getEntries: ReturnType<typeof vi.fn>;
  searchEntries: ReturnType<typeof vi.fn>;
  getEntryIndex: ReturnType<typeof vi.fn>;
};

let cleanups: (() => void)[] = [];

function createMiniLcmApi(allEntries: IEntry[], totalCount = allEntries.length): MiniLcmApiMock {
  return ({
    countEntries: vi.fn().mockResolvedValue(totalCount),
    getEntries: vi.fn().mockImplementation((options: {offset: number; count: number}) => {
      return Promise.resolve(allEntries.slice(options.offset, options.offset + options.count));
    }),
    searchEntries: vi.fn().mockImplementation((_query: string, options: {offset: number; count: number}) => {
      return Promise.resolve(allEntries.slice(options.offset, options.offset + options.count));
    }),
    getEntryIndex: vi.fn().mockImplementation((id: string) => {
      return Promise.resolve(allEntries.findIndex(e => e.id === id));
    }),
  } satisfies Pick<IMiniLcmJsInvokable, 'countEntries' | 'getEntries' | 'searchEntries' | 'getEntryIndex'>
  ) as unknown as MiniLcmApiMock;
}

async function createService(allEntries: IEntry[], totalCount = allEntries.length) {
  const api = createMiniLcmApi(allEntries, totalCount);

  let service!: EntryLoaderService;
  cleanups.push($effect.root(() => {
    service = new EntryLoaderService(api, {
      search: () => '',
      sort: () => undefined,
      gridifyFilter: () => undefined,
      matchDiacritics: () => false,
    }, BATCH_SIZE);
    return () => service.destroy();
  }));

  // Wait for initial load triggered by constructor's watch
  await vi.waitFor(() => expect(service.loading).toBe(false));

  return {api, service};
}

describe('EntryLoaderService', () => {

  afterEach(() => {
    for (const cleanup of cleanups) cleanup();
    cleanups = [];
  });

  describe('loading and caching', () => {
    it('loads a batch and caches entries', async () => {
      const entries = makeEntries(3);
      const {api, service} = await createService(entries);

      await service.getOrLoadEntryByIndex(1);

      expect(api.getEntries).toHaveBeenCalledTimes(1);
      expect(service.getCachedEntryByIndex(0)?.id).toBe('e0');
      expect(await service.getOrLoadEntryIndex('e1')).toBe(1);
    });

    it('returns cached entries without refetching', async () => {
      const entries = makeEntries(5);
      const {api, service} = await createService(entries);

      await service.getOrLoadEntryByIndex(0);
      await service.getOrLoadEntryByIndex(0);

      expect(api.getEntries).toHaveBeenCalledTimes(1);
    });

    it('deduplicates concurrent requests for the same batch', async () => {
      const entries = makeEntries(10);
      const {api, service} = await createService(entries, entries.length);

      const promises = [
        service.getOrLoadEntryByIndex(0),
        service.getOrLoadEntryByIndex(0),
        service.getOrLoadEntryByIndex(0),
      ];

      await Promise.all(promises);

      expect(api.getEntries).toHaveBeenCalledTimes(1);
    });

    it('surfaces batch-load failures on service.error so consumers can show a toast', async () => {
      const entries = makeEntries(3);
      const {api, service} = await createService(entries);
      const failure = new Error('boom');
      api.getEntries.mockRejectedValueOnce(failure);

      await expect(service.getOrLoadEntryByIndex(2 * BATCH_SIZE)).rejects.toBe(failure);
      expect(service.error).toBe(failure);
    });
  });

  describe('filter reset', () => {
    it('preloads the first batch with the count so rows render without another fetch', async () => {
      const entries = makeEntries(2 * BATCH_SIZE);
      const {api, service} = await createService(entries);
      api.getEntries.mockClear();

      await service.reset();

      expect(api.getEntries).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({offset: 0, count: BATCH_SIZE}));
      expect(service.getCachedEntryByIndex(0)?.id).toBe('e0');
      expect(service.getCachedEntryByIndex(BATCH_SIZE)).toBeUndefined();
    });

    it('keeps committedSearch on the shown results until the new search commits', async () => {
      const entries = makeEntries(5);
      const api = createMiniLcmApi(entries);
      let service!: EntryLoaderService;
      let setSearch!: (value: string) => void;
      cleanups.push($effect.root(() => {
        let search = $state('');
        setSearch = value => search = value;
        service = new EntryLoaderService(api, {
          search: () => search,
          sort: () => undefined,
          gridifyFilter: () => undefined,
          matchDiacritics: () => false,
        }, BATCH_SIZE);
        return () => service.destroy();
      }));
      await vi.waitFor(() => expect(service.loading).toBe(false));

      let resolveCount!: (value: number) => void;
      api.countEntries.mockReturnValueOnce(new Promise<number>(r => { resolveCount = r; }));
      setSearch('abc');
      await vi.waitFor(() => expect(api.countEntries).toHaveBeenCalledWith('abc', expect.anything()));

      expect(service.loading).toBe(true);
      expect(service.committedSearch).toBe('');

      resolveCount(1);
      await vi.waitFor(() => expect(service.loading).toBe(false));
      expect(service.committedSearch).toBe('abc');
    });
  });

  describe('quiet reset', () => {
    it('loads two adjacent batches in a single request', async () => {
      const entries = makeEntries(4 * BATCH_SIZE);
      const {api, service} = await createService(entries, entries.length);

      // Mark batches 0 and 1 as "relevant" (adjacent)
      service.getCachedEntryByIndex(0);
      service.getCachedEntryByIndex(BATCH_SIZE);

      await service.quietReset();

      expect(api.countEntries).toHaveBeenCalled();
      expect(api.getEntries).toHaveBeenCalledWith(expect.objectContaining({offset: 0, count: 2 * BATCH_SIZE}));
    });

    it('loads only the most recent batch when last two are non-adjacent', async () => {
      const entries = makeEntries(10 * BATCH_SIZE);
      const {api, service} = await createService(entries, entries.length);

      service.getCachedEntryByIndex(0);              // batch 0
      service.getCachedEntryByIndex(3 * BATCH_SIZE); // batch 3

      await service.quietReset();

      expect(api.getEntries).toHaveBeenCalledWith(expect.objectContaining({offset: 3 * BATCH_SIZE, count: BATCH_SIZE}));
    });

    it('does not clear cache before swap (no flicker)', async () => {
      const entries = makeEntries(2 * BATCH_SIZE, 'old');
      const {api, service} = await createService(entries, entries.length);

      // Warm cache with batch 0
      await service.getOrLoadEntryByIndex(0);
      expect(service.getCachedEntryByIndex(0)?.id).toBe('old0');
      const genBefore = service.generation;
      expect(service.loading).toBe(false);

      // Prepare delayed quiet reset response
      let resolveEntries: (value: IEntry[]) => void;
      let resolveCount: (value: number) => void;
      api.getEntries.mockReturnValueOnce(new Promise<IEntry[]>(r => { resolveEntries = r; }));
      api.countEntries.mockReturnValueOnce(new Promise<number>(r => { resolveCount = r; }));

      // Mark batch 0 as relevant
      service.getCachedEntryByIndex(0);

      const quietResetPromise = service.quietReset();

      // Cache remains available during quiet reset
      expect(service.getCachedEntryByIndex(0)?.id).toBe('old0');
      expect(service.loading).toBe(false);

      // Resolve with new entries
      const newEntries = makeEntries(BATCH_SIZE, 'new');
      resolveCount!(entries.length + 1);
      resolveEntries!(newEntries);
      await quietResetPromise;

      expect(service.generation).toBeGreaterThan(genBefore);
      expect(service.totalCount).toBe(entries.length + 1);
      expect(service.getCachedEntryByIndex(0)?.id).toBe('new0');
    });

    it('debounces multiple calls', async () => {
      const entries = makeEntries(BATCH_SIZE);
      const {api, service} = await createService(entries, entries.length);

      // Warm batch 0
      await service.getOrLoadEntryByIndex(0);
      const countBefore = api.countEntries.mock.calls.length;

      // Multiple rapid calls collapse into a single reset after the debounce delay
      await Promise.all([service.quietReset(), service.quietReset(), service.quietReset()]);

      // Should only have called the API once (after the debounce delay)
      expect(api.countEntries.mock.calls.length).toBe(countBefore + 1);
    });
  });

  describe('ignoreDebounceCancelled', () => {
    it('swallows the "Cancelled" rejection useDebounce.cancel() produces', () => {
      expect(ignoreDebounceCancelled('Cancelled')).toBeUndefined();
    });

    it('rethrows any other rejection so genuine errors still surface', () => {
      const failure = new Error('boom');
      expect(() => ignoreDebounceCancelled(failure)).toThrow(failure);
      expect(() => ignoreDebounceCancelled('other')).toThrow('other');
    });
  });

  describe('race conditions', () => {
    it('discards stale count when reset invalidates in-flight fetch', async () => {
      const entries = makeEntries(200);
      const {api, service} = await createService(entries, 100);

      // Set up a slow count fetch that we can control
      let resolveSlowCount: (value: number) => void;
      api.countEntries.mockReturnValueOnce(new Promise<number>(r => { resolveSlowCount = r; }));

      // Start a reset - this triggers the slow count fetch
      const resetPromise = service.reset();

      // Wait for the debounce to fire and the fetch to start
      await vi.waitFor(() => expect(api.countEntries).toHaveBeenCalledTimes(2)); // 1 from init, 1 from reset

      // While the slow fetch is in-flight, trigger another reset
      // This bumps generation, invalidating the in-flight operation
      api.countEntries.mockResolvedValue(5);
      void service.reset();

      // Wait for second reset's debounce to fire
      await vi.waitFor(() => expect(api.countEntries).toHaveBeenCalledTimes(3));

      // Now resolve the stale slow count
      resolveSlowCount!(100);
      await resetPromise;

      // Wait for everything to settle
      await vi.waitFor(() => expect(service.loading).toBe(false));

      // Should have the new count (5), not the stale one (100)
      expect(service.totalCount).toBe(5);
    });

    it('discards a superseded reset that finishes before the newer one', async () => {
      const entries = makeEntries(200);
      const {api, service} = await createService(entries, 100);

      let resolveOldCount: (value: number) => void;
      let resolveNewCount: (value: number) => void;
      api.countEntries
        .mockReturnValueOnce(new Promise<number>(r => { resolveOldCount = r; }))
        .mockReturnValueOnce(new Promise<number>(r => { resolveNewCount = r; }));

      const oldReset = service.reset();
      await vi.waitFor(() => expect(api.countEntries).toHaveBeenCalledTimes(2));
      const newReset = service.reset();
      await vi.waitFor(() => expect(api.countEntries).toHaveBeenCalledTimes(3));

      resolveOldCount!(50);
      await oldReset;
      expect(service.totalCount).toBe(100);
      expect(service.loading).toBe(true);

      resolveNewCount!(5);
      await newReset;
      await vi.waitFor(() => expect(service.loading).toBe(false));
      expect(service.totalCount).toBe(5);
    });

    it('discards stale batch when reset occurs during load', async () => {
      const entries = makeEntries(2 * BATCH_SIZE, 'a');
      const {api, service} = await createService(entries, entries.length);

      // Set up slow entry fetch
      let resolveEntries: (value: IEntry[]) => void;
      api.getEntries.mockReturnValueOnce(new Promise<IEntry[]>(r => { resolveEntries = r; }));

      // Start loading batch 1 (batch 0 is preloaded by the reset; will wait for slow fetch)
      const loadPromise = service.getOrLoadEntryByIndex(BATCH_SIZE);

      // Reset invalidates the in-flight load
      void service.reset();
      const nextEntries = makeEntries(2 * BATCH_SIZE, 'b');
      api.getEntries
        .mockResolvedValueOnce(nextEntries.slice(0, BATCH_SIZE)) // the reset's preload
        .mockResolvedValueOnce(nextEntries.slice(BATCH_SIZE, 2 * BATCH_SIZE));
      api.countEntries.mockResolvedValue(nextEntries.length);

      // Wait for reset to complete
      await vi.waitFor(() => expect(service.loading).toBe(false));

      // Resolve the stale entries
      resolveEntries!(entries.slice(BATCH_SIZE, 2 * BATCH_SIZE));
      const result = await loadPromise;

      // Stale load should return undefined (generation mismatch)
      expect(result).toBeUndefined();

      // Fresh load should get the new entries
      const freshResult = await service.getOrLoadEntryByIndex(BATCH_SIZE);
      expect(freshResult?.id).toBe(`b${BATCH_SIZE}`);
    });

    it('does not allow a stale load to clear a newer pending promise', async () => {
      const entries = makeEntries(2 * BATCH_SIZE, 'v');
      const {api, service} = await createService(entries, entries.length);

      const callsBefore = api.getEntries.mock.calls.length + 1; // +1: the reset preloads batch 0

      // Set up slow first fetch
      let resolveFirst: (value: IEntry[]) => void;
      api.getEntries.mockReturnValueOnce(new Promise<IEntry[]>(r => { resolveFirst = r; }));

      // Start first load
      const firstLoad = service.getOrLoadEntryByIndex(BATCH_SIZE);

      // Reset and wait for it to complete
      void service.reset();
      api.countEntries.mockResolvedValue(entries.length);
      await vi.waitFor(() => expect(service.loading).toBe(false));

      // Set up slow second fetch
      let resolveSecond: (value: IEntry[]) => void;
      api.getEntries.mockReturnValueOnce(new Promise<IEntry[]>(r => { resolveSecond = r; }));

      // Start second load (different generation)
      const secondLoad = service.getOrLoadEntryByIndex(BATCH_SIZE);

      expect(api.getEntries).toHaveBeenCalledTimes(callsBefore + 2);

      // Resolve the stale (first) load - should not affect the new pending promise
      resolveFirst!(entries.slice(BATCH_SIZE, 2 * BATCH_SIZE));

      // Third load should reuse the second pending promise, not trigger a new fetch
      const thirdLoad = service.getOrLoadEntryByIndex(BATCH_SIZE);
      await vi.waitFor(() => expect(api.getEntries).toHaveBeenCalledTimes(callsBefore + 2));

      // Resolve second load
      resolveSecond!(entries.slice(BATCH_SIZE, 2 * BATCH_SIZE));

      const results = await Promise.all([firstLoad, secondLoad, thirdLoad]);

      // First may be undefined (stale), second and third should have data
      expect(results[1]?.id).toBe(`v${BATCH_SIZE}`);
      expect(results[2]?.id).toBe(`v${BATCH_SIZE}`);
    });

    it('refetches count when filters become ready during the initial reset', async () => {
      const entries = makeEntries(2 * BATCH_SIZE, 'm');

      const api = createMiniLcmApi(entries);

      let service!: EntryLoaderService;
      cleanups.push($effect.root(() => {
        let search = $state('');
        let gridifyFilter = $state<string | undefined>(undefined);

        service = new EntryLoaderService(api, {
          search: () => search,
          sort: () => undefined,
          gridifyFilter: () => gridifyFilter,
          matchDiacritics: () => false,
        }, BATCH_SIZE);

        search = 'test-search';
        gridifyFilter = 'MorphType=Prefix';
        return () => service.destroy();
      }));

      await vi.waitFor(() => expect(service.loading).toBe(false));

      expect(api.countEntries).toHaveBeenCalledExactlyOnceWith(
        'test-search', { filter: { gridifyFilter: 'MorphType=Prefix'}, matchDiacritics: false});
    });
  });
});
