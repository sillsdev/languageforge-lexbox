/**
 * EntryLoaderService - On-demand entry loading with batch caching.
 * @see {@link ./ENTRY_LOADER_SERVICE.md} for reset flow diagram.
 */

import {SvelteMap, SvelteSet} from 'svelte/reactivity';
import {useDebounce, watch} from 'runed';

import {DEFAULT_DEBOUNCE_TIME} from '$lib/utils/time';
import type {IEntry} from '$lib/dotnet-types';
import type {IFilterQueryOptions} from '$lib/dotnet-types/generated-types/MiniLcm/IFilterQueryOptions';
import type {IMiniLcmJsInvokable} from '$lib/dotnet-types/generated-types/FwLiteShared/Services/IMiniLcmJsInvokable';
import type {IQueryOptions} from '$lib/dotnet-types/generated-types/MiniLcm/IQueryOptions';
import type {SortConfig} from '$project/browse/sort/options';
import {SortField} from '$lib/dotnet-types/generated-types/MiniLcm/SortField';

interface QueryDeps {
  search: () => string;
  sort: () => SortConfig | undefined;
  gridifyFilter: () => string | undefined;
  matchDiacritics: () => boolean;
  /** Holds back the first load until the other deps have settled, so it isn't thrown away. */
  ready?: () => boolean;
}

const EVENT_DEBOUNCE_MS = 600;


// useDebounce's types don't account for awaiting async callbacks, so we specify
// void (not Promise<void>) to get the correct runtime return type.
type DebouncedVoidFn = ReturnType<typeof useDebounce<[], void>>;

// useDebounce rejects a pending promise with the string "Cancelled" when its
// cancel() supersedes it (a newer reset took over). That's expected control flow,
// not an error; anything else is rethrown so real failures still surface.
export function ignoreDebounceCancelled(reason: unknown): void {
  if (reason === 'Cancelled') return;
  throw reason;
}

export class EntryLoaderService {
  static readonly DEFAULT_GENERATION = 0;

  totalCount = $state<number | undefined>();
  loading = $state(true);
  error = $state<Error | undefined>();

  #generation = $state(-1);
  #latestReset = 0;
  readonly #cache: EntryCache;
  readonly #viewport = new ViewportTracker();
  readonly #pendingIndexLookups = new SvelteMap<string, {gen: number, promise: Promise<number>}>();

  #debouncedFilterReset = useDebounce(() => this.#executeReset(false), DEFAULT_DEBOUNCE_TIME) as unknown as DebouncedVoidFn;
  #debouncedEventReset = useDebounce(() => this.#executeReset(true), EVENT_DEBOUNCE_MS) as unknown as DebouncedVoidFn;
  #filterResetInFlight?: Promise<void>;
  #eventPendingAfterFilterReset = false;
  #initialLoadStarted = false;

  constructor(private readonly api: IMiniLcmJsInvokable, private readonly deps: QueryDeps, private readonly batchSize = 50) {
    this.#cache = new EntryCache(batchSize);

    watch(
      () => [deps.ready?.() ?? true, deps.search(), deps.sort(), deps.gridifyFilter(), deps.matchDiacritics()] as const,
      ([ready]) => {
        if (!ready) return;
        if (!this.#initialLoadStarted) {
          this.#initialLoadStarted = true;
          // initial load (inside the watch so we've waited a tick for deps to get set)
          // I don't entirely understand it, but without setTimeout tests hang with "effect_update_depth_exceeded"
          setTimeout(() => void this.#executeReset(false));
        }
        // an update/change in the deps
        else void this.#scheduleFilterReset();
      }
    );
  }

  get generation(): number {
    return this.#generation;
  }

  destroy(): void {
    this.#debouncedFilterReset.cancel();
    this.#debouncedEventReset.cancel();
    this.#filterResetInFlight = undefined;
    this.#eventPendingAfterFilterReset = false;
    this.#generation++;
  }

  getCachedEntryByIndex(index: number): IEntry | undefined {
    this.#viewport.markViewed(this.#batchFor(index));
    return this.#cache.getByIndex(index);
  }

  async getOrLoadEntryByIndex(index: number): Promise<IEntry | undefined> {
    this.#viewport.markViewed(this.#batchFor(index));

    const cached = this.#cache.getByIndex(index);
    if (cached) return cached;

    const gen = this.#generation;
    await this.#loadBatch(this.#batchFor(index));

    return gen === this.#generation ? this.#cache.getByIndex(index) : undefined;
  }

  getCachedEntryIndex(id: string): number | undefined {
    return this.#cache.getIndexById(id);
  }

  getOrLoadEntryIndex(id: string): Promise<number> {
    const cached = this.#cache.getIndexById(id);
    if (cached !== undefined) return Promise.resolve(cached);

    // getEntryIndex filters and sorts the whole entry set, so concurrent callers share one call
    const gen = this.#generation;
    const pending = this.#pendingIndexLookups.get(id);
    if (pending?.gen === gen) return pending.promise;

    const promise = this.#loadEntryIndex(id, gen).finally(() => {
      if (this.#pendingIndexLookups.get(id)?.promise === promise) this.#pendingIndexLookups.delete(id);
    });
    this.#pendingIndexLookups.set(id, {gen, promise});
    return promise;
  }

