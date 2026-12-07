<script lang="ts">
  import {SortField, type IEntry, type IPartOfSpeech, type IPublication, type ISemanticDomain} from '$lib/dotnet-types';
  import {Debounced, watch} from 'runed';
  import EntryRow from './EntryRow.svelte';
  import Button from '$lib/components/ui/button/button.svelte';
  import ListItem from '$lib/components/ListItem.svelte';
  import {cn} from '$lib/utils';
  import {plural, t} from 'svelte-i18n-lingui';
  import {foldText} from '$lib/utils/text-match';
  import DevContent from '$lib/layout/DevContent.svelte';
  import PrimaryNewEntryButton from '../PrimaryNewEntryButton.svelte';
  import {useDialogsService} from '$lib/services/dialogs-service';
  import {useProjectEventBus} from '$lib/services/event-bus';
  import EntryMenu from './EntryMenu.svelte';
  import FabContainer from '$lib/components/fab/fab-container.svelte';
  import {VList, type VListHandle} from 'virtua/svelte';
  import type {SortConfig} from './sort/options';
  import {AppNotification} from '$lib/notifications/notifications';
  import {Icon} from '$lib/components/ui/icon';
  import {useProjectContext} from '$project/project-context.svelte';
  import Delayed from '$lib/components/Delayed.svelte';
  import {EntryLoaderService} from '$lib/services/entry-loader-service.svelte';
  import {onDestroy, tick, untrack} from 'svelte';
  import {useViewService} from '$lib/views/view-service.svelte';
  import {useWritingSystemService} from '$project/data';
  import {pt} from '$lib/views/view-text';
  import {useFeatures} from '$lib/services/feature-service';
  import {highlightSearchMatches} from '$lib/utils/search-highlight';
  import {useMorphTypesService} from '$project/data/morph-types.svelte';
  import {stripSearchMorphTokens} from '$project/data/morph-type-markers';
  import {coreMatchFields, otherMatchFields} from './entry-match-line';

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
    filtersActive = false,
    onClearFilters = undefined,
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
    /** the user narrowed the list with a filter; an empty list then offers to clear it */
    filtersActive?: boolean,
    onClearFilters?: () => void,
  } = $props();
  const projectContext = useProjectContext();
  const miniLcmApi = $derived(projectContext.maybeApi);
  const dialogsService = useDialogsService();
  const projectEventBus = useProjectEventBus();
  const viewService = useViewService();
  const writingSystemService = useWritingSystemService();
  const features = useFeatures();
  const morphTypesService = useMorphTypesService();

  // Like the backend, which matches lexeme forms with the morph tokens stripped: "-ing" also finds (and highlights) "ing"
  const highlightQueries = $derived.by(() => {
    const query = search.trim();
    return [query, stripSearchMorphTokens(query, morphTypesService.current)];
  });

  // The closures maybe need to be created OUTSIDE untrack so they maintain reactivity
  const deps = {
    search: () => search,
    sort: () => sort,
    gridifyFilter: () => gridifyFilter,
    matchDiacritics: () => matchDiacritics,
  };

  let entryLoader = $derived(!miniLcmApi ? undefined : untrack(() => new EntryLoaderService(miniLcmApi, deps)));
  const displayedEntryCount = $derived(entryLoader?.totalCount ?? 0);

  // PROTOTYPE (docs/dev/search-more-fields-proposal.md): a second section below the core results with the entries
  // that only match a definition, an example sentence or a translation. It is a second, independent query,
  // so the core results load exactly as before and never move.
  let moreFields = $state(false);
  // same rule as the backend (SearchQuery.SupportsExtraFields): 3 letters, combining marks not counted
  const supportsMoreFields = $derived([...search.trim().normalize('NFC')].filter(c => !/\p{Mn}/u.test(c)).length >= 3);
  // the expansion lasts for the search: editing the query keeps it, clearing the search box ends it
  watch(() => !search.trim(), (cleared) => { if (cleared) moreFields = false; });
  // The second section follows the core results: it asks for a search only once the core query for it has
  // answered. Nothing in the core path waits for it, and its loader drops stale answers like the first one does.
  let settled = $state.raw(untrack(() => ({search, sort, gridifyFilter, matchDiacritics})));
  watch(() => [entryLoader?.loading, entryLoader?.generation] as const, ([loading]) => {
    if (loading !== false) return;
    if (settled.search !== search || settled.sort !== sort || settled.gridifyFilter !== gridifyFilter || settled.matchDiacritics !== matchDiacritics) {
      settled = {search, sort, gridifyFilter, matchDiacritics};
    }
  });
  const moreDeps = {
    search: () => settled.search,
    sort: () => settled.sort,
    gridifyFilter: () => settled.gridifyFilter,
    matchDiacritics: () => settled.matchDiacritics,
    searchFields: () => 7 /* definition + examples, excluding core matches */,
  };
  let moreLoader = $derived(!miniLcmApi || !moreFields || !supportsMoreFields ? undefined
    : untrack(() => new EntryLoaderService(miniLcmApi, moreDeps)));
  watch(() => moreLoader, (_current, previous) => previous?.destroy());
  onDestroy(() => moreLoader?.destroy());
  const moreCount = $derived(moreLoader?.totalCount);

  // The section's heading is the same element closed and open, so focus stays on it.
  let revealMoreFields = false;
  let listElement = $state<HTMLElement>();
  function toggleMoreFields() {
    moreFields = !moreFields;
    revealMoreFields = moreFields;
    if (moreFields) return;
    // Closed, maybe from the pinned copy deep in the section: come back to the toggle and keep focus on it.
    void tick().then(() => {
      const index = rows.findIndex(r => r.kind === 'more-toggle');
      if (index < 0 || !vList) return;
      // toward the top, not the bottom edge: there the floating New button would cover its end
      if (vList.getItemOffset(index) < vList.getScrollOffset()) vList.scrollToIndex(index, {align: 'start'});
      // The list mounts the toggle a frame or two after the scroll, and may mount it again as it settles,
      // so for a short while put focus back on it whenever nothing else has taken it.
      let frames = 0;
      const focusToggle = () => {
        const active = document.activeElement;
        if (!active || active === document.body) {
          listElement?.querySelector<HTMLElement>('[data-more-toggle="list"]')?.focus({preventScroll: true});
        }
        if (++frames < 20) requestAnimationFrame(focusToggle);
      };
      requestAnimationFrame(focusToggle);
    });
  }
  // While the open section's own toggle is scrolled out of view, a copy of it is pinned to the top of the list:
  // it says which section these rows belong to and stays the way to close it. (The rows are virtualized, so the
  // original is usually unmounted by then; CSS sticky is not available inside the virtual list.)
  let scrollOffset = $state(0);
  const TOGGLE_LEAD = 17; // the separator and its spacing above the button, in px
  const pinMoreToggle = $derived.by(() => {
    if (!moreFields || !vList) return false;
    const index = rows.findIndex(r => r.kind === 'more-toggle');
    return index >= 0 && scrollOffset > vList.getItemOffset(index) + TOGGLE_LEAD;
  });
  // Once the opened section has rows, bring it into view if its heading sits low in the list
  // (on a phone it is at the bottom edge). Not before: until then there is nothing to scroll to.
  watch(() => moreCount, (count) => {
    if (!revealMoreFields || count === undefined) return;
    revealMoreFields = false;
    void tick().then(() => {
      const index = rows.findIndex(r => r.kind === 'more-toggle');
      if (index <= 0 || !vList) return;
      const fromTop = vList.getItemOffset(index) - vList.getScrollOffset();
      if (fromTop <= vList.getViewportSize() * 0.4) return;
      const smooth = !window.matchMedia('(prefers-reduced-motion: reduce)').matches;
      vList.scrollToIndex(index, {align: 'start', smooth});
    });
  });

  // PROTOTYPE: what each section's rows need to find their match line
  const coreSearchMatch = $derived({query: highlightQueries[0], lexemeQuery: highlightQueries[1], fields: coreMatchFields, matchDiacritics});
  const moreSearchMatch = $derived({query: highlightQueries[0], lexemeQuery: highlightQueries[0], fields: otherMatchFields, matchDiacritics});

  // PROTOTYPE: a capped count of the second section, fetched in the background once the core results are in.
  // Only where the backend answers it from an index (not fwdata, where it is a scan of every example).
  const MORE_COUNT_CAP = 100;
  const autoCountMore = $derived(projectContext.projectType !== 'fwdata');
  let moreAvailable = $state<number | undefined>();
  watch(() => [entryLoader?.generation, entryLoader?.totalCount, supportsMoreFields, moreFields, autoCountMore] as const, () => {
    moreAvailable = undefined;
    if (!miniLcmApi || !autoCountMore || moreFields || !supportsMoreFields || entryLoader?.totalCount === undefined) return;
    const forSearch = search;
    const filter = gridifyFilter;
    void miniLcmApi.countEntries(forSearch, {
      filter: filter ? {gridifyFilter: filter} : undefined, matchDiacritics, searchFields: 7, countLimit: MORE_COUNT_CAP + 1,
    }).then(count => {
      // a stale answer (the search moved on) is dropped
      if (forSearch === search && filter === gridifyFilter) moreAvailable = count;
    });
  });
  // offer the action when there is something to find, or when we don't count in the background (then we can't know)
  const offerMoreFields = $derived(autoCountMore ? !!moreAvailable : true);
  // The toggle's two lines, the same closed and open: what there is, then where. Each is a whole string of its own,
  // so neither is half a sentence for a translator. Open, the section's own (uncapped) count replaces the capped one.
  const moreLabel = $derived.by((): {title: string, where?: string} => {
    const where = $t`In definitions and examples`;
    const count = (moreFields ? moreCount : undefined) ?? moreAvailable;
    if (count === undefined) return {title: moreFields ? $t`Searching definitions and examples...` : $t`Search definitions and examples`};
    if (moreFields && count === 0) return {title: $t`No more results`, where};
    if (!moreFields && count > MORE_COUNT_CAP) return {title: $t`Over ${MORE_COUNT_CAP} more results`, where};
    return {title: $plural(count, {one: '# more result', other: '# more results'}), where};
  });

  // "Add to dictionary" is offered only for a word the dictionary does not have. Whether it has it is asked
  // separately from the list: the list may be sorted or filtered so that the word is not among the loaded rows.
  // undefined = not known yet.
  let searchIsHeadword = $state<boolean>();
  watch(() => [settled.search, miniLcmApi, entryLoader?.generation] as const, () => {
    searchIsHeadword = undefined;
    const forSearch = settled.search.trim();
    if (!miniLcmApi || !forSearch || !features.write || disableNewEntry) return;
    const wanted = foldText(forSearch, {matchDiacritics: true});
    void miniLcmApi.searchEntries(forSearch, {
      offset: 0, count: 5, matchDiacritics: true,
      order: {field: SortField.SearchRelevance, writingSystem: 'default', ascending: true},
    }).then(candidates => {
      if (forSearch !== search.trim()) return;
      const vernacular = writingSystemService.vernacularNoAudio.map(ws => ws.wsId);
      searchIsHeadword = candidates.some(entry => vernacular.some(ws =>
        [writingSystemService.headword(entry, ws), entry.lexemeForm?.[ws], entry.citationForm?.[ws]]
          .some(form => !!form && foldText(form, {matchDiacritics: true}) === wanted)));
    });
  });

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
    void moreLoader?.quietReset();
    void entryLoader?.quietReset().then(() => {
      // follow the selected entry if it "jumps"/reorders
      if (selectedEntryId && changedEntryIds.includes(selectedEntryId)) {
        return tryToScrollToEntry(selectedEntryId);
      }
    });
  });

  // Only a comment-filtered list can change on a comment event.
  projectEventBus.onCommentsChanged(() => {
    if (!gridifyFilter?.includes('Comment')) return;
    void entryLoader?.quietReset();
  });

  $effect(() => {
    if (entryLoader?.error) {
      AppNotification.error($t`Failed to load entries`, entryLoader.error.message);
    }
  });

  // Generate a random number of skeleton rows
  const skeletonRowCount = Math.ceil(Math.random() * 3) + 3;

  const canCreateFromSearch = $derived(search?.trim() && !disableNewEntry && features.write);
  // with no results there is nothing to check; with results, wait for the check so the row never flashes
  const showCreateRow = $derived(canCreateFromSearch && (displayedEntryCount === 0 || (searchIsHeadword === false && settled.search === search)));

  type ListRow = {key: string, index: number, create?: boolean, kind?: 'no-core' | 'more-toggle' | 'more-entry' | 'more-end'};
  const showMoreFieldsRows = $derived(!!search.trim() && supportsMoreFields);
  const showMoreToggle = $derived(showMoreFieldsRows && (moreFields || offerMoreFields));
  // Without a search an empty list is one centered line. With one, the list keeps its shape:
  // a status line where the results would be, then the same rows as after any results.
  const emptySearch = $derived(entryLoader?.totalCount === 0 && !!search.trim());
  const rows: ListRow[] = $derived.by(() => {
    if (entryLoader?.totalCount === undefined) {
      return Array.from({length: skeletonRowCount}, (_, i) => ({key: `skeleton-${i}`, index: i}));
    }
    const generation = entryLoader.generation;
    const entryRows: ListRow[] = Array.from({length: displayedEntryCount}, (_, i) => ({key: `${generation}-${i}`, index: i}));
    if (emptySearch) entryRows.push({key: 'no-core', index: -1, kind: 'no-core'});
    if (showCreateRow) entryRows.push({key: 'create', index: displayedEntryCount, create: true});
    if (showMoreToggle) entryRows.push({key: 'more-toggle', index: -1, kind: 'more-toggle'});
    if (showMoreToggle && moreFields) {
      const moreGeneration = moreLoader?.generation;
      for (let i = 0; i < (moreCount ?? 0); i++) {
        entryRows.push({key: `more-${moreGeneration}-${i}`, index: i, kind: 'more-entry'});
      }
      if (moreCount) entryRows.push({key: 'more-end', index: -1, kind: 'more-end'});
    }
    return entryRows;
  });

  // Read out by screen readers when a search settles; the rows themselves are virtualized and silent.
  const announcement = $derived.by(() => {
    if (!settled.search.trim() || settled.search !== search || entryLoader?.totalCount === undefined) return '';
    const found = $plural(displayedEntryCount, {one: '# result', other: '# results'});
    return showMoreToggle && !moreFields && moreAvailable ? `${found}. ${moreLabel.title}. ${moreLabel.where ?? ''}` : found;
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
  watch(() => [vList, selectedEntryId, entryLoader?.loading], () => {
    if (!vList || entryLoader?.loading !== false) return;
    void scrollToSelectedOrTop();
  });

  async function scrollToSelectedOrTop() {
    const currentId = selectedEntryId;
    if (!vList) return;
    const scrolled = currentId && await tryToScrollToEntry(currentId);
    if (!scrolled && selectedEntryId === currentId) vList.scrollTo(0);
  }

  export async function tryToScrollToEntry(entryId: string): Promise<boolean> {
    if (!entryLoader || !vList) return false;

    let index = await entryLoader.getOrLoadEntryIndex(entryId);
    if (index < 0 && moreLoader) {
      // PROTOTYPE: an entry of the second section sits after the core rows and the rows between the sections
      const moreIndex = await moreLoader.getOrLoadEntryIndex(entryId);
      if (moreIndex >= 0) index = rows.findIndex(r => r.kind === 'more-entry') + moreIndex;
    }
    if (entryId !== selectedEntryId) return false;
    if (index < 0) return false;
    if (!vList) return false; // may have unmounted during the await

    const visibleStart = vList.getScrollOffset();
    const visibleSize = vList.getViewportSize();
    const visibleEnd = visibleStart + visibleSize;
    const itemStart = vList.getItemOffset(index);
    const itemSize = vList.getItemSize(index);
    const itemEnd = itemStart + itemSize;

    if (itemStart < visibleStart || itemEnd > visibleEnd) {
      //using smooth scroll caused lag, maybe only do it if scrolling a short distance?
      vList.scrollToIndex(index, { align: 'center' });
    }
    return true;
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
    onSelectEntry(nextEntry);
    return nextEntry;
  }

</script>

{#snippet moreFieldsButton(pinned: boolean)}
  <!-- Closed, an outlined button: the outline says "press me", so the text stays calm. Open, the outline,
       fill and shadow fade out and the same element, with nothing moved, is the heading of the rows under it. -->
  <button type="button" aria-expanded={moreFields} onclick={toggleMoreFields} data-more-toggle={pinned ? 'pinned' : 'list'}
    class={cn('group w-full min-h-14 ps-5 pe-3 py-2 flex items-center gap-4 rounded-md border text-start',
      'transition-[color,background-color,border-color,box-shadow] duration-200',
      'outline-hidden focus-visible:ring-[3px] focus-visible:ring-ring/50',
      moreFields
        ? 'border-transparent hover:bg-accent active:bg-accent/70'
        : 'border-input bg-background shadow-xs hover:bg-accent active:bg-accent/70 dark:bg-input/30 dark:hover:bg-input/50')}>
    <span class="w-6 shrink-0 flex justify-center text-muted-foreground" aria-hidden="true"><Icon icon="i-mdi-text-search" class="size-5" /></span>
    <span class="min-w-0 grow flex flex-col">
      <span class="text-sm font-medium">{moreLabel.title}</span>
      {#if moreLabel.where}<span class="text-xs text-muted-foreground">{moreLabel.where}</span>{/if}
    </span>
    <Icon icon="i-mdi-chevron-down" class={cn('size-5 shrink-0 text-muted-foreground group-hover:text-foreground transition-transform duration-200', moreFields && 'rotate-180')} />
  </button>
{/snippet}

{#snippet moreFieldsToggle()}
  <!-- One control for the whole second section: it offers it, heads it and closes it.
       The same element closed and open: opening fades its outline away and turns its chevron.
       Two lines by design (like the "Add to dictionary" row above it), so it never wraps by accident. -->
  <h3 class="mt-1 mb-1 border-t pt-3">
    {@render moreFieldsButton(false)}
  </h3>
{/snippet}

{#snippet newEntryFromSearchRow()}
  <!-- The result that isn't there yet: shaped like a row (headword, then a line under it), dashed and a size smaller. -->
  <ListItem
    class="mb-2 py-2.5 bg-transparent shadow-none hover:shadow-none border-[1.5px] border-dashed border-muted-foreground/45 border-l-[1.5px] border-l-muted-foreground/45 ps-5"
    onclick={() => handleNewEntry(search)}>
    {#snippet icon()}
      <Icon icon="i-mdi-plus" class="size-6 text-primary/80" />
    {/snippet}
    <span class="min-w-0 font-medium text-xl wrap-break-word">{search.trim()}</span>
    <span class="text-sm text-muted-foreground">{$t`Add to dictionary`}</span>
  </ListItem>
{/snippet}

{#snippet emptyStatus(className: string)}
  <div class={cn('text-muted-foreground', className)}>
    <p>{pt($t`No entries found`, $t`No words found`, viewService.currentView)}</p>
    <!-- Only what the user can undo: each line names a setting that is narrowing the list and the way out of it -->
    {#if matchDiacritics && search}
      <p class="mt-1 text-sm">
        {$t`Diacritics must match exactly.`}
        <button type="button" class="underline hover:text-foreground" onclick={() => matchDiacritics = false}>{$t`Ignore diacritics`}</button>
      </p>
    {/if}
    {#if filtersActive && onClearFilters}
      <p class="mt-1 text-sm">
        {$t`Filters are on.`}
        <button type="button" class="underline hover:text-foreground" onclick={onClearFilters}>{$t`Clear filters`}</button>
      </p>
    {/if}
  </div>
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

<p class="sr-only" role="status">{announcement}</p>
<div class="flex-1 h-full" role="table">
  {#if entryLoader?.error}
    <div class="flex items-center justify-center h-full text-muted-foreground gap-2">
      <Icon icon="i-mdi-alert-circle-outline" />
      <p>{$t`Failed to load entries`}</p>
    </div>
  {:else}
    <div class="h-full relative" bind:this={listElement}>
      {#if pinMoreToggle}
        <!-- solid behind the button, so rows scroll under it, not through it -->
        <div class="absolute top-0 inset-x-0.5 md:end-3 z-10 bg-background border-b shadow-sm">
          {@render moreFieldsButton(true)}
        </div>
      {/if}
      {#if entryLoader?.totalCount === 0 && !emptySearch}
        <div class="flex items-center justify-center h-full px-4">
          {@render emptyStatus('text-center')}
        </div>
      {/if}

      <VList bind:this={vList}
            data={rows}
            class="h-full p-0.5 md:pr-3 after:h-24 after:block"
            getKey={(row: ListRow) => row.key}
            onscroll={(offset: number) => scrollOffset = offset}
            bufferSize={450}>
        {#snippet children(row: ListRow)}
          {#if row.create}
            {@render newEntryFromSearchRow()}
          {:else if row.kind === 'no-core'}
            {@render emptyStatus('ps-5 pe-4 pt-3 pb-2')}
          {:else if row.kind === 'more-toggle'}
            {@render moreFieldsToggle()}
          {:else if row.kind === 'more-end'}
            <!-- room after the section's last row, so the list's end padding is not the only sign it is over -->
            <div class="h-3"></div>
          {:else if row.kind === 'more-entry'}
            <div class="pb-2">
            <Delayed
              getCached={() => moreLoader?.getCachedEntryByIndex(row.index)}
              load={() => moreLoader?.getOrLoadEntryByIndex(row.index)}
              delay={250}
            >
              {#snippet children(state)}
                {#if state.loading || !state.current}
                  <EntryRow class="" skeleton={true}/>
                {:else}
                  {@const entry = state.current}
                  <EntryMenu {entry} contextMenu>
                    <EntryRow {entry}
                              class=""
                              selected={selectedEntryId === entry.id}
                              onclick={() => onSelectEntry(entry)}
                              sortWs={sort?.writingSystem}
                              {previewDictionary}
                              searchMatch={moreSearchMatch}
                              {@attach highlightSearchMatches(highlightQueries, {matchDiacritics})}/>
                  </EntryMenu>
                {/if}
              {/snippet}
            </Delayed>
            </div>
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
                              {previewDictionary}
                              searchMatch={search.trim() ? coreSearchMatch : undefined}
                              {@attach highlightSearchMatches(highlightQueries, {matchDiacritics})}/>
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
