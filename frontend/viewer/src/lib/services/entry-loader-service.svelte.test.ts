import {afterEach, describe, expect, it, vi} from 'vitest';
import {flushSync} from 'svelte';

import {EntryLoaderService, type EntryQuery} from '$lib/services/entry-loader-service.svelte';
import type {IEntry} from '$lib/dotnet-types';
import type {IMiniLcmJsInvokable} from '$lib/dotnet-types/generated-types/FwLiteShared/Services/IMiniLcmJsInvokable';
import {defaultEntry} from '$lib/utils';
import {SortField} from '$lib/dotnet-types/generated-types/MiniLcm/SortField';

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

function deferred<T>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>(r => { resolve = r; });
  return {promise, resolve};
}

async function createService(allEntries: IEntry[], totalCount = allEntries.length, initialQuery: Partial<EntryQuery> = {}) {
  const api = createMiniLcmApi(allEntries, totalCount);

  let service!: EntryLoaderService;
  let setQuery!: (change: Partial<EntryQuery>) => void;
  const list = {renderedRows: [0, 0] as [number, number]};
  cleanups.push($effect.root(() => {
    let query = $state.raw<EntryQuery>({search: '', sort: undefined, gridifyFilter: undefined, matchDiacritics: false, ...initialQuery});
    setQuery = change => query = {...query, ...change};
    service = new EntryLoaderService(api, {query: () => query, renderedRows: () => list.renderedRows}, BATCH_SIZE);
    return () => service.destroy();
  }));

  await vi.waitFor(() => expect(service.loading).toBe(false));

  return {api, service, setQuery, list};
}

