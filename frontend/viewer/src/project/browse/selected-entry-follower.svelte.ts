import type {EntryLoaderService} from '$lib/services/entry-loader-service.svelte';
import {ScrollOrigin} from './scroll-origin';
import type {ScrollToIndexAlign} from 'virtua';
import type {VListHandle} from 'virtua/svelte';
import {watch} from 'runed';

type RowPosition = 'above' | 'below' | 'visible';

type ListHandle = Pick<VListHandle, 'getScrollOffset' | 'getViewportSize' | 'getItemOffset' | 'getItemSize' | 'scrollTo' | 'scrollToIndex'>;
type EntryIndexSource = Pick<EntryLoaderService, 'loading' | 'generation' | 'totalCount' | 'getOrLoadEntryIndex' | 'getCachedEntryIndex'>;

interface FollowerDeps {
  list: () => ListHandle | undefined;
  loader: () => EntryIndexSource | undefined;
  selectedEntryId: () => string | undefined;
  /** Identifies the current search; empty when there is none. */
  searchKey: () => string;
}

/**
 * Decides when the entries list scrolls to the selected entry.
 *
 * The rule: while the selected entry is on screen, the list keeps it there. Once a scroll, search or filter
 * leaves it off screen, the list stays put until the user picks an entry or presses "Show selected".
 * A new search always starts at the top.
 *
 * `following` is the state behind the rule. What sets it:
 * - a selection change or showSelected(): on, and the list scrolls to the entry
 * - a finished filter load (#afterLoad): stays on if it was on and the entry is still in the results.
 *   Otherwise, and after any new search, the list goes to the top and follows only if the entry is on the first screen
 * - the end of a user scroll (onScrollEnd): on if the selected row is visible, else off
 *
 * While following, a layout change (onResize) or a change to the selected entry (selectedEntryChanged)
 * that pushes the row off screen scrolls it back.
 *
 * Only the user's scrolls may turn following off, which is what ScrollOrigin is for. Every automatic scroll
 * first awaits an index lookup, and backs off if the user gave input meanwhile.
 */
export class SelectedEntryFollower {
  readonly #deps: FollowerDeps;
  readonly #scrollOrigin = new ScrollOrigin();

  #following = $state(true);
  #selectedIndex = $state(-1);
  // virtua's measurements aren't reactive, so scroll and resize bump this to re-read them
  #layoutVersion = $state(0);
  #stepTargetId: string | undefined;
  #lastSearchKey: string | undefined;

