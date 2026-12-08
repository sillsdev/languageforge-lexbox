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
  import type {SearchMoreFieldsMode} from './SearchFilter.svelte';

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
    moreFieldsMode = $bindable('off'),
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
    /** whether a search also lists the entries that match in a definition or an example; the filters popup shows and sets it too */
    moreFieldsMode?: SearchMoreFieldsMode;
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
  const moreFields = $derived(moreFieldsMode !== 'off');
  // same rule as the backend (SearchQuery.SupportsExtraFields): 3 letters, combining marks not counted
  const supportsMoreFields = $derived([...search.trim().normalize('NFC')].filter(c => !/\p{Mn}/u.test(c)).length >= 3);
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

  // Showing the section is one-way: the button is replaced, in place, by the section's label. To turn it off
  // again the user clears the search or unticks the box in the filters popup.
  let revealMoreFields = false;
  let listElement = $state<HTMLElement>();
  function showMoreFields() {
    moreFieldsMode = 'auto';
    revealMoreFields = true;
    // The pressed button is gone; focus goes to the label that took its place, not to the page.
    // It shows no focus ring: it is where reading continues from, not something to press.
    // The label is the element the button sat in, so it is already there.
    void tick().then(() => listElement?.querySelector<HTMLElement>('[data-more-label]')?.focus({preventScroll: true}));
  }
  // Once the section has rows, bring it into view if its label sits low in the list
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
  // a newer count is on its way; until it answers the button keeps the last one, so it does not blink out and in
  let moreCounting = $state(false);
  watch(() => [entryLoader?.generation, entryLoader?.totalCount, supportsMoreFields, moreFields, autoCountMore] as const, () => {
    moreCounting = false;
    if (moreFields) return; // the section counts for itself; the last answer stays for its label to start from
    if (!miniLcmApi || !autoCountMore || !supportsMoreFields) { moreAvailable = undefined; return; }
    if (entryLoader?.totalCount === undefined) return;
    moreCounting = true;
    const forSearch = search;
    const filter = gridifyFilter;
    void miniLcmApi.countEntries(forSearch, {
      filter: filter ? {gridifyFilter: filter} : undefined, matchDiacritics, searchFields: 7, countLimit: MORE_COUNT_CAP + 1,
    }).then(count => {
      // a stale answer (the search moved on) is dropped
      if (forSearch !== search || filter !== gridifyFilter) return;
      moreAvailable = count;
      moreCounting = false;
    });
  });
  // offer the action when there is something to find, or when we don't count in the background (then we can't know)
  const offerMoreFields = $derived(autoCountMore ? !!moreAvailable : true);
  // The section's results are being fetched, or what it shows belongs to an earlier search: the core results
  // for the current one are not in yet (the section waits for them), or its own query has not answered.
  const morePending = $derived(moreFields && supportsMoreFields && (moreLoader?.loading !== false
    || settled.search !== search || settled.sort !== sort || settled.gridifyFilter !== gridifyFilter || settled.matchDiacritics !== matchDiacritics));
  // The number in the row's first line. While the next one loads the last one stays, so the line never
  // empties or says "none" before the answer is in. `capped`: it came from the background count, which stops at the cap.
  let shownMore = $state<{count: number, capped: boolean}>();
  watch(() => [moreFields, morePending, moreCount, moreAvailable, supportsMoreFields] as const, () => {
    if (!supportsMoreFields) shownMore = undefined;
    else if (!moreFields) shownMore = moreAvailable === undefined ? undefined : {count: moreAvailable, capped: true};
    else if (!morePending && moreCount !== undefined) shownMore = {count: moreCount, capped: false};
  });
  // The row's two lines, the same before and after it is pressed: what there is, then where.
  // Each is a whole string of its own, so neither is half a sentence for a translator.
  const moreWhere = $derived($t`In definitions and examples`);
  const moreTitle = $derived.by(() => {
    if (!shownMore) return moreFields ? $t`Searching...` : $t`Search definitions and examples`;
    if (shownMore.count === 0) return $t`No more results`;
    if (shownMore.capped && shownMore.count > MORE_COUNT_CAP) return $t`Over ${MORE_COUNT_CAP} more results`;
    return $plural(shownMore.count, {one: '# more result', other: '# more results'});
  });
  const moreBusy = $derived(moreFields ? morePending : moreCounting);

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

  type ListRow = {key: string, index: number, create?: boolean, kind?: 'no-core' | 'more-toggle' | 'more-entry' | 'more-skeleton' | 'more-end'};
  const showMoreFieldsRows = $derived(!!search.trim() && supportsMoreFields);
  // Off: the button, when there is something to find. Auto: the label, also while searching and for no results,
  // since the user just asked. Always on: the label only when it has results, so most searches end as they did.
  // (Always on, a first search has no count yet: the row is there, but only fades in if the answer is slow.)
  const showMoreToggle = $derived(showMoreFieldsRows && (
    moreFieldsMode === 'off' ? offerMoreFields : moreFieldsMode === 'auto' ? true : moreCount !== 0 && settled.search.trim() !== ''));
  const moreFirstLoad = $derived(moreFields && moreCount === undefined);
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
      // nothing to show yet: placeholders, as many as are expected (3 at most), so the label is not left alone
      if (moreCount === undefined) {
        for (let i = 0; i < Math.min(shownMore?.count ?? 2, 3); i++) entryRows.push({key: `more-skeleton-${i}`, index: i, kind: 'more-skeleton'});
      }
      if (moreCount) entryRows.push({key: 'more-end', index: -1, kind: 'more-end'});
    }
    return entryRows;
  });

  // Read out by screen readers when a search settles; the rows themselves are virtualized and silent.
  const announcement = $derived.by(() => {
    if (!settled.search.trim() || settled.search !== search || entryLoader?.totalCount === undefined) return '';
    const found = $plural(displayedEntryCount, {one: '# result', other: '# results'});
    if (showMoreToggle && !moreBusy && shownMore) return `${found}. ${moreTitle}. ${moreWhere}`;
    return found;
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

{#snippet moreFieldsContent()}
  <!-- Busy for longer than a blink, the icon gives way to a spinner. Both stay in place, so nothing moves. -->
  <span class="relative w-6 h-5 shrink-0 flex justify-center text-muted-foreground" aria-hidden="true">
    <Icon icon="i-mdi-text-search" class={cn('size-5', moreBusy && 'late-out')} />
    {#if moreBusy}<Icon icon="i-mdi-loading" class="size-5 absolute animate-spin late-in" />{/if}
  </span>
  <span class="min-w-0 grow flex flex-col">
    <span class="text-sm font-medium">{moreTitle}</span>
    {#if moreFields || shownMore}<span class="text-xs text-muted-foreground">{moreWhere}</span>{/if}
  </span>
{/snippet}

{#snippet moreFieldsToggle()}
  <!-- Under the separator, one row with one layout: icon, then two lines. Offered, it is a button in an outline.
       Pressed (or with the filters popup's box ticked), the outline and the chevron go and the rest stays where
       it is, as the label of the rows under it. The label does nothing, so it has no hover. -->
  <div class={cn('mt-1 mb-1 border-t pt-3', moreFieldsMode === 'on' && moreFirstLoad && 'late-in')}>
    <h3 data-more-label tabindex="-1"
      class={cn('rounded-md border outline-hidden transition-[background-color,border-color,box-shadow] duration-200',
        moreFields ? 'border-transparent' : 'border-input bg-background shadow-xs dark:bg-input/30')}>
      {#if moreFields}
        <div class="min-h-[54px] ps-5 pe-3 py-2 flex items-center gap-4">
          {@render moreFieldsContent()}
        </div>
      {:else}
        <button type="button" onclick={showMoreFields}
          class={cn('group w-full min-h-[54px] ps-5 pe-3 py-2 flex items-center gap-4 rounded-[5px] text-start font-[inherit] transition-colors',
            'outline-hidden focus-visible:ring-[3px] focus-visible:ring-ring/50',
            'hover:bg-accent active:bg-accent/70 dark:hover:bg-input/50')}>
          {@render moreFieldsContent()}
          <Icon icon="i-mdi-chevron-down" class="size-5 shrink-0 text-muted-foreground group-hover:text-foreground" />
        </button>
      {/if}
    </h3>
  </div>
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
      {#if entryLoader?.totalCount === 0 && !emptySearch}
        <div class="flex items-center justify-center h-full px-4">
          {@render emptyStatus('text-center')}
        </div>
      {/if}

      <VList bind:this={vList}
            data={rows}
            class="h-full p-0.5 md:pr-3 after:h-24 after:block"
            getKey={(row: ListRow) => row.key}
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
          {:else if row.kind === 'more-skeleton'}
            <div class="pb-2 late-in"><EntryRow class="" skeleton={true}/></div>
          {:else if row.kind === 'more-entry'}
            <!-- rows of an earlier search stay until the new ones are in, dimmed once that takes longer than a blink -->
            <div class={cn('pb-2', morePending && 'late-dim')}>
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

<style>
  /* Loading states that only show when loading is slow (250ms): a fast answer changes nothing on the way. */
  :global(.late-in) { animation: late-in 150ms 250ms both; }
  :global(.late-out) { animation: late-out 150ms 250ms both; }
  :global(.late-dim) { animation: late-dim 150ms 250ms both; }
  @keyframes -global-late-in { from { opacity: 0; } }
  @keyframes -global-late-out { to { opacity: 0; } }
  @keyframes -global-late-dim { to { opacity: 0.45; } }
</style>
