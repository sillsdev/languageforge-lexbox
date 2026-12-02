<script lang="ts">
  import {type IEntry, type IPartOfSpeech, type IPublication, type ISemanticDomain} from '$lib/dotnet-types';
  import {Debounced, watch} from 'runed';
  import EntryRow from './EntryRow.svelte';
  import Button from '$lib/components/ui/button/button.svelte';
  import ListItem from '$lib/components/ListItem.svelte';
  import {cn} from '$lib/utils';
  import {t} from 'svelte-i18n-lingui';
  import DevContent from '$lib/layout/DevContent.svelte';
  import PrimaryNewEntryButton from '../PrimaryNewEntryButton.svelte';
  import {useDialogsService} from '$lib/services/dialogs-service';
  import {useProjectEventBus} from '$lib/services/event-bus';
  import EntryMenu from './EntryMenu.svelte';
  import FabContainer from '$lib/components/fab/fab-container.svelte';
  import {VList, type VListHandle} from 'virtua/svelte';
  import type {ScrollToIndexAlign} from 'virtua';
  import type {SortConfig} from './sort/options';
  import {AppNotification} from '$lib/notifications/notifications';
  import {Icon} from '$lib/components/ui/icon';
  import {useProjectContext} from '$project/project-context.svelte';
  import Delayed from '$lib/components/Delayed.svelte';
  import {EntryLoaderService} from '$lib/services/entry-loader-service.svelte';
  import {onDestroy, untrack} from 'svelte';
  import {useViewService} from '$lib/views/view-service.svelte';
  import {useWritingSystemService} from '$project/data';
  import {pt} from '$lib/views/view-text';
  import {useFeatures} from '$lib/services/feature-service';

  let {
    search = '',
    selectedEntryId = undefined,
    publication = undefined,
    partOfSpeech = undefined,
    semanticDomain = undefined,
    sort,
    onSelectEntry,
    gridifyFilter = undefined,
    matchDiacritics = $bindable(false),
    previewDictionary = false,
    disableNewEntry = false,
    entryCount = $bindable(null),
  }: {
    search?: string;
    selectedEntryId?: string;
    publication?: IPublication;
    partOfSpeech?: IPartOfSpeech;
    semanticDomain?: ISemanticDomain;
    sort?: SortConfig;
    onSelectEntry: (entry?: IEntry) => void;
    gridifyFilter?: string;
    matchDiacritics?: boolean;
    previewDictionary?: boolean,
    disableNewEntry?: boolean,
    entryCount?: number | null,
  } = $props();
  const projectContext = useProjectContext();
  const miniLcmApi = $derived(projectContext.maybeApi);
  const dialogsService = useDialogsService();
  const projectEventBus = useProjectEventBus();
  const viewService = useViewService();
  const writingSystemService = useWritingSystemService();
  const features = useFeatures();

  // The closures maybe need to be created OUTSIDE untrack so they maintain reactivity
  const deps = {
    search: () => search,
    sort: () => sort,
    gridifyFilter: () => gridifyFilter,
    matchDiacritics: () => matchDiacritics,
  };

  let entryLoader = $derived(!miniLcmApi ? undefined : untrack(() => new EntryLoaderService(miniLcmApi, deps)));
  const displayedEntryCount = $derived(entryLoader?.totalCount ?? 0);

  // Destroy the previous entryLoader when a new one is created
  watch(
    () => entryLoader,
    (_current, previous) => previous?.destroy()
  );

  onDestroy(() => entryLoader?.destroy());

  // Debounce the loading state for smoother UI
  const loading = new Debounced(() => entryLoader?.loading ?? true, 0);

  // Keep entryCount in sync
  $effect(() => {
    entryCount = entryLoader?.totalCount ?? null;
  });

  // A change can move an entry in the sort order or in/out of the current filter,
  // so we re-query the visible range once rather than patch rows per entry.
  projectEventBus.onEntriesChanged(({changedEntryIds}) => {
    void entryLoader?.quietReset().then(async () => {
      const id = selectedEntryId;
      if (!id || !changedEntryIds.includes(id)) return;
      if (!await refreshSelectedIndex(id)) return;
      // follow the selected entry if it "jumps"/reorders
      if (followSelected) await tryToScrollToEntry(id, 'nearest');
    });
  });

  // Only a comment-filtered list can change on a comment event.
  projectEventBus.onCommentsChanged(() => {
    if (!gridifyFilter?.includes('Comment')) return;
    // a comment can move the selected entry into or out of the results
    void entryLoader?.quietReset().then(async () => {
      if (selectedEntryId) await refreshSelectedIndex(selectedEntryId);
    });
  });

  $effect(() => {
    if (entryLoader?.error) {
      AppNotification.error($t`Failed to load entries`, entryLoader.error.message);
    }
  });

  // Generate a random number of skeleton rows
  const skeletonRowCount = Math.ceil(Math.random() * 3) + 3;

  const canCreateFromSearch = $derived(search?.trim() && !disableNewEntry && features.write);
  const showTerminalCreateRow = $derived(canCreateFromSearch && displayedEntryCount > 0);

  type ListRow = {key: string, index: number, create?: boolean};
  const rows: ListRow[] = $derived.by(() => {
    if (entryLoader?.totalCount === undefined) {
      return Array.from({length: skeletonRowCount}, (_, i) => ({key: `skeleton-${i}`, index: i}));
    }
    const generation = entryLoader.generation;
    const entryRows: ListRow[] = Array.from({length: displayedEntryCount}, (_, i) => ({key: `${generation}-${i}`, index: i}));
    if (showTerminalCreateRow) {
      entryRows.push({key: `${generation}-create`, index: displayedEntryCount, create: true});
    }
    return entryRows;
  });

  async function handleNewEntry(headword: string | undefined = undefined) {
    const wsId = sort?.writingSystem ?? writingSystemService.viewVernacularNoAudio(viewService.currentView)[0]?.wsId;
    const entry = await dialogsService.createNewEntry(headword ? {text: headword, wsId} : undefined, {
      publishIn: publication ? [publication] : [],
    }, {
      semanticDomains: semanticDomain ? [semanticDomain] : [],
      partOfSpeech: partOfSpeech,
    });
    if (!entry) return;
    onSelectEntry(entry);
  }

  let vList = $state<VListHandle>();

  // While the selected entry is on screen the list keeps it there. Once a scroll, search or filter
  // leaves it off screen, the list stays put until a new selection or "Show selected".
  // A new search always starts at the top.
  let followSelected = $state(true);
  // Set by user input that can scroll, consumed at scroll end, cleared by our own scrolls and by a selection
  // (the click that made it isn't a scroll), so virtua's programmatic and resize-driven scrolls never stop the following.
  let userScrollIntent = false;
  // Bumped by the same input; an automatic scroll that awaited a lookup backs off if the user acted meanwhile.
  let userInputCount = 0;
  // set by our own scrolls until their scroll ends; we only scroll when the offset will change
  let ownScrollPending = false;
  let nearestSelectId: string | undefined;
  let lastSearchKey: string | undefined;
  function searchKey(): string {
    return search.trim() ? `${search}|${matchDiacritics}` : '';
  }

  let selectedIndex = $state(-1);
  async function refreshSelectedIndex(id: string): Promise<boolean> {
    const loader = entryLoader;
    if (!loader) return false;
    const index = await loader.getOrLoadEntryIndex(id);
    if (id !== selectedEntryId || loader !== entryLoader) return false;
    selectedIndex = index;
    return true;
  }
  watch(() => [selectedEntryId, entryLoader, entryLoader?.generation, entryLoader?.loading] as const, ([id, loader, generation, loading], prev) => {
    if (!id || !loader || loading || generation === undefined || generation < 0) {
      selectedIndex = -1;
      return;
    }
    const quietReset = prev && id === prev[0] && loader === prev[1] && !prev[3];
    if (quietReset) {
      // Another entry changing barely moves this one, so keep the old index (and "Show selected" steady)
      // rather than spend a full-set getEntryIndex query on every change event. The event handlers
      // refresh it when the selected entry itself may have moved.
      selectedIndex = loader.getCachedEntryIndex(id) ?? selectedIndex;
      return;
    }
    selectedIndex = -1;
    void loader.getOrLoadEntryIndex(id).then(index => {
      if (id === selectedEntryId && loader === entryLoader && generation === loader.generation) selectedIndex = index;
    });
  });

  watch(() => selectedEntryId, () => {
    followSelected = true;
    userScrollIntent = false;
    const align: ScrollToIndexAlign = selectedEntryId && selectedEntryId === nearestSelectId ? 'nearest' : 'center';
    nearestSelectId = undefined;
    if (!selectedEntryId || !vList || entryLoader?.loading !== false) return;
    void tryToScrollToEntry(selectedEntryId, align);
  });

  watch(() => [vList, entryLoader?.loading], () => {
    if (!vList || entryLoader?.loading !== false) return;
    const key = searchKey();
    const searchChanged = lastSearchKey !== undefined && key !== lastSearchKey;
    lastSearchKey = key;
    void scrollAfterLoad(!!key && searchChanged);
  });

  async function scrollAfterLoad(toTop: boolean) {
    const id = selectedEntryId;
    if (!toTop && followSelected && id && await tryToScrollToEntry(id)) return;
    if (id !== selectedEntryId) return;
    scrollToTop();
    if (!id || !entryLoader) return;
    const inputCount = userInputCount;
    const index = await entryLoader.getOrLoadEntryIndex(id);
    // if the user scrolled meanwhile, onScrollEnd decides
    if (id !== selectedEntryId || !vList || inputCount !== userInputCount) return;
    followSelected = index >= 0 && vList.getItemOffset(index) < vList.getViewportSize();
  }

  function scrollToTop() {
    if (!vList) return;
    userScrollIntent = false;
    // virtua applies scrollTo late enough to undo a scroll the user starts right after a load, so skip it when it's a no-op.
    if (vList.getScrollOffset() !== 0) {
      ownScrollPending = true;
      vList.scrollTo(0);
    }
  }

  function rowPosition(index: number): 'above' | 'below' | 'visible' | undefined {
    if (!vList || index < 0) return undefined;
    const visibleStart = vList.getScrollOffset();
    const visibleEnd = visibleStart + vList.getViewportSize();
    const itemStart = vList.getItemOffset(index);
    const itemEnd = itemStart + vList.getItemSize(index);
    if (itemEnd <= visibleStart) return 'above';
    if (itemStart >= visibleEnd) return 'below';
    return 'visible';
  }

  async function tryToScrollToEntry(entryId: string, align: ScrollToIndexAlign = 'center'): Promise<boolean> {
    if (!entryLoader || !vList) return false;

    const inputCount = userInputCount;
    const index = await entryLoader.getOrLoadEntryIndex(entryId);
    if (entryId !== selectedEntryId) return false;
    // the user took over during the lookup; true so callers don't fall back to scrolling to the top
    if (inputCount !== userInputCount) return true;
    if (index < 0) return false;
    if (!vList) return false; // may have unmounted during the await

    const visibleStart = vList.getScrollOffset();
    const visibleEnd = visibleStart + vList.getViewportSize();
    const itemStart = vList.getItemOffset(index);
    const itemEnd = itemStart + vList.getItemSize(index);

    if (itemStart < visibleStart || itemEnd > visibleEnd) {
      userScrollIntent = false;
      ownScrollPending = true;
      //using smooth scroll caused lag, maybe only do it if scrolling a short distance?
      vList.scrollToIndex(index, {align});
    }
    return true;
  }

  export async function showSelected(): Promise<boolean> {
    followSelected = true;
    if (!selectedEntryId) return false;
    return tryToScrollToEntry(selectedEntryId);
  }

  // virtua's measurements aren't reactive, so scroll and resize bump this to re-read them
  let listLayoutVersion = $state(0);
  let tableElem = $state<HTMLElement>();
  $effect(() => {
    const elem = tableElem;
    if (!elem) return;
    function onUserScrollInput() {
      userScrollIntent = true;
      userInputCount++;
    }
    const events = ['wheel', 'touchstart', 'pointerdown', 'keydown'] as const;
    for (const event of events) elem.addEventListener(event, onUserScrollInput, {passive: true});
    return () => {
      for (const event of events) elem.removeEventListener(event, onUserScrollInput);
    };
  });

  // A shrinking pane or rows rewrapping after a width change must not hide an entry we're following.
  // Rows also get measured mid-scroll, so leave scrolls (the user's or ours) alone.
  function onListResize() {
    listLayoutVersion++;
    if (userScrollIntent || ownScrollPending) return;
    if (!followSelected || !selectedEntryId || entryLoader?.loading !== false) return;
    const position = rowPosition(selectedIndex);
    if (position === 'above' || position === 'below') void tryToScrollToEntry(selectedEntryId, 'nearest');
  }

  function onScrollEnd() {
    ownScrollPending = false;
    if (!userScrollIntent) return;
    userScrollIntent = false;
    const position = rowPosition(selectedIndex);
    if (position) followSelected = position === 'visible';
  }

  const selectedPosition = $derived.by(() => {
    void listLayoutVersion;
    void displayedEntryCount;
    return rowPosition(selectedIndex);
  });
  const showSelectedButton = $derived(!followSelected && !loading.current && (selectedPosition === 'above' || selectedPosition === 'below'));

  async function onShowSelectedClick() {
    if (!await showSelected()) return;
    // The button unmounts, so hand focus to the row rather than letting it drop to <body>.
    // The row may first render as a skeleton until its batch loads, so wait for it.
    const deadline = performance.now() + 2000;
    function focusSelectedRow() {
      // the user has put focus somewhere else meanwhile
      if (document.activeElement && document.activeElement !== document.body) return;
      const row = tableElem?.querySelector<HTMLElement>('[role="row"][aria-selected="true"]');
      if (row) row.focus({preventScroll: true});
      else if (performance.now() < deadline) requestAnimationFrame(focusSelectedRow);
    }
    requestAnimationFrame(focusSelectedRow);
  }

  export async function selectNextEntry(): Promise<IEntry | undefined> {
    if (!entryLoader) return undefined;
    const indexOfSelected = selectedEntryId
      ? await entryLoader.getOrLoadEntryIndex(selectedEntryId)
      : -1;
    const nextIndex = indexOfSelected < 0 ? 0 : indexOfSelected + 1;

    // Check count bounds
    if (entryLoader.totalCount === undefined || nextIndex >= entryLoader.totalCount) {
      return undefined;
    }

    const nextEntry = await entryLoader.getOrLoadEntryByIndex(nextIndex);
    // stepping through entries shouldn't jump the list by half a screen each time
    nearestSelectId = nextEntry?.id;
    onSelectEntry(nextEntry);
    return nextEntry;
  }

