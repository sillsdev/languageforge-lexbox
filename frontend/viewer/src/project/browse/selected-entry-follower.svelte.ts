import type {EntryLoaderService, EntryResults} from '$lib/services/entry-loader-service.svelte';
import type {VListHandle} from 'virtua/svelte';
import {watch} from 'runed';

type RowPosition = 'above' | 'below' | 'visible';

type ListHandle = Pick<VListHandle, 'getScrollOffset' | 'getViewportSize' | 'getItemOffset' | 'getItemSize' | 'scrollTo' | 'scrollToIndex'>;
type EntryIndexSource = Pick<EntryLoaderService, 'loading' | 'error' | 'results' | 'latestRefreshId' | 'getOrLoadEntryIndex'>;

interface FollowerDeps {
  list: () => ListHandle | undefined;
  loader: () => EntryIndexSource | undefined;
  selectedEntryId: () => string | undefined;
  /** Identifies the current search; empty when there is none. */
  searchKey: () => string;
}

const OWN_SCROLL_CHECK_MS = 300;
const USER_SCROLL_INPUT_EVENTS = ['wheel', 'touchstart', 'pointerdown', 'keydown'] as const;

/**
 * Decides when the entries list scrolls to the selected entry.
 *
 * The rule: while the selected entry is on screen, the list keeps it there. Once a scroll, search or filter
 * leaves it off screen, the list stays put until the user picks an entry or presses "Show selected".
 * A new search always starts at the top; clearing one doesn't count as a new search.
 *
 * The design: nothing tracks who scrolled, with one exception: scroll input during an index lookup
 * cancels the scroll that would follow it. Whether the entry is on screen is read right before a change
 * could move it, and that decides what happens after the change:
 * - a filter load: read when it starts (`#showAfterLoad`). When it ends, the list scrolls to the entry if it
 *   was on screen and is still in the results, else to the top. A new search goes to the top either way
 * - a data change (onDataChange): once the refresh that includes it lands, the list scrolls to the entry
 *   if it was on screen and has moved
 * - a selection change or showSelected(): always scrolls to the entry
 *
 * "Show selected" is offered whenever the entry is in the results but off screen.
 */
export class SelectedEntryFollower {
  readonly #deps: FollowerDeps;

  /** undefined while not known, -1 when the entry isn't in the results */
  #selectedIndex = $state<number>();
  // virtua's measurements aren't reactive, so scroll and resize bump this to re-read them
  #layoutVersion = $state(0);
  // until a scroll of ours ends, the offset we read is the one from before it
  #ownScrollPending = $state(false);
  #showAfterLoad = true;
  #lastSearchKey: string | undefined;
  /** Bumped by a selection change and a load start, which make a pending lookup stale. */
  #epoch = 0;
  #userInputCount = 0;
  /** Results with a `refreshId` above `afterRefreshId` include the change, or the last one that may have moved the entry. */
  #pendingDataChange: {afterRefreshId: number, epoch: number, selectedMayHaveMoved: boolean} | undefined;
  #ownScrollCheck: ReturnType<typeof setTimeout> | undefined;
  #loadStart: {results: EntryResults | undefined, epoch: number} | undefined;