  readonly #selectedPosition = $derived.by(() => {
    void this.#layoutVersion;
    void this.#deps.loader()?.totalCount;
    return this.#rowPosition(this.#selectedIndex);
  });

  /** Which way "Show selected" would scroll. Undefined while following or when the entry isn't in the results. */
  readonly showSelectedDirection = $derived(
    !this.#following && this.#selectedPosition !== 'visible' ? this.#selectedPosition : undefined);

  constructor(deps: FollowerDeps) {
    this.#deps = deps;

    watch(
      () => [deps.selectedEntryId(), deps.loader(), deps.loader()?.generation, deps.loader()?.loading] as const,
      ([id, loader, generation, loading], prev) => {
        if (!id || !loader || loading || generation === undefined || generation < 0) {
          this.#selectedIndex = -1;
          return;
        }
        const quietReset = prev && id === prev[0] && loader === prev[1] && !prev[3];
        if (quietReset) {
          // Another entry changing barely moves this one, so keep the old index (and "Show selected" steady)
          // rather than spend a full-set getEntryIndex query on every change event.
          // selectedEntryChanged and refreshSelectedIndex cover the cases where it may have moved.
          this.#selectedIndex = loader.getCachedEntryIndex(id) ?? this.#selectedIndex;
          return;
        }
        this.#selectedIndex = -1;
        void loader.getOrLoadEntryIndex(id).then(index => {
          if (id === deps.selectedEntryId() && loader === deps.loader() && generation === loader.generation) this.#selectedIndex = index;
        });
      });

    watch(() => deps.selectedEntryId(), (id) => {
      this.#following = true;
      this.#scrollOrigin.discardUserIntent();
      const align: ScrollToIndexAlign = id && id === this.#stepTargetId ? 'nearest' : 'center';
      this.#stepTargetId = undefined;
      if (!id || !deps.list() || deps.loader()?.loading !== false) return;
      void this.#tryToScrollToEntry(id, align);
    });

    watch(() => [deps.list(), deps.loader()?.loading], () => {
      if (!deps.list() || deps.loader()?.loading !== false) return;
      const key = deps.searchKey();
      const searchChanged = this.#lastSearchKey !== undefined && key !== this.#lastSearchKey;
      this.#lastSearchKey = key;
      void this.#afterLoad(!!key && searchChanged);
    });
  }

  listenForUserScrollInput(elem: HTMLElement): () => void {
    return this.#scrollOrigin.listenForUserInput(elem);
  }

  /** Returns false when the selected entry isn't in the list. */
  async showSelected(): Promise<boolean> {
    this.#following = true;
    const id = this.#deps.selectedEntryId();
    if (!id) return false;
    return this.#tryToScrollToEntry(id);
  }

  /** Selecting this entry next is a step from its neighbor, so the list scrolls just enough to show it instead of centering it. */
  expectStepTo(entryId: string | undefined): void {
    this.#stepTargetId = entryId;
  }

  /** Call after a quiet reset when the selected entry may have moved into or out of the results. */
  async refreshSelectedIndex(): Promise<boolean> {
    const id = this.#deps.selectedEntryId();
    const loader = this.#deps.loader();
    if (!id || !loader) return false;
    const index = await loader.getOrLoadEntryIndex(id);
    if (id !== this.#deps.selectedEntryId() || loader !== this.#deps.loader()) return false;
    this.#selectedIndex = index;
    return true;
  }

  /** Call after a quiet reset when the selected entry itself changed, so it may have moved in the sort order. */
  async selectedEntryChanged(): Promise<void> {
    const id = this.#deps.selectedEntryId();
    if (!id || !await this.refreshSelectedIndex()) return;
    if (this.#following) await this.#tryToScrollToEntry(id, 'nearest');
  }

  onScroll(): void {
    this.#layoutVersion++;
  }

  // A shrinking pane or rows rewrapping after a width change must not hide an entry we're following.
  // Rows also get measured mid-scroll, so leave scrolls (the user's or ours) alone.
  onResize(): void {
    this.#layoutVersion++;
    if (this.#scrollOrigin.scrollInProgress) return;
    const id = this.#deps.selectedEntryId();
    if (!this.#following || !id || this.#deps.loader()?.loading !== false) return;
    const position = this.#rowPosition(this.#selectedIndex);
    if (position === 'above' || position === 'below') void this.#tryToScrollToEntry(id, 'nearest');
  }

  onScrollEnd(): void {
    if (!this.#scrollOrigin.scrollEnded()) return;
    const position = this.#rowPosition(this.#selectedIndex);
    if (position) this.#following = position === 'visible';
  }

  async #afterLoad(newSearch: boolean): Promise<void> {
    const id = this.#deps.selectedEntryId();
    if (!newSearch && this.#following && id && await this.#tryToScrollToEntry(id)) return;
    if (id !== this.#deps.selectedEntryId()) return;
    this.#scrollToTop();
    const loader = this.#deps.loader();
    if (!id || !loader) return;
    const inputCount = this.#scrollOrigin.userInputCount;
    const index = await loader.getOrLoadEntryIndex(id);
    const list = this.#deps.list();
    // if the user scrolled meanwhile, onScrollEnd decides
    if (id !== this.#deps.selectedEntryId() || !list || inputCount !== this.#scrollOrigin.userInputCount) return;
    this.#following = index >= 0 && list.getItemOffset(index) < list.getViewportSize();
  }

  #scrollToTop(): void {
    const list = this.#deps.list();
    if (!list) return;
    this.#scrollOrigin.discardUserIntent();
    // virtua applies scrollTo late enough to undo a scroll the user starts right after a load, so skip it when it's a no-op.
    if (list.getScrollOffset() !== 0) {
      this.#scrollOrigin.ownScrollStarted();
      list.scrollTo(0);
    }
  }

  /** Returns false when the entry isn't in the list (or is no longer the selected one). */
  async #tryToScrollToEntry(entryId: string, align: ScrollToIndexAlign = 'center'): Promise<boolean> {
    const loader = this.#deps.loader();
    if (!loader || !this.#deps.list()) return false;

    const inputCount = this.#scrollOrigin.userInputCount;
    const index = await loader.getOrLoadEntryIndex(entryId);
    if (entryId !== this.#deps.selectedEntryId()) return false;
    // the user took over during the lookup; true so callers don't fall back to scrolling to the top
    if (inputCount !== this.#scrollOrigin.userInputCount) return true;
    if (index < 0) return false;
    const list = this.#deps.list();
    if (!list) return false; // may have unmounted during the await

    const visibleStart = list.getScrollOffset();
    const visibleEnd = visibleStart + list.getViewportSize();
    const itemStart = list.getItemOffset(index);
    const itemEnd = itemStart + list.getItemSize(index);

    if (itemStart < visibleStart || itemEnd > visibleEnd) {
      this.#scrollOrigin.ownScrollStarted();
      //using smooth scroll caused lag, maybe only do it if scrolling a short distance?
      list.scrollToIndex(index, {align});
    }
    return true;
  }

  #rowPosition(index: number): RowPosition | undefined {
    const list = this.#deps.list();
    if (!list || index < 0) return undefined;
    const visibleStart = list.getScrollOffset();
    const visibleEnd = visibleStart + list.getViewportSize();
    const itemStart = list.getItemOffset(index);
    const itemEnd = itemStart + list.getItemSize(index);
    if (itemEnd <= visibleStart) return 'above';
    if (itemStart >= visibleEnd) return 'below';
    return 'visible';
  }
}