describe('EntryLoaderService', () => {

  afterEach(() => {
    for (const cleanup of cleanups) cleanup();
    cleanups = [];
    vi.useRealTimers();
  });

  describe('first load and query changes', () => {
    it('loads the count and the first batch in one go', async () => {
      const entries = makeEntries(2 * BATCH_SIZE);
      const {api, service} = await createService(entries);

      expect(api.countEntries).toHaveBeenCalledTimes(1);
      expect(api.getEntries).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({offset: 0, count: BATCH_SIZE}));
      expect(service.results?.count).toBe(2 * BATCH_SIZE);
      expect(service.results?.entries.get(0)?.id).toBe('e0');
      expect(service.results?.entries.get(BATCH_SIZE)).toBeUndefined();
    });

    it('queries once when the query is already set at the start', async () => {
      const entries = makeEntries(2 * BATCH_SIZE, 'm');
      const {api} = await createService(entries, entries.length, {search: 'test-search', gridifyFilter: 'MorphType=Prefix'});

      expect(api.countEntries).toHaveBeenCalledExactlyOnceWith(
        'test-search', { filter: { gridifyFilter: 'MorphType=Prefix'}, matchDiacritics: false});
    });

    it('waits for ready before the first load, then loads once with the settled query', async () => {
      const api = createMiniLcmApi(makeEntries(3));
      let service!: EntryLoaderService;
      let ready = $state(false);
      let sortWs = $state<string | undefined>(undefined);
      cleanups.push($effect.root(() => {
        service = new EntryLoaderService(api, {
          query: () => ({search: '', sort: {field: SortField.Headword, dir: 'asc', writingSystem: sortWs}, gridifyFilter: undefined, matchDiacritics: false}),
          renderedRows: () => [0, 0],
          ready: () => ready,
        }, BATCH_SIZE);
        return () => service.destroy();
      }));

      await new Promise(resolve => setTimeout(resolve, 50));
      expect(api.countEntries).not.toHaveBeenCalled();
      expect(service.loading).toBe(true);

      service.refreshSoon();
      await new Promise(resolve => setTimeout(resolve, 700));
      expect(api.countEntries).not.toHaveBeenCalled();

      sortWs = 'seh';
      ready = true;
      await vi.waitFor(() => expect(service.loading).toBe(false));
      // give a wrongly scheduled second refresh time to fire
      await new Promise(resolve => setTimeout(resolve, 400));

      expect(api.countEntries).toHaveBeenCalledOnce();
      expect(api.getEntries).toHaveBeenCalledOnce();
      expect(api.getEntries.mock.calls[0][0]).toMatchObject({order: {writingSystem: 'seh'}});
    });

    it('keeps the previous results, search included, until the new ones are ready', async () => {
      const entries = makeEntries(5);
      const {api, service, setQuery} = await createService(entries);
      const previousResults = service.results;

      const count = deferred<number>();
      api.countEntries.mockReturnValueOnce(count.promise);
      setQuery({search: 'abc'});
      await vi.waitFor(() => expect(api.countEntries).toHaveBeenCalledWith('abc', expect.anything()));

      expect(service.loading).toBe(true);
      expect(service.querying).toBe(true);
      expect(service.results).toBe(previousResults);
      expect(service.results?.query.search).toBe('');

      count.resolve(1);
      await vi.waitFor(() => expect(service.loading).toBe(false));
      expect(service.querying).toBe(false);
      expect(service.results?.query.search).toBe('abc');
      expect(service.results?.count).toBe(1);
    });

    it('stops querying when the search goes back to the shown one before the new results land', async () => {
      const entries = makeEntries(3);
      const {api, service, setQuery} = await createService(entries);
      vi.useFakeTimers();
      const slowCount = deferred<number>();
      const slowRevertCount = deferred<number>();
      api.countEntries.mockReturnValueOnce(slowCount.promise).mockReturnValueOnce(slowRevertCount.promise);
      setQuery({search: 'abc'});
      flushSync();
      await vi.advanceTimersByTimeAsync(150);
      expect(service.querying).toBe(true);

      setQuery({search: ''});
      flushSync();
      await vi.advanceTimersByTimeAsync(150);

      expect(service.querying).toBe(false);
      slowCount.resolve(0);
      slowRevertCount.resolve(entries.length);
    });

    it('loads the top of the new results again, wherever the list was', async () => {
      const entries = makeEntries(4 * BATCH_SIZE);
      const {api, service, setQuery, list} = await createService(entries);
      list.renderedRows = [3 * BATCH_SIZE, 3 * BATCH_SIZE + 10];
      api.searchEntries.mockClear();

      setQuery({search: 'abc'});
      await vi.waitFor(() => expect(service.loading).toBe(false));

      expect(api.searchEntries).toHaveBeenCalledExactlyOnceWith('abc', expect.objectContaining({offset: 0, count: BATCH_SIZE}));
    });

    it('does not query again when the query is replaced by an equal one', async () => {
      const entries = makeEntries(5);
      const {api, service, setQuery} = await createService(entries, entries.length, {sort: {field: SortField.Headword, dir: 'asc'}});

      setQuery({sort: {field: SortField.Headword, dir: 'asc'}});
      await new Promise(resolve => setTimeout(resolve, 300));

      expect(service.loading).toBe(false);
      expect(api.countEntries).toHaveBeenCalledTimes(1);
    });

    it('waits 150ms for the next change of a query, 400ms for a 1-2 character search, and 600ms after a data change', async () => {
      const entries = makeEntries(5);
      const {api, setQuery, service} = await createService(entries);
      vi.useFakeTimers();
      async function countCallsAfter(ms: number) {
        await vi.advanceTimersByTimeAsync(ms);
        return api.countEntries.mock.calls.length;
      }

      setQuery({search: 'abc'});
      flushSync();
      expect(await countCallsAfter(100)).toBe(1);
      setQuery({search: 'abcd'});
      flushSync();
      expect(await countCallsAfter(140)).toBe(1);
      expect(await countCallsAfter(20)).toBe(2);
      expect(api.countEntries).toHaveBeenLastCalledWith('abcd', expect.anything());

      setQuery({search: 'ab'});
      flushSync();
      expect(await countCallsAfter(390)).toBe(2);
      expect(await countCallsAfter(20)).toBe(3);

      service.refreshSoon();
      expect(await countCallsAfter(590)).toBe(3);
      expect(await countCallsAfter(20)).toBe(4);
    });

    it('queries once with the final values when the query changes right after the start', async () => {
      const entries = makeEntries(5);
      const api = createMiniLcmApi(entries);
      cleanups.push($effect.root(() => {
        let query = $state.raw<EntryQuery>({search: '', sort: undefined, gridifyFilter: undefined, matchDiacritics: false});
        const service = new EntryLoaderService(api, {query: () => query, renderedRows: () => [0, 0]}, BATCH_SIZE);
        query = {...query, search: 'abc', gridifyFilter: 'MorphType=Prefix'};
        return () => service.destroy();
      }));

      await vi.waitFor(() => expect(api.countEntries).toHaveBeenCalled());
      await new Promise(resolve => setTimeout(resolve, 300));
      expect(api.countEntries).toHaveBeenCalledExactlyOnceWith('abc', expect.objectContaining({filter: {gridifyFilter: 'MorphType=Prefix'}}));
    });

    it('passes the sort, filter and diacritics option to the api', async () => {
      const entries = makeEntries(5);
      const {api} = await createService(entries, entries.length, {
        search: 'abc',
        sort: {field: SortField.Headword, writingSystem: 'seh', dir: 'desc'},
        gridifyFilter: 'MorphType=Prefix',
        matchDiacritics: true,
      });

      expect(api.searchEntries).toHaveBeenCalledExactlyOnceWith('abc', expect.objectContaining({
        order: {field: SortField.Headword, writingSystem: 'seh', ascending: false},
        filter: {gridifyFilter: 'MorphType=Prefix'},
        matchDiacritics: true,
      }));
      expect(api.countEntries).toHaveBeenCalledExactlyOnceWith('abc', {filter: {gridifyFilter: 'MorphType=Prefix'}, matchDiacritics: true});
    });
  });

  describe('loading rows', () => {
    it('loads the batch a row is in and remembers where each entry is', async () => {
      const entries = makeEntries(2 * BATCH_SIZE);
      const {api, service} = await createService(entries);

      const entry = await service.getOrLoadEntryByIndex(BATCH_SIZE + 1);

      expect(entry?.id).toBe(`e${BATCH_SIZE + 1}`);
      expect(api.getEntries).toHaveBeenLastCalledWith(expect.objectContaining({offset: BATCH_SIZE, count: BATCH_SIZE}));
      expect(service.results?.entries.get(BATCH_SIZE)?.id).toBe(`e${BATCH_SIZE}`);
      expect(await service.getOrLoadEntryIndex(`e${BATCH_SIZE + 1}`)).toBe(BATCH_SIZE + 1);
      expect(api.getEntryIndex).not.toHaveBeenCalled();
    });

    it('asks the api for the index of an entry that is not loaded', async () => {
      const entries = makeEntries(2 * BATCH_SIZE);
      const {api, service} = await createService(entries);

      expect(await service.getOrLoadEntryIndex(`e${BATCH_SIZE + 1}`)).toBe(BATCH_SIZE + 1);
      expect(await service.getOrLoadEntryIndex(`e${BATCH_SIZE + 1}`)).toBe(BATCH_SIZE + 1);
      expect(api.getEntryIndex).toHaveBeenCalledTimes(1);
    });

    it('returns loaded entries without refetching', async () => {
      const entries = makeEntries(2 * BATCH_SIZE);
      const {api, service} = await createService(entries);

      await service.getOrLoadEntryByIndex(0);
      await service.getOrLoadEntryByIndex(BATCH_SIZE);
      await service.getOrLoadEntryByIndex(BATCH_SIZE);

      expect(api.getEntries).toHaveBeenCalledTimes(2); // batch 0 with the first load, then batch 1
    });

    it('deduplicates concurrent index lookups for the same entry', async () => {
      const entries = makeEntries(2 * BATCH_SIZE);
      const {api, service} = await createService(entries);
      const id = `e${BATCH_SIZE + 7}`;

      const indexes = await Promise.all([service.getOrLoadEntryIndex(id), service.getOrLoadEntryIndex(id)]);

      expect(indexes).toEqual([BATCH_SIZE + 7, BATCH_SIZE + 7]);
      expect(api.getEntryIndex).toHaveBeenCalledTimes(1);
    });

    it('does not share an index lookup across a refresh', async () => {
      const entries = makeEntries(120);
      const {api, service} = await createService(entries);
      const previousResults = service.results;
      const staleQuery = Promise.withResolvers<number>();
      api.getEntryIndex.mockReturnValueOnce(staleQuery.promise);
      const first = service.getOrLoadEntryIndex('e100');
      service.refreshSoon();
      await vi.waitFor(() => expect(service.results).not.toBe(previousResults));

      expect(await service.getOrLoadEntryIndex('e100')).toBe(100);
      staleQuery.resolve(100);
      expect(await first).toBe(-1);
      expect(api.getEntryIndex).toHaveBeenCalledTimes(2);
    });

    it('deduplicates concurrent requests for the same batch', async () => {
      const entries = makeEntries(2 * BATCH_SIZE);
      const {api, service} = await createService(entries);
      api.getEntries.mockClear();

      await Promise.all([
        service.loadRow(BATCH_SIZE),
        service.loadRow(BATCH_SIZE + 1),
        service.getOrLoadEntryByIndex(BATCH_SIZE + 2),
      ]);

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

    it('does not blame a pending query for a failed batch of the results on screen', async () => {
      const entries = makeEntries(3 * BATCH_SIZE);
      const {api, service, setQuery} = await createService(entries);
      setQuery({search: 'abc'});
      api.getEntries.mockRejectedValueOnce(new Error('boom'));

      await service.loadRow(BATCH_SIZE);

      expect(service.loading).toBe(true);
      expect(service.error).toBeUndefined();
    });

    it('loads a batch again that came back short of the count', async () => {
      const entries = makeEntries(3);
      // the last entry was deleted between the count and the rows
      const {api, service} = await createService(entries.slice(0, 2), 3);
      expect(service.results?.count).toBe(3);
      api.getEntries.mockClear();

      await service.loadRow(2);

      expect(api.getEntries).toHaveBeenCalledOnce();
    });

    it('loads a lazy batch again that came back short of the count', async () => {
      const entries = makeEntries(2 * BATCH_SIZE);
      const {api, service} = await createService(entries);
      // the last entry was deleted before the batch loaded
      api.getEntries.mockResolvedValueOnce(entries.slice(BATCH_SIZE, 2 * BATCH_SIZE - 1));
      await service.loadRow(2 * BATCH_SIZE - 1);
      expect(service.results?.entries.get(2 * BATCH_SIZE - 1)).toBeUndefined();

      await service.loadRow(2 * BATCH_SIZE - 1);

      expect(api.getEntries).toHaveBeenCalledTimes(3);
      expect(service.results?.entries.get(2 * BATCH_SIZE - 1)?.id).toBe(`e${2 * BATCH_SIZE - 1}`);
    });

    it('retries a batch that failed to load', async () => {
      const entries = makeEntries(3 * BATCH_SIZE);
      const {api, service} = await createService(entries);
      api.getEntries.mockRejectedValueOnce(new Error('boom'));
      await service.loadRow(2 * BATCH_SIZE);
      expect(service.error?.message).toBe('boom');

      await expect(service.getOrLoadEntryByIndex(2 * BATCH_SIZE)).resolves.toEqual(entries[2 * BATCH_SIZE]);
    });

    it('surfaces a failed query on service.error and clears it when a later one succeeds', async () => {
      const entries = makeEntries(3);
      const {api, service, setQuery} = await createService(entries);
      const failure = new Error('boom');
      api.countEntries.mockRejectedValueOnce(failure);

      setQuery({search: 'abc'});
      await vi.waitFor(() => expect(service.error).toBe(failure));
      expect(service.querying).toBe(false);

      setQuery({search: 'abcd'});
      await vi.waitFor(() => expect(service.loading).toBe(false));
      expect(service.error).toBeUndefined();
    });

    it('clears the error as soon as the query changes again', async () => {
      const entries = makeEntries(3);
      const {api, service, setQuery} = await createService(entries);
      vi.useFakeTimers();
      api.countEntries.mockRejectedValueOnce(new Error('boom'));
      setQuery({search: 'abc'});
      flushSync();
      await vi.advanceTimersByTimeAsync(150);
      expect(service.error?.message).toBe('boom');

      setQuery({search: 'abcd'});
      flushSync();

      expect(service.error).toBeUndefined();
      expect(service.loading).toBe(true);
    });

    it('retries a failed query right away and clears the error once it succeeds', async () => {
      const entries = makeEntries(3);
      const {api, service, setQuery} = await createService(entries);
      vi.useFakeTimers();
      api.countEntries.mockRejectedValueOnce(new Error('boom'));
      setQuery({search: 'abc'});
      flushSync();
      await vi.advanceTimersByTimeAsync(150);
      expect(service.error?.message).toBe('boom');

      await service.retry();

      expect(service.error).toBeUndefined();
      expect(service.loading).toBe(false);
      expect(service.results?.query.search).toBe('abc');
    });
  });

  describe('data change refresh', () => {
    it('reloads the rows on screen in a single request, even across two batches', async () => {
      const entries = makeEntries(4 * BATCH_SIZE);
      const {api, service, list} = await createService(entries);
      const previousResults = service.results;
      list.renderedRows = [BATCH_SIZE - 10, BATCH_SIZE + 10];
      api.getEntries.mockClear();

      service.refreshSoon();
      await vi.waitFor(() => expect(service.results).not.toBe(previousResults));

      expect(api.countEntries).toHaveBeenCalledTimes(2);
      expect(api.getEntries).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({offset: 0, count: 2 * BATCH_SIZE}));
    });

    it('reloads only the batch on screen when the list is scrolled down', async () => {
      const entries = makeEntries(10 * BATCH_SIZE);
      const {api, service, list} = await createService(entries);
      const previousResults = service.results;
      list.renderedRows = [3 * BATCH_SIZE, 3 * BATCH_SIZE + 10];
      api.getEntries.mockClear();

      service.refreshSoon();
      await vi.waitFor(() => expect(service.results).not.toBe(previousResults));

      expect(api.getEntries).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({offset: 3 * BATCH_SIZE, count: BATCH_SIZE}));
      expect(service.results?.entries.get(3 * BATCH_SIZE)?.id).toBe(`e${3 * BATCH_SIZE}`);
    });

    it('keeps the old results on screen, with no loading state, until the new ones swap in', async () => {
      const entries = makeEntries(2 * BATCH_SIZE, 'old');
      const {api, service} = await createService(entries);
      const previousResults = service.results;
      expect(previousResults?.entries.get(0)?.id).toBe('old0');

      const rows = deferred<IEntry[]>();
      const count = deferred<number>();
      api.getEntries.mockReturnValueOnce(rows.promise);
      api.countEntries.mockReturnValueOnce(count.promise);

      service.refreshSoon();
      await vi.waitFor(() => expect(api.countEntries).toHaveBeenCalledTimes(2));

      expect(service.results).toBe(previousResults);
      expect(service.loading).toBe(false);
      expect(service.querying).toBe(false);

      count.resolve(entries.length + 1);
      rows.resolve(makeEntries(BATCH_SIZE, 'new'));
      await vi.waitFor(() => expect(service.results).not.toBe(previousResults));

      expect(service.loading).toBe(false);
      expect(service.results?.count).toBe(entries.length + 1);
      expect(service.results?.entries.get(0)?.id).toBe('new0');
    });

    it('collapses a burst of changes into one refresh', async () => {
      const entries = makeEntries(BATCH_SIZE);
      const {api, service} = await createService(entries);
      const previousResults = service.results;

      service.refreshSoon();
      service.refreshSoon();
      service.refreshSoon();
      await vi.waitFor(() => expect(service.results).not.toBe(previousResults));
      // past the data-change delay, so a second refresh would have run
      await new Promise(resolve => setTimeout(resolve, 700));

      expect(api.countEntries).toHaveBeenCalledTimes(2);
    });

    it('refreshes again after a query that was already running when the data changed', async () => {
      const entries = makeEntries(5);
      const {api, service, setQuery} = await createService(entries);

      const count = deferred<number>();
      api.countEntries.mockReturnValueOnce(count.promise);
      setQuery({search: 'abc'});
      await vi.waitFor(() => expect(api.countEntries).toHaveBeenCalledTimes(2));

      // The running query may or may not have seen this change.
      service.refreshSoon();
      // past the data-change delay: restarting the query would throw its work away
      await new Promise(resolve => setTimeout(resolve, 700));
      expect(api.countEntries).toHaveBeenCalledTimes(2);
      count.resolve(1);
      await vi.waitFor(() => expect(service.loading).toBe(false));

      await vi.waitFor(() => expect(api.countEntries).toHaveBeenCalledTimes(3));
      expect(api.countEntries).toHaveBeenLastCalledWith('abc', expect.anything());
    });

    it('does not push back a query change that is waiting to run', async () => {
      const entries = makeEntries(5);
      const {api, service, setQuery} = await createService(entries);

      setQuery({search: 'abc'});
      flushSync();
      service.refreshSoon();

      // well before the data-change delay
      await vi.waitFor(() => expect(api.countEntries).toHaveBeenCalledWith('abc', expect.anything()), {timeout: 400});
    });
  });

  describe('race conditions', () => {
    it('discards a stale count when a newer query overtakes it', async () => {
      const entries = makeEntries(200);
      const {api, service, setQuery} = await createService(entries, 100);

      const slowCount = deferred<number>();
      api.countEntries.mockReturnValueOnce(slowCount.promise);
      setQuery({search: 'first'});
      await vi.waitFor(() => expect(api.countEntries).toHaveBeenCalledTimes(2)); // 1 from the first load, 1 from the query change

      // While the slow query is in flight, the query changes again
      api.countEntries.mockResolvedValue(5);
      setQuery({search: 'second'});
      await vi.waitFor(() => expect(api.countEntries).toHaveBeenCalledTimes(3));

      await vi.waitFor(() => expect(service.loading).toBe(false));
      slowCount.resolve(100);
      await new Promise(resolve => setTimeout(resolve, 20));

      // Should have the new count (5), not the stale one (100)
      expect(service.results?.count).toBe(5);
      expect(service.results?.query.search).toBe('second');
    });

    it('discards a superseded query that finishes before the newer one', async () => {
      const entries = makeEntries(200);
      const {api, service, setQuery} = await createService(entries, 100);

      const oldCount = deferred<number>();
      const newCount = deferred<number>();
      api.countEntries
        .mockReturnValueOnce(oldCount.promise)
        .mockReturnValueOnce(newCount.promise);

      setQuery({search: 'first'});
      await vi.waitFor(() => expect(api.countEntries).toHaveBeenCalledTimes(2));
      setQuery({search: 'second'});
      await vi.waitFor(() => expect(api.countEntries).toHaveBeenCalledTimes(3));

      oldCount.resolve(50);
      await new Promise(resolve => setTimeout(resolve, 20));
      expect(service.results?.count).toBe(100);
      expect(service.loading).toBe(true);
      expect(service.querying).toBe(true);

      newCount.resolve(5);
      await vi.waitFor(() => expect(service.loading).toBe(false));
      expect(service.results?.count).toBe(5);
    });

    it('drops the results of a query that changed while it ran', async () => {
      const entries = makeEntries(200);
      const {api, service, setQuery} = await createService(entries, 100);

      const staleCount = deferred<number>();
      api.countEntries.mockReturnValueOnce(staleCount.promise);
      setQuery({search: 'abc'});
      await vi.waitFor(() => expect(api.countEntries).toHaveBeenCalledTimes(2));
      api.countEntries.mockResolvedValue(5);
      setQuery({search: 'abcd'});
      flushSync();

      // lands before the newer query has even started
      staleCount.resolve(50);
      await new Promise(resolve => setTimeout(resolve, 20));
      expect(service.results?.query.search).toBe('');

      await vi.waitFor(() => expect(service.loading).toBe(false));
      expect(service.results?.query.search).toBe('abcd');
      expect(service.results?.count).toBe(5);
    });

    it('keeps a batch that arrives late out of the newer results', async () => {
      const entries = makeEntries(2 * BATCH_SIZE, 'a');
      const {api, service, setQuery} = await createService(entries);

      // Start loading batch 1 (batch 0 came with the first load); it waits on the slow fetch
      const staleRows = deferred<IEntry[]>();
      api.getEntries.mockReturnValueOnce(staleRows.promise);
      const staleLoad = service.getOrLoadEntryByIndex(BATCH_SIZE);

      const nextEntries = makeEntries(2 * BATCH_SIZE, 'b');
      api.searchEntries
        .mockResolvedValueOnce(nextEntries.slice(0, BATCH_SIZE)) // the new query's first batch
        .mockResolvedValueOnce(nextEntries.slice(BATCH_SIZE, 2 * BATCH_SIZE));
      setQuery({search: 'next'});
      await vi.waitFor(() => expect(service.loading).toBe(false));

      staleRows.resolve(entries.slice(BATCH_SIZE, 2 * BATCH_SIZE));
      expect(await staleLoad).toBeUndefined();

      expect(service.results?.entries.get(BATCH_SIZE)).toBeUndefined();
      const freshResult = await service.getOrLoadEntryByIndex(BATCH_SIZE);
      expect(freshResult?.id).toBe(`b${BATCH_SIZE}`);
    });

    it('does not let a late batch for old results disturb a load for the newer ones', async () => {
      const entries = makeEntries(2 * BATCH_SIZE, 'v');
      const {api, service, setQuery} = await createService(entries);

      const first = deferred<IEntry[]>();
      api.getEntries.mockReturnValueOnce(first.promise);
      const firstLoad = service.getOrLoadEntryByIndex(BATCH_SIZE);

      setQuery({search: 'next'});
      await vi.waitFor(() => expect(service.loading).toBe(false));
      api.searchEntries.mockClear();

      const second = deferred<IEntry[]>();
      api.searchEntries.mockReturnValueOnce(second.promise);
      const secondLoad = service.getOrLoadEntryByIndex(BATCH_SIZE);
      expect(api.searchEntries).toHaveBeenCalledTimes(1);

      // The late batch for the old results must not make the new results look loaded
      first.resolve(entries.slice(BATCH_SIZE, 2 * BATCH_SIZE));
      await firstLoad;

      // A third load reuses the second one, not a new fetch
      const thirdLoad = service.getOrLoadEntryByIndex(BATCH_SIZE);
      expect(api.searchEntries).toHaveBeenCalledTimes(1);

      second.resolve(entries.slice(BATCH_SIZE, 2 * BATCH_SIZE));
      const results = await Promise.all([secondLoad, thirdLoad]);
      expect(results[0]?.id).toBe(`v${BATCH_SIZE}`);
      expect(results[1]?.id).toBe(`v${BATCH_SIZE}`);
    });

    it('answers -1 for an entry index when the results were replaced while asking', async () => {
      const entries = makeEntries(3 * BATCH_SIZE);
      const {api, service, setQuery} = await createService(entries);

      const index = deferred<number>();
      api.getEntryIndex.mockReturnValueOnce(index.promise);
      const lookup = service.getOrLoadEntryIndex(`e${2 * BATCH_SIZE}`);

      setQuery({search: 'next'});
      await vi.waitFor(() => expect(service.loading).toBe(false));
      index.resolve(2 * BATCH_SIZE);

      expect(await lookup).toBe(-1);
    });

    it('loads rows with the query of the results on screen while a newer query waits', async () => {
      const entries = makeEntries(3 * BATCH_SIZE);
      const {api, service, setQuery} = await createService(entries);
      api.getEntries.mockClear();

      setQuery({search: 'abc'});
      await service.getOrLoadEntryByIndex(BATCH_SIZE);
      await service.getOrLoadEntryIndex(`e${2 * BATCH_SIZE}`);

      expect(api.getEntries).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({offset: BATCH_SIZE}));
      expect(api.searchEntries).not.toHaveBeenCalled();
      expect(api.getEntryIndex).toHaveBeenCalledExactlyOnceWith(`e${2 * BATCH_SIZE}`, undefined, expect.anything());
    });

    it('does not run a waiting refresh after it is destroyed', async () => {
      const entries = makeEntries(5);
      const {api, service, setQuery} = await createService(entries);

      setQuery({search: 'abc'});
      flushSync();
      service.destroy();
      await new Promise(resolve => setTimeout(resolve, 300));

      expect(api.countEntries).toHaveBeenCalledTimes(1);
    });

    it('commits nothing after it is destroyed', async () => {
      const entries = makeEntries(5);
      const {api, service, setQuery} = await createService(entries);
      const previousResults = service.results;

      const count = deferred<number>();
      api.countEntries.mockReturnValueOnce(count.promise);
      setQuery({search: 'abc'});
      await vi.waitFor(() => expect(api.countEntries).toHaveBeenCalledTimes(2));

      service.destroy();
      count.resolve(1);
      await new Promise(resolve => setTimeout(resolve, 20));

      expect(service.results).toBe(previousResults);
    });

    it('does not query again after it is destroyed', async () => {
      const {api, service, setQuery} = await createService(makeEntries(5));
      service.destroy();
      setQuery({search: 'abc'});
      service.refreshSoon();
      await new Promise(resolve => setTimeout(resolve, 700));
      expect(api.countEntries).toHaveBeenCalledOnce();
    });

    it('keeps the index of an entry where a batch loaded it while its lookup ran', async () => {
      const entries = makeEntries(2 * BATCH_SIZE);
      const {api, service} = await createService(entries);
      const lookup = deferred<number>();
      api.getEntryIndex.mockReturnValueOnce(lookup.promise);
      const index = service.getOrLoadEntryIndex('e60');
      await service.loadRow(60);
      // the data changed after the batch loaded
      lookup.resolve(61);

      expect(await index).toBe(60);
      expect(service.results?.indexById.get('e60')).toBe(60);
    });

    it('stores no rows past the count, where the list shows the create row', async () => {
      // an entry was created between the count and the rows
      const {service} = await createService(makeEntries(3), 2);
      expect(service.results?.entries.get(2)).toBeUndefined();
    });

    it('does not let a writing system refetch clear an error or refresh', async () => {
      const api = createMiniLcmApi(makeEntries(3));
      let service!: EntryLoaderService;
      const wsFetches = $state({count: 0});
      cleanups.push($effect.root(() => {
        service = new EntryLoaderService(api, {
          query: () => ({search: '', sort: undefined, gridifyFilter: undefined, matchDiacritics: false}),
          renderedRows: () => [0, 0],
          ready: () => wsFetches.count >= 0,
        }, BATCH_SIZE);
        return () => service.destroy();
      }));
      await vi.waitFor(() => expect(service.loading).toBe(false));
      api.countEntries.mockRejectedValueOnce(new Error('boom'));
      await service.retry();
      expect(service.error?.message).toBe('boom');

      wsFetches.count++;
      await new Promise(resolve => setTimeout(resolve, 300));

      expect(service.error?.message).toBe('boom');
      expect(api.countEntries).toHaveBeenCalledTimes(2);
    });
  });
  describe('next entry', () => {
    it('gives the entry after the given one, the first without one, and nothing after the last', async () => {
      const {service} = await createService(makeEntries(3));
      expect((await service.getNextEntry('e0'))?.id).toBe('e1');
      expect((await service.getNextEntry(undefined))?.id).toBe('e0');
      expect((await service.getNextEntry('missing'))?.id).toBe('e0');
      expect(await service.getNextEntry('e2')).toBeUndefined();
    });

    it('looks again in the new results when a refresh lands during the lookup', async () => {
      const entries = makeEntries(3 * BATCH_SIZE);
      const {api, service} = await createService(entries);
      const lookup = deferred<number>();
      api.getEntryIndex.mockReturnValueOnce(lookup.promise);
      const next = service.getNextEntry('e100');

      entries.unshift(makeEntry('new'));
      api.countEntries.mockResolvedValue(entries.length);
      const before = service.results;
      service.refreshSoon();
      await vi.waitFor(() => expect(service.results).not.toBe(before));
      lookup.resolve(100);

      expect((await next)?.id).toBe('e101');
    });
  });
});