  // A failed query ends the load: its old results stay on screen and in use.
  readonly #ready = $derived.by(() => {
    const loader = this.#deps.loader();
    return !!this.#deps.list() && !!loader && (!loader.loading || !!loader.error);
  });

  readonly #selectedPosition = $derived.by(() => {
    void this.#layoutVersion;
    void this.#deps.loader()?.results;
    return this.#rowPosition(this.#selectedIndex);
  });

  /** Which way "Show selected" would scroll. Undefined when the entry is on screen or not in the results. */
  readonly showSelectedDirection = $derived(
    this.#ownScrollPending || this.#selectedPosition === 'visible' ? undefined : this.#selectedPosition);

  constructor(deps: FollowerDeps) {
    this.#deps = deps;

    watch(() => deps.selectedEntryId(), (id, previousId) => {
      // a re-notification of the same id (e.g. a dialog's history pop) isn't a new selection
      if (id === previousId) return;
      this.#makeLookupsStale();
      this.#showAfterLoad = true;
      // while loading, the load end below scrolls to it
      if (this.#ready) void this.#scrollToSelected();
    });

    watch(() => [deps.list(), deps.loader(), this.#ready], () => {
      if (this.#ready) this.#loadEnded();
      else this.#loadStarted();
    });

    watch(() => deps.loader()?.results, results => {
      const change = this.#pendingDataChange;
      if (!results || !change || results.refreshId <= change.afterRefreshId) return;
      this.#pendingDataChange = undefined;
      if (change.epoch === this.#epoch) void this.#afterDataChange(change.selectedMayHaveMoved);
    });
  }

  listenForUserScrollInput(elem: HTMLElement): () => void {
    const onInput = () => this.#userInputCount++;
    for (const event of USER_SCROLL_INPUT_EVENTS) elem.addEventListener(event, onInput, {passive: true});
    return () => {
      for (const event of USER_SCROLL_INPUT_EVENTS) elem.removeEventListener(event, onInput);
    };
  }

  /** Returns false when there was nothing to scroll to. */
  showSelected(): Promise<boolean> {
    return this.#scrollToSelected();
  }

  /**
   * Call with every data change the loader refreshes for. Looking the index up filters and sorts the whole entry set,
   * so that only happens when the selected entry may have moved. After any other change the old index is close enough.
   */
  onDataChange(selectedMayHaveMoved: boolean): void {
    const loader = this.#deps.loader();
    if (!loader) return;
    const pending = this.#pendingDataChange;
    const pendingMove = pending?.epoch === this.#epoch && pending.selectedMayHaveMoved;
    this.#pendingDataChange = {
      // an unrelated change must not hold back following a move that a refresh already under way includes
      afterRefreshId: pendingMove && !selectedMayHaveMoved ? pending.afterRefreshId : loader.latestRefreshId,
      epoch: this.#epoch,
      selectedMayHaveMoved: selectedMayHaveMoved || pendingMove,
    };
  }

  onLayoutChange(): void {
    this.#layoutVersion++;
  }

  onScrollEnd(): void {
    this.#ownScrollPending = false;
    this.#layoutVersion++;
  }

  #loadStarted(): void {
    // with the index unknown or a scroll of ours under way there is nothing to read, so the last decision stands
    if (this.#selectedIndex !== undefined && this.#deps.list() && !this.#ownScrollPending) {
      this.#showAfterLoad = this.#rowPosition(this.#selectedIndex) === 'visible';
    }
    this.#makeLookupsStale();
    this.#loadStart = {results: this.#deps.loader()?.results, epoch: this.#epoch};
  }

  #loadEnded(): void {
    const start = this.#loadStart;
    this.#loadStart = undefined;
    // The query went back to the shown one, or failed: nothing on screen changed, unless the selection did.
    if (start && start.results === this.#deps.loader()?.results && start.epoch === this.#epoch) {
      const change = this.#pendingDataChange;
      if (change?.epoch === start.epoch - 1) this.#pendingDataChange = {...change, epoch: this.#epoch};
      void this.#locate();
      return;
    }
    const key = this.#deps.searchKey();
    const newSearch = !!key && this.#lastSearchKey !== undefined && key !== this.#lastSearchKey;
    this.#lastSearchKey = key;
    const id = this.#deps.selectedEntryId();
    if (this.#showAfterLoad && !newSearch && id) {
      // Looking the index up can take a while, and the new results shouldn't sit at the old offset meanwhile.
      if (!this.#deps.loader()?.results?.indexById.has(id)) this.#scrollToTop();
      void this.#scrollToSelected(true);
      return;
    }
    this.#showAfterLoad = false;
    this.#scrollToTop();
    void this.#locate();
  }

  async #afterDataChange(selectedMayHaveMoved: boolean): Promise<void> {
    const id = this.#deps.selectedEntryId();
    const loader = this.#deps.loader();
    if (!id || !loader) return;
    if (!selectedMayHaveMoved) {
      this.#selectedIndex = loader.results?.indexById.get(id) ?? this.#selectedIndex;
      return;
    }
    // #selectedIndex is still where the entry was before the change
    const wasVisible = this.#rowPosition(this.#selectedIndex) === 'visible';
    if (wasVisible) await this.#scrollToSelected();
    else await this.#locate();
  }

  #makeLookupsStale(): void {
    this.#epoch++;
    this.#selectedIndex = undefined;
  }

  /** The only place the selected entry's index is looked up. Returns undefined when the answer is stale. */
  async #locate(): Promise<number | undefined> {
    const id = this.#deps.selectedEntryId();
    const loader = this.#deps.loader();
    if (!id || !loader) return undefined;
    const epoch = this.#epoch;
    let index: number;
    let results: typeof loader.results;
    do {
      // a refresh during the lookup throws its answer away, so ask again
      results = loader.results;
      index = await loader.getOrLoadEntryIndex(id);
      if (epoch !== this.#epoch) return undefined;
    } while (results !== loader.results);
    this.#selectedIndex = index;
    return index;
  }

  async #scrollToSelected(orToTop = false): Promise<boolean> {
    const inputCount = this.#userInputCount;
    const index = await this.#locate();
    // scroll input during the lookup means the user took over
    if (index === undefined || inputCount !== this.#userInputCount) return false;
    if (index < 0) {
      if (orToTop) this.#scrollToTop();
      return false;
    }
    this.#scrollToRow(index);
    return true;
  }

  #scrollToTop(): void {
    const list = this.#deps.list();
    // virtua applies scrollTo late enough to undo a scroll the user starts right after a load, so skip it when it's a no-op.
    if (!list || list.getScrollOffset() === 0) return;
    this.#startOwnScroll(list, () => list.scrollTo(0));
  }

  #scrollToRow(index: number): void {
    const list = this.#deps.list();
    if (!list) return;
    const {top, bottom, viewTop, viewBottom} = this.#rowBounds(list, index);
    if (top >= viewTop && bottom <= viewBottom) return;
    // smooth scrolling lagged
    this.#startOwnScroll(list, () => list.scrollToIndex(index, {align: 'center'}));
  }

  #startOwnScroll(list: ListHandle, scroll: () => void): void {
    this.#ownScrollPending = true;
    const offset = list.getScrollOffset();
    scroll();
    // a scroll that doesn't move the list (e.g. while it's hidden on mobile) never fires onscrollend
    clearTimeout(this.#ownScrollCheck);
    this.#ownScrollCheck = setTimeout(() => {
      if (list.getScrollOffset() === offset) this.#ownScrollPending = false;
    }, OWN_SCROLL_CHECK_MS);
  }

  #rowPosition(index: number | undefined): RowPosition | undefined {
    const list = this.#deps.list();
    if (!list || index === undefined || index < 0) return undefined;
    const {top, bottom, viewTop, viewBottom} = this.#rowBounds(list, index);
    if (bottom <= viewTop) return 'above';
    if (top >= viewBottom) return 'below';
    return 'visible';
  }

  #rowBounds(list: ListHandle, index: number) {
    const viewTop = list.getScrollOffset();
    const top = list.getItemOffset(index);
    return {top, bottom: top + list.getItemSize(index), viewTop, viewBottom: viewTop + list.getViewportSize()};
  }
}