  async #loadEntryIndex(id: string, gen: number): Promise<number> {
    const index = await this.api.getEntryIndex(
      id,
      this.deps.search() || undefined,
      this.#buildQueryOptions(0, 0)
    );

    if (gen !== this.#generation) return -1;
    this.#cache.setIndexForId(id, index);
    return index;
  }

  reset(): Promise<void> {
    return this.#scheduleFilterReset();
  }

  quietReset(): Promise<void> {
    if (this.#filterResetInFlight) {
      this.#eventPendingAfterFilterReset = true;
      return this.#filterResetInFlight;
    }
    return this.#scheduleEventReset();
  }

  async #scheduleFilterReset(): Promise<void> {
    this.loading = true;
    this.#debouncedEventReset.cancel();
    this.#eventPendingAfterFilterReset = false;
    // Filter resets take precedence; any entry events that arrive mid-reset are
    // replayed afterward via the eventPendingAfterFilterReset flag to ensure all updates are
    // eventually applied to the shown data.
    const filterResetPromise = this.#debouncedFilterReset().catch(ignoreDebounceCancelled);
    this.#filterResetInFlight = filterResetPromise;
    await this.#filterResetInFlight;
    if (this.#filterResetInFlight === filterResetPromise) {
      this.#filterResetInFlight = undefined;
      if (this.#eventPendingAfterFilterReset) {
        this.#eventPendingAfterFilterReset = false;
        await this.#scheduleEventReset();
      }
    }
  }

  #scheduleEventReset(): Promise<void> {
    return this.#debouncedEventReset().catch(ignoreDebounceCancelled);
  }

  async #executeReset(isQuiet: boolean): Promise<void> {
    const gen = this.#generation;
    // debounced resets can overlap, so only the newest one may commit
    const resetId = ++this.#latestReset;
    const isCurrent = () => gen === this.#generation && resetId === this.#latestReset;
    const batchesToPreload = isQuiet ? this.#viewport.getViewedBatches() : [];
    let success = false;

    try {
      const [count, entries] = await Promise.all([
        this.#fetchCount(),
        batchesToPreload.length > 0
          ? this.#fetchBatchRange(batchesToPreload)
          : Promise.resolve([]),
      ]);

      if (!isCurrent()) return;

      this.#cache.clear();
      if (entries.length > 0) {
        this.#cache.storeBatches(batchesToPreload, entries);
      }

      this.totalCount = count;
      this.error = undefined;
      success = true;
    } catch (e) {
      if (!isCurrent()) return;
      this.error = e instanceof Error ? e : new Error(String(e));
    } finally {
      if (isCurrent()) {
        // a quiet reset may have superseded the initial load
        if (!isQuiet || !this.#filterResetInFlight) {
          this.loading = false;
        }
        if (success) {
          // We intentionally only communicate the reset to listeners once both:
          // (1) the new count is in place and (2) there's no stale data left.
          this.#generation++;
        }
      }
    }
  }

  async #loadBatch(batch: number): Promise<void> {
    if (this.#cache.isBatchLoaded(batch)) return;

    const pending = this.#cache.getPendingBatch(batch);
    if (pending) {
      await pending;
      return;
    }

    const gen = this.#generation;
    const promise = this.#fetchBatch(batch);
    this.#cache.setPendingBatch(batch, promise);

    try {
      const entries = await promise;
      if (gen !== this.#generation) return;
      this.#cache.storeBatches([batch], entries);
    } catch (e) {
      // Surfacing this on the service triggers the top-level error UI + toast in EntriesList.
      if (gen === this.#generation) {
        this.error = e instanceof Error ? e : new Error(String(e));
      }
      throw e;
    } finally {
      this.#cache.clearPendingBatch(batch, promise);
    }
  }

  #fetchCount(): Promise<number> {
    return this.api.countEntries(
      this.deps.search() || undefined,
      this.#buildFilterOptions()
    );
  }

  #fetchBatch(batch: number): Promise<IEntry[]> {
    return this.#fetchRange(batch * this.batchSize, this.batchSize);
  }

  #fetchBatchRange(batches: number[]): Promise<IEntry[]> {
    const start = Math.min(...batches);
    return this.#fetchRange(start * this.batchSize, batches.length * this.batchSize);
  }

  #fetchRange(offset: number, count: number): Promise<IEntry[]> {
    const search = this.deps.search();
    const options = this.#buildQueryOptions(offset, count);
    return search
      ? this.api.searchEntries(search, options)
      : this.api.getEntries(options);
  }

  #buildFilterOptions(): IFilterQueryOptions {
    const filter = this.deps.gridifyFilter();
    return { filter: filter ? { gridifyFilter: filter } : undefined, matchDiacritics: this.deps.matchDiacritics() };
  }

  #buildQueryOptions(offset: number, count: number): IQueryOptions {
    const sort = this.deps.sort();
    return {
      count,
      offset,
      ...this.#buildFilterOptions(),
      order: {
        field: sort?.field ?? SortField.SearchRelevance,
        writingSystem: sort?.writingSystem ?? 'default',
        ascending: sort?.dir !== 'desc',
      },
    };
  }

  #batchFor(index: number): number {
    return Math.floor(index / this.batchSize);
  }
}