</script>

{#snippet newEntryFromSearchRow(className: string = '')}
  <ListItem
    class={cn('bg-transparent shadow-none hover:shadow-none border-2 border-dashed border-muted-foreground/40', className)}
    onclick={() => handleNewEntry(search)}>
    {#snippet icon()}
      <Icon icon="i-mdi-plus-thick" class="size-6 text-primary/60" />
    {/snippet}
    <span class="font-medium text-2xl">{search}</span>
    <span class="text-sm text-muted-foreground">{$t`Add to dictionary`}</span>
  </ListItem>
{/snippet}

<FabContainer>
  <DevContent>
    <Button
      icon={loading.current ? 'i-mdi-loading' : 'i-mdi-refresh'}
      variant="outline"
      iconProps={{ class: cn(loading.current && 'animate-spin') }}
      size="icon"
      onclick={() => entryLoader?.reset()}
    />
  </DevContent>
  {#if !disableNewEntry}
    <PrimaryNewEntryButton onclick={() => handleNewEntry()} shortForm />
  {/if}
</FabContainer>

{#if showSelectedButton}
  <div class="absolute inset-x-0 bottom-4 md:bottom-6 flex justify-center pointer-events-none z-10">
    <Button variant="secondary"
            size="sm"
            class="pointer-events-auto rounded-full shadow-md"
            icon={selectedPosition === 'above' ? 'i-mdi-arrow-up' : 'i-mdi-arrow-down'}
            onclick={onShowSelectedClick}>
      {$t`Show selected`}
    </Button>
  </div>
{/if}

<div class="flex-1 h-full" role="table" bind:this={tableElem}>
  {#if entryLoader?.error}
    <div class="flex items-center justify-center h-full text-muted-foreground gap-2">
      <Icon icon="i-mdi-alert-circle-outline" />
      <p>{$t`Failed to load entries`}</p>
    </div>
  {:else}
    <div class="h-full">
      {#if entryLoader?.totalCount === 0}
        <div class="flex flex-col items-center justify-center h-full gap-4 px-4">
          <div class="flex flex-col items-center gap-1 text-center">
            <p class="text-muted-foreground">{pt($t`No entries found`, $t`No words found`, viewService.currentView)}</p>
            {#if matchDiacritics && search}
              <p class="text-sm text-muted-foreground">
                {$t`Diacritics must match exactly.`}
                <button type="button" class="underline hover:text-foreground" onclick={() => matchDiacritics = false}>{$t`Ignore diacritics`}</button>
              </p>
            {/if}
          </div>

          {#if canCreateFromSearch}
            {@render newEntryFromSearchRow('max-w-md')}
          {/if}
        </div>
      {/if}

      <VList bind:this={vList}
            data={rows}
            class="h-full p-0.5 md:pr-3 after:h-12 after:block"
            getKey={(row: ListRow) => row.key}
            onscroll={() => listLayoutVersion++}
            onresize={onListResize}
            onscrollend={onScrollEnd}
            bufferSize={450}>
        {#snippet children(row: ListRow)}
          {#if row.create}
            {@render newEntryFromSearchRow()}
          {:else}
            <Delayed
              getCached={() => entryLoader?.getCachedEntryByIndex(row.index)}
              load={() => entryLoader?.getOrLoadEntryByIndex(row.index)}
              delay={250}
            >
              {#snippet children(state)}
                {#if state.loading || !state.current}
                  <EntryRow class="mb-2" skeleton={true}/>
                {:else}
                  {@const entry = state.current}
                  <EntryMenu {entry} contextMenu>
                    <EntryRow {entry}
                              class="mb-2"
                              selected={selectedEntryId === entry.id}
                              onclick={() => onSelectEntry(entry)}
                              sortWs={sort?.writingSystem}
                              {previewDictionary}/>
                  </EntryMenu>
                {/if}
              {/snippet}
            </Delayed>
          {/if}
        {/snippet}
      </VList>
    </div>
  {/if}
</div>
