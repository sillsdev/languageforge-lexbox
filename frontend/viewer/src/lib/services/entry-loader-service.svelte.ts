/**
 * EntryLoaderService - On-demand entry loading with batch caching.
 * @see {@link ./ENTRY_LOADER_SERVICE.md} for the reset flow and what each piece of state means.
 */

import {SvelteMap, SvelteSet} from 'svelte/reactivity';
import {useDebounce, watch} from 'runed';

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
}

// Short because stale results stay visible until the new ones commit, so extra queries don't flicker.
const FILTER_DEBOUNCE_MS = 150;
// 1-2 character searches skip full-text search and can take half a second on large projects, so wait for the next keystroke.
const SHORT_SEARCH_DEBOUNCE_MS = 400;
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

function toError(e: unknown): Error {
  return e instanceof Error ? e : new Error(String(e));
}

export class EntryLoaderService {
  static readonly DEFAULT_GENERATION = 0;

  /** Undefined until the first load commits. */
  totalCount = $state<number | undefined>();
  /** The search the committed results belong to; lags `deps.search` while a reset is pending. */
  committedSearch = $state('');
  /** True from a filter change until its results commit, debounce included. Quiet resets don't set it. */
  loading = $state(true);
  /** True only while a filter reset's query is running, so the debounce is excluded. */
  querying = $state(false);
  error = $state<Error | undefined>();

  // Bumped when a reset commits and on destroy. Async work started under an older generation is dropped.
  #generation = $state(-1);
  #latestReset = 0;
  readonly #cache: EntryCache;
  readonly #viewport = new ViewportTracker();

  #debouncedFilterReset = useDebounce(() => this.#executeReset(false), () => this.#filterDebounceMs()) as unknown as DebouncedVoidFn;
  #debouncedEventReset = useDebounce(() => this.#executeReset(true), EVENT_DEBOUNCE_MS) as unknown as DebouncedVoidFn;
  #filterResetInFlight?: Promise<void>;
  #eventPendingAfterFilterReset = false;

  constructor(private readonly api: IMiniLcmJsInvokable, private readonly deps: QueryDeps, private readonly batchSize = 50) {
    this.#cache = new EntryCache(batchSize);

    watch(
      () => [deps.search(), deps.sort(), deps.gridifyFilter(), deps.matchDiacritics()],
      (_, prev) => {
        // initial load (inside the watch so we've waited a tick for deps to get set)
        // I don't entirely understand it, but without setTimeout tests hang with "effect_update_depth_exceeded"
        if (!prev) setTimeout(() => void this.#executeReset(false));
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

    const isCurrentGeneration = this.#generationCheck();
    await this.#loadBatch(this.#batchFor(index));

    return isCurrentGeneration() ? this.#cache.getByIndex(index) : undefined;
  }

  async getOrLoadEntryIndex(id: string): Promise<number> {
    const cached = this.#cache.getIndexById(id);
    if (cached !== undefined) return cached;

    const isCurrentGeneration = this.#generationCheck();
    const index = await this.api.getEntryIndex(
      id,
      this.deps.search() || undefined,
      this.#buildQueryOptions(0, 0)
    );

    if (!isCurrentGeneration()) return -1;
    this.#cache.setIndexForId(id, index);
    return index;
  }

  /** Filter reset: the query changed, so load the count and the top of the list. */
  reset(): Promise<void> {
    return this.#scheduleFilterReset();
  }

  /** Quiet reset: the data changed under the same query, so refresh what's in view without a loading state. */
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

  #generationCheck(): () => boolean {
    const generation = this.#generation;
    return () => generation === this.#generation;
  }

  async #executeReset(isQuiet: boolean): Promise<void> {
    const isCurrentGeneration = this.#generationCheck();
    // debounced resets can overlap, so only the newest one may commit
    const resetId = ++this.#latestReset;
    const isCurrent = () => isCurrentGeneration() && resetId === this.#latestReset;
    // After a filter reset the list usually shows its top, so batch 0 is what will show.
    // Fetching it with the count lets the new results replace the old ones in one swap.
    const batchesToPreload = isQuiet ? this.#viewport.getViewedBatches() : [0];
    const search = this.deps.search();
    if (!isQuiet) this.querying = true;

    const result = await this.#fetchCountAndBatches(batchesToPreload).catch((e: unknown) => ({error: toError(e)}));
    if (!isCurrent()) return;

    this.querying = false;
    // a quiet reset may have superseded the initial load
    if (!isQuiet || !this.#filterResetInFlight) this.loading = false;

    if ('error' in result) {
      this.error = result.error;
      return;
    }

    // Everything below lands in one update, so the list swaps from the old results to the new ones once.
    this.#cache.clear();
    this.#cache.storeBatches(batchesToPreload, result.entries);
    this.totalCount = result.count;
    this.committedSearch = search;
    this.error = undefined;
    this.#generation++;
  }

  async #loadBatch(batch: number): Promise<void> {
    if (this.#cache.isBatchLoaded(batch)) return;

    const pending = this.#cache.getPendingBatch(batch);
    if (pending) {
      await pending;
      return;
    }

    const isCurrentGeneration = this.#generationCheck();
    const promise = this.#fetchBatch(batch);
    this.#cache.setPendingBatch(batch, promise);

    try {
      const entries = await promise;
      if (!isCurrentGeneration()) return;
      this.#cache.storeBatches([batch], entries);
    } catch (e) {
      // Surfacing this on the service triggers the top-level error UI + toast in EntriesList.
      if (isCurrentGeneration()) this.error = toError(e);
      throw e;
    } finally {
      this.#cache.clearPendingBatch(batch, promise);
    }
  }

  async #fetchCountAndBatches(batches: number[]): Promise<{count: number, entries: IEntry[]}> {
    const [count, entries] = await Promise.all([this.#fetchCount(), this.#fetchBatchRange(batches)]);
    return {count, entries};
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

  #filterDebounceMs(): number {
    const length = this.deps.search().trim().length;
    return length > 0 && length < 3 ? SHORT_SEARCH_DEBOUNCE_MS : FILTER_DEBOUNCE_MS;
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
