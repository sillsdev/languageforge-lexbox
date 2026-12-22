<script lang="ts">
  import {SortField, type IEntry, type IPartOfSpeech, type IPublication, type ISemanticDomain} from '$lib/dotnet-types';
  import {watch} from 'runed';
  import EntryRow from './EntryRow.svelte';
  import Button from '$lib/components/ui/button/button.svelte';
  import ListItem from '$lib/components/ListItem.svelte';
  import EntriesListEmptyState from './EntriesListEmptyState.svelte';
  import {cn} from '$lib/utils';
  import {plural, t} from 'svelte-i18n-lingui';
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
  import {EntryLoaderService, type EntryResults} from '$lib/services/entry-loader-service.svelte';
  import {onDestroy, untrack} from 'svelte';
  import type {Attachment} from 'svelte/attachments';
  import {useViewService} from '$lib/views/view-service.svelte';
  import {useWritingSystemService} from '$project/data';
  import {useFeatures} from '$lib/services/feature-service';
  import {useDelayedIndicator} from '$lib/utils/delayed-indicator.svelte';
  import {SelectedEntryFollower} from './selected-entry-follower.svelte';
  import ShowSelectedButton from './ShowSelectedButton.svelte';
  import {highlightSearchMatches} from '$lib/utils/search-highlight';
  import {pt} from '$lib/views/view-text';
  import {foldText} from '$lib/utils/text-match';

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
    /** The user narrowed the list with a filter; an empty list then offers to clear it. */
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

  let vList = $state<VListHandle>();
  const BUFFER_PX = 450;

  function renderedRows(): [first: number, last: number] {
    if (!vList) return [0, 0];
    const top = vList.getScrollOffset();
    const bottom = top + vList.getViewportSize();
    return [vList.findItemIndex(Math.max(0, top - BUFFER_PX)), vList.findItemIndex(bottom + BUFFER_PX)];
  }

  const loaderOptions = {
    query: () => ({search, sort, gridifyFilter, matchDiacritics}),
    renderedRows,
    // the sort writing system can default to the view's first vernacular, which isn't known until these load
    ready: () => writingSystemService.loaded,
  };
  let entryLoader = $derived(!miniLcmApi ? undefined : untrack(() => new EntryLoaderService(miniLcmApi, loaderOptions)));
  watch(
    () => entryLoader,
    (_current, previous) => previous?.destroy()
  );
  onDestroy(() => entryLoader?.destroy());

  // Everything shown comes from `results`, so the rows, the create row and the empty state always change together.
  const results = $derived(entryLoader?.results);
  const shownSearch = $derived(results?.query.search ?? '');
  const shownMatchDiacritics = $derived(results?.query.matchDiacritics ?? matchDiacritics);
  const shownSortWs = $derived(results ? results.query.sort?.writingSystem : sort?.writingSystem);
  const canCreateFromSearch = $derived(shownSearch.trim() && !disableNewEntry && features.write);

  // "Add to dictionary" is offered only for a word the dictionary doesn't have yet, so the row never sits
  // under the very word it offers to add. Same spelling counts: case is ignored, diacritics are not.
  function isHeadwordOf(entry: IEntry, foldedText: string): boolean {
    return writingSystemService.vernacularNoAudio.some(({wsId}) =>
      [writingSystemService.headword(entry, wsId), entry.lexemeForm?.[wsId], entry.citationForm?.[wsId]]
        .some(form => !!form && foldText(form, {matchDiacritics: true}) === foldedText));
  }
  // The answer belongs to the results it was worked out for; until it is in, no row is offered.
  let headwordCheck = $state.raw<{results: EntryResults, exists: boolean}>();
  watch(() => [results, canCreateFromSearch, miniLcmApi] as const, () => {
    const checked = results;
    if (!checked || !canCreateFromSearch || !miniLcmApi) return;
    const text = checked.query.search.trim();
    const foldedText = foldText(text, {matchDiacritics: true});
    const loaded = [...checked.entries.values()];
    // Among the loaded rows the answer is free. A miss there is only final when they are all the dictionary has for the text.
    if (loaded.some(entry => isHeadwordOf(entry, foldedText))) {
      headwordCheck = {results: checked, exists: true};
    } else if (!checked.query.gridifyFilter && loaded.length === checked.count) {
      headwordCheck = {results: checked, exists: false};
    } else {
      // A filter may hide the word, or it may sit in a row that isn't loaded: ask for it, unfiltered.
      void miniLcmApi.searchEntries(text, {
        offset: 0, count: 5, matchDiacritics: true,
        order: {field: SortField.SearchRelevance, writingSystem: 'default', ascending: true},
      }).then(candidates => {
        headwordCheck = {results: checked, exists: candidates.some(entry => isHeadwordOf(entry, foldedText))};
      });
    }
  });
  const searchIsNewWord = $derived(headwordCheck?.results === results && !headwordCheck?.exists);
  const showCreateRow = $derived(!!canCreateFromSearch && !!results && searchIsNewWord);

  // Without a search an empty list is one centered line. With one, the list keeps its shape: a status line
  // where the results would be, then the same rows as after any results.
  const emptySearch = $derived(results?.count === 0 && !!shownSearch.trim());
  type ExtraRow = 'empty' | 'create';
  const extraRows = $derived<ExtraRow[]>([...(emptySearch ? ['empty' as const] : []), ...(showCreateRow ? ['create' as const] : [])]);

  // Before the first load there is no count, so a few rows stand in as skeletons.
  const skeletonRowCount = Math.ceil(Math.random() * 3) + 3;
  const rowCount = $derived(results ? results.count + extraRows.length : skeletonRowCount);
  // A new array per results, so virtua asks for the row keys again.
  const rowIndexes = $derived.by(() => {
    void results;
    return Array.from({length: rowCount}, (_, index) => index);
  });
  function extraRowAt(index: number): ExtraRow | undefined {
    return results ? extraRows[index - results.count] : undefined;
  }
  // Keyed by entry, so a row's open menu or dialog can't end up acting on another entry after a refresh.
  // A batch loaded after the data changed can repeat an entry at a second row; only one of them may use its id.
  function rowKey(index: number): string {
    const extraRow = extraRowAt(index);
    if (extraRow) return `extra-${extraRow}`;
    const id = results?.entries.get(index)?.id;
    return id && results?.indexById.get(id) === index ? id : `row-${index}`;
  }

  // Read out when a search lands; the rows themselves are virtualized and silent. An empty list announces itself.
  const resultsAnnouncement = $derived(shownSearch.trim() && results?.count
    ? $plural(results.count, {one: '# result', other: '# results'}) : '');

  // A row without its entry loads it only after staying mounted a moment, so flinging past rows fetches nothing.
  function loadIfRowStays(index: number): Attachment {
    return () => {
      // Reading `results` re-arms the timer when they are replaced: a load started for the old ones is lost.
      if (!results) return;
      const timer = setTimeout(() => void entryLoader?.loadRow(index), 250);
      return () => clearTimeout(timer);
    };
  }

  $effect(() => {
    entryCount = results?.count ?? null;
  });

  let retrying = $state(false);
  async function retry() {
    const previousError = entryLoader?.error;
    retrying = true;
    await entryLoader?.retry();
    retrying = false;
    // the watch below toasts only the first failure of a streak, but a click deserves an answer
    const error = entryLoader?.error;
    if (error && previousError && error !== previousError) AppNotification.error($t`Failed to load entries`, error.message);
  }

  // Once per failure streak: a retry that fails again keeps the notice up but doesn't toast again.
  watch(() => entryLoader?.error, (error, previous) => {
    if (error && !previous) AppNotification.error($t`Failed to load entries`, error.message);
  });
  // With results on screen, a failure keeps them up under a notice. Only a failed first load has nothing to show.
  const failedQuery = $derived(!!entryLoader?.error && !!results && entryLoader.loading);
  const failedRefresh = $derived(!!entryLoader?.error && !!results && !entryLoader.loading);

  // While a new query runs, the previous results stay on screen. A slow query gets a progress bar and dims them.
  const replacingResults = $derived(!!entryLoader?.querying && !!results);
  const progressBar = useDelayedIndicator(() => replacingResults, {showDelay: 400, minVisible: 200});
  // The bar may outlast the query by its minimum time; the dimming ends as soon as results land.
  const dimResults = $derived(progressBar.visible && replacingResults);

  let tableElem = $state<HTMLElement>();
  const follower = new SelectedEntryFollower({
    list: () => vList,
    loader: () => entryLoader,
    selectedEntryId: () => selectedEntryId,
    searchKey: () => search.trim() ? `${search}|${matchDiacritics}` : '',
  });

  $effect(() => {
    if (tableElem) return follower.listenForUserScrollInput(tableElem);
  });

  const showSelectedDirection = $derived(entryLoader?.loading && !entryLoader.error ? undefined : follower.showSelectedDirection);

  export function showSelected(): Promise<boolean> {
    return follower.showSelected();
  }

  // A change can move an entry in the sort order or in/out of the current filter,
  // so we re-query the rows on screen once rather than patch rows per entry.
  projectEventBus.onEntriesChanged(({changedEntryIds, deletedEntryIds}) => {
    if (!entryLoader) return;
    follower.onDataChange(!!selectedEntryId
      && (changedEntryIds.includes(selectedEntryId) || deletedEntryIds.includes(selectedEntryId)));
    entryLoader.refreshSoon();
  });

  // Only a comment-filtered list can change on a comment event.
  projectEventBus.onCommentsChanged(() => {
    if (!entryLoader || !gridifyFilter?.includes('Comment')) return;
    // a comment can move the selected entry into or out of the results
    follower.onDataChange(true);
    entryLoader.refreshSoon();
  });

  function currentFilters() {
    return {publication, partOfSpeech, semanticDomain, sortWs: sort?.writingSystem};
  }
  // The create row belongs to `results`, so it uses the filters they were loaded with: the live ones at the moment they land.
  let shownFilters = $state.raw(currentFilters());
  watch(() => results, () => {
    shownFilters = currentFilters();
  });

  async function handleNewEntry(headword?: string, filters = currentFilters()) {
    const wsId = filters.sortWs ?? writingSystemService.viewVernacularNoAudio(viewService.currentView)[0]?.wsId;
    const entry = await dialogsService.createNewEntry(headword ? {text: headword, wsId} : undefined, {
      publishIn: filters.publication ? [filters.publication] : [],
    }, {
      semanticDomains: filters.semanticDomain ? [filters.semanticDomain] : [],
      partOfSpeech: filters.partOfSpeech,
    });
    if (!entry) return;
    onSelectEntry(entry);
  }

  export async function selectNextEntry(): Promise<IEntry | undefined> {
    const next = await entryLoader?.getNextEntry(selectedEntryId);
    if (next) onSelectEntry(next);
    return next;
  }