class EntryCache {
  #entries = new SvelteMap<number, IEntry>();
  #idToIndex = new SvelteMap<string, number>();
  #pending = new SvelteMap<number, Promise<IEntry[]>>();
  #loaded = new SvelteSet<number>();

  constructor(private readonly batchSize: number) {}

  getByIndex(index: number): IEntry | undefined {
    return this.#entries.get(index);
  }

  getIndexById(id: string): number | undefined {
    return this.#idToIndex.get(id);
  }

  setIndexForId(id: string, index: number): void {
    this.#idToIndex.set(id, index);
  }

  isBatchLoaded(batch: number): boolean {
    return this.#loaded.has(batch);
  }

  getPendingBatch(batch: number): Promise<IEntry[]> | undefined {
    return this.#pending.get(batch);
  }

  setPendingBatch(batch: number, promise: Promise<IEntry[]>): void {
    this.#pending.set(batch, promise);
  }

  clearPendingBatch(batch: number, promise: Promise<IEntry[]>): void {
    if (this.#pending.get(batch) === promise) {
      this.#pending.delete(batch);
    }
  }

  storeBatches(batches: number[], entries: IEntry[]): void {
    batches.sort((a, b) => a - b);

    // ensure batches are consecutive
    for (let i = 1; i < batches.length; i++) {
      if (batches[i] !== batches[i - 1] + 1) {
        throw new Error('Batches must be consecutive');
      }
    }

    if (!batches.length) return;

    const startIndex = batches[0] * this.batchSize;
    for (let i = 0; i < entries.length; i++) {
      this.#entries.set(startIndex + i, entries[i]);
      this.#idToIndex.set(entries[i].id, startIndex + i);
    }
    batches.forEach(b => this.#loaded.add(b));
  }

  clear(): void {
    this.#entries.clear();
    this.#idToIndex.clear();
    this.#pending.clear();
    this.#loaded.clear();
  }
}

class ViewportTracker {
  #current: number | undefined;
  #adjacent: number | undefined;

  markViewed(batch: number): void {
    if (batch < 0) throw new RangeError('Batch must be non-negative');
    if (batch === this.#current) return;

    this.#adjacent = this.#current !== undefined && Math.abs(this.#current - batch) === 1
      ? this.#current
      : undefined;
    this.#current = batch;
  }

  getViewedBatches(): number[] {
    if (this.#current === undefined) return [0];
    if (this.#adjacent === undefined) return [this.#current];
    return [this.#adjacent, this.#current].sort((a, b) => a - b);
  }
}