</script>

{#snippet newEntryFromSearchRow()}
  <!-- The result that isn't there yet: shaped like a row (headword, then a line under it), dashed and a size smaller. -->
  <ListItem
    class="mb-2 py-2.5 ps-5 bg-transparent shadow-none hover:shadow-none border-[1.5px] border-dashed border-muted-foreground/45 border-l-[1.5px] border-l-muted-foreground/45"
    onclick={() => handleNewEntry(shownSearch, shownFilters)}>
    {#snippet icon()}
      <Icon icon="i-mdi-plus" class="size-6 text-primary/80" />
    {/snippet}
    <span class="min-w-0 font-medium text-xl wrap-break-word">{shownSearch.trim()}</span>
    <span class="text-sm text-muted-foreground">{$t`Add to dictionary`}</span>
  </ListItem>
{/snippet}

{#snippet emptyState(className: string)}
  <EntriesListEmptyState
    class={className}
    showDiacriticsHint={shownMatchDiacritics && !!shownSearch}
    onIgnoreDiacritics={() => matchDiacritics = false}
    showFiltersHint={filtersActive}
    {onClearFilters} />
{/snippet}

<FabContainer>
  <DevContent>
    <Button
      icon={entryLoader?.loading ? 'i-mdi-loading' : 'i-mdi-refresh'}
      variant="outline"
      iconProps={{ class: cn(entryLoader?.loading && 'animate-spin') }}
      size="icon"
      onclick={() => entryLoader?.refreshSoon()}
    />
  </DevContent>
  {#if showSelectedDirection}
    <ShowSelectedButton
      direction={showSelectedDirection}
      onShow={showSelected}
      findSelectedRow={() => tableElem?.querySelector<HTMLElement>('[role="row"][aria-selected="true"]')} />
  {/if}
  {#if !disableNewEntry}
    <PrimaryNewEntryButton onclick={() => handleNewEntry()} shortForm />
  {/if}
</FabContainer>

<p class="sr-only" role="status">{resultsAnnouncement}</p>
<div class="flex-1 h-full relative flex flex-col" role="table" aria-busy={!entryLoader || (entryLoader.loading && !entryLoader.error)} bind:this={tableElem}>
  {#if progressBar.visible}
    <div class="absolute inset-x-0 top-0 z-10 h-0.5 overflow-hidden bg-primary/20" role="progressbar" aria-label={$t`Loading...`}>
      <div class="h-full w-2/5 bg-primary animate-indeterminate-bar motion-reduce:animate-none"></div>
    </div>
  {/if}
  {#if entryLoader?.error && !results}
    <div class="flex flex-col items-center justify-center h-full gap-4 px-4">
      <div class="flex items-center gap-2 text-muted-foreground">
        <Icon icon="i-mdi-alert-circle-outline" />
        <p>{$t`Failed to load entries`}</p>
      </div>
      <Button variant="outline" icon="i-mdi-refresh" loading={retrying} onclick={retry}>
        {$t`Try again`}
      </Button>
    </div>
  {:else}
    {#if failedQuery || failedRefresh}
      <div class="flex flex-wrap items-center gap-x-2 gap-y-1 mb-2 mx-0.5 md:mr-3 rounded-md border bg-muted/50 px-3 py-2 text-sm text-muted-foreground"
           role={failedQuery ? 'alert' : 'status'}>
        <Icon icon="i-mdi-alert-circle-outline" class="shrink-0" />
        <p class="flex-1 min-w-40">
          {#if failedQuery}
            {$t`Couldn't load results for this search. Showing the previous results.`}
          {:else}
            {pt($t`Couldn't refresh the list. Some entries may be missing or out of date.`, $t`Couldn't refresh the list. Some words may be missing or out of date.`, viewService.currentView)}
          {/if}
        </p>
        <Button class="ms-auto" variant="outline" size="sm" icon="i-mdi-refresh" loading={retrying} onclick={retry}>
          {$t`Try again`}
        </Button>
      </div>
    {/if}
    <div class={cn('flex-1 min-h-0 transition-opacity', dimResults && 'opacity-60')}>
      {#if results?.count === 0 && !emptySearch}
        <div class="flex items-center justify-center h-full px-4">
          {@render emptyState('text-center')}
        </div>
      {/if}

      <VList bind:this={vList}
            data={rowIndexes}
            getKey={rowKey}
            class="h-full p-0.5 md:pr-3 after:h-24 after:block"
            onscroll={() => follower.onLayoutChange()}
            onresize={() => follower.onLayoutChange()}
            onscrollend={() => follower.onScrollEnd()}
            bufferSize={BUFFER_PX}>
        {#snippet children(index: number)}
          {@const entry = results?.entries.get(index)}
          {@const extraRow = extraRowAt(index)}
          {#if extraRow === 'empty'}
            {@render emptyState('ps-5 pe-4 pt-3 pb-2')}
          {:else if extraRow === 'create'}
            {@render newEntryFromSearchRow()}
          {:else if entry}
            <EntryMenu {entry} contextMenu>
              <EntryRow {entry}
                        class="mb-2"
                        selected={selectedEntryId === entry.id}
                        onclick={() => onSelectEntry(entry)}
                        sortWs={shownSortWs}
                        {previewDictionary}
                        {@attach highlightSearchMatches(shownSearch, {matchDiacritics: shownMatchDiacritics})}/>
            </EntryMenu>
          {:else}
            <EntryRow class="mb-2" skeleton={true} {@attach loadIfRowStays(index)}/>
          {/if}
        {/snippet}
      </VList>
    </div>
  {/if}
</div>
