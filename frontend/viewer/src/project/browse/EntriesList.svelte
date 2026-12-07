<script lang="ts">
  import {type IEntry, type IPartOfSpeech, type IPublication, type ISemanticDomain} from '$lib/dotnet-types';
  import {watch} from 'runed';
  import EntryRow from './EntryRow.svelte';
  import Button from '$lib/components/ui/button/button.svelte';
  import ListItem from '$lib/components/ListItem.svelte';
  import EntriesListEmptyState from './EntriesListEmptyState.svelte';
  import {cn} from '$lib/utils';
  import {t} from 'svelte-i18n-lingui';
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
  import {EntryLoaderService} from '$lib/services/entry-loader-service.svelte';
  import {onDestroy, untrack} from 'svelte';
  import type {Attachment} from 'svelte/attachments';
  import {useViewService} from '$lib/views/view-service.svelte';
  import {useWritingSystemService} from '$project/data';
  import {useFeatures} from '$lib/services/feature-service';
  import {useDelayedIndicator} from '$lib/utils/delayed-indicator.svelte';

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
  const canCreateFromSearch = $derived(shownSearch.trim() && !disableNewEntry && features.write);
  const showCreateRow = $derived(canCreateFromSearch && !!results?.count);

  // Before the first load there is no count, so a few rows stand in as skeletons.
  const skeletonRowCount = Math.ceil(Math.random() * 3) + 3;
  const rowCount = $derived((results?.count ?? skeletonRowCount) + (showCreateRow ? 1 : 0));
  // A new array per results, so virtua asks for the row keys again.
  const rowIndexes = $derived.by(() => {
    void results;
    return Array.from({length: rowCount}, (_, index) => index);
  });
  // Keyed by entry, so a row's open menu or dialog can't end up acting on another entry after a refresh.
  function rowKey(index: number): string {
    return results?.entries.get(index)?.id ?? `row-${index}`;
  }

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

  $effect(() => {
    if (entryLoader?.error) {
      AppNotification.error($t`Failed to load entries`, entryLoader.error.message);
    }
  });

  // While a new query runs, the previous results stay on screen. A slow query gets a progress bar and dims them.
  const replacingResults = $derived(!!entryLoader?.querying && !!results);
  const progressBar = useDelayedIndicator(() => replacingResults, {showDelay: 400, minVisible: 200});
  // The bar may outlast the query by its minimum time; the dimming ends as soon as results land.
  const dimResults = $derived(progressBar.visible && replacingResults);

  // A change can move an entry in the sort order or in/out of the current filter,
  // so we re-query the rows on screen once rather than patch rows per entry.
  // Results from a refresh newer than this include a change to the selected entry, which may have moved.
  let followSelectedAfterRefresh: number | undefined;
  projectEventBus.onEntriesChanged(({changedEntryIds}) => {
    if (selectedEntryId && changedEntryIds.includes(selectedEntryId)) followSelectedAfterRefresh = entryLoader?.latestRefreshId;
    entryLoader?.refreshSoon();
  });

  // Only a comment-filtered list can change on a comment event.
  projectEventBus.onCommentsChanged(() => {
    if (!gridifyFilter?.includes('Comment')) return;
    entryLoader?.refreshSoon();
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

  // After a search, filter or sort change lands, and whenever the selection changes, show the selected entry or the top.
  watch(() => [vList, selectedEntryId, entryLoader?.loading] as const, ([, , loading], previous) => {
    if (!vList || loading !== false) return;
    void scrollToSelectedOrTop(previous?.[2] === true);
  });

  // After a data change the list stays where it is, unless the selected entry changed and may have moved.
  watch(() => results, () => {
    if (followSelectedAfterRefresh === undefined || !results || results.refreshId <= followSelectedAfterRefresh) return;
    followSelectedAfterRefresh = undefined;
    if (selectedEntryId) void tryToScrollToEntry(selectedEntryId);
  });
  watch(() => [selectedEntryId, entryLoader?.error], () => followSelectedAfterRefresh = undefined, {lazy: true});

  async function scrollToSelectedOrTop(newResults: boolean) {
    const currentId = selectedEntryId;
    if (!vList) return;
    // Looking up the selected entry's index can take a while, and the new results shouldn't sit at the old offset meanwhile.
    if (newResults && !(currentId && results?.indexById.has(currentId)) && vList.getScrollOffset() !== 0) vList.scrollTo(0);
    const scrolled = currentId && await tryToScrollToEntry(currentId);
    // virtua applies scrollTo late enough to undo a scroll the user starts right after a load, so skip it when it's a no-op.
    if (!scrolled && selectedEntryId === currentId && vList.getScrollOffset() !== 0) vList.scrollTo(0);
  }

  /** Returns false when the entry isn't in the list or the selection moved on while looking it up. */
  export async function tryToScrollToEntry(entryId: string): Promise<boolean> {
    if (!entryLoader || !vList) return false;

    const index = await entryLoader.getOrLoadEntryIndex(entryId);
    if (entryId !== selectedEntryId) return false;
    if (index < 0) return false;
    if (!vList) return false; // may have unmounted during the await

    if (!isRowFullyVisible(vList, index)) {
      //using smooth scroll caused lag, maybe only do it if scrolling a short distance?
      vList.scrollToIndex(index, { align: 'center' });
    }
    return true;
  }

  function isRowFullyVisible(list: VListHandle, index: number): boolean {
    const visibleStart = list.getScrollOffset();
    const visibleEnd = visibleStart + list.getViewportSize();
    const rowStart = list.getItemOffset(index);
    const rowEnd = rowStart + list.getItemSize(index);
    return rowStart >= visibleStart && rowEnd <= visibleEnd;
  }

  export async function selectNextEntry(): Promise<IEntry | undefined> {
    if (!entryLoader) return undefined;
    const indexOfSelected = selectedEntryId
      ? await entryLoader.getOrLoadEntryIndex(selectedEntryId)
      : -1;
    const nextIndex = indexOfSelected < 0 ? 0 : indexOfSelected + 1;

    if (!entryLoader.results || nextIndex >= entryLoader.results.count) {
      return undefined;
    }

    const nextEntry = await entryLoader.getOrLoadEntryByIndex(nextIndex);
    onSelectEntry(nextEntry);
    return nextEntry;
  }
</script>

{#snippet newEntryFromSearchRow(className: string = '')}
  <ListItem
    class={cn('bg-transparent shadow-none hover:shadow-none border-2 border-dashed border-muted-foreground/40', className)}
    onclick={() => handleNewEntry(shownSearch)}>
    {#snippet icon()}
      <Icon icon="i-mdi-plus-thick" class="size-6 text-primary/60" />
    {/snippet}
    <span class="font-medium text-2xl">{shownSearch}</span>
    <span class="text-sm text-muted-foreground">{$t`Add to dictionary`}</span>
  </ListItem>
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
  {#if !disableNewEntry}
    <PrimaryNewEntryButton onclick={() => handleNewEntry()} shortForm />
  {/if}
</FabContainer>

<div class="flex-1 h-full relative" role="table" aria-busy={!!entryLoader?.loading && !entryLoader.error}>
  {#if progressBar.visible}
    <div class="absolute inset-x-0 top-0 z-10 h-0.5 overflow-hidden bg-primary/20" role="progressbar" aria-label={$t`Loading...`}>
      <div class="h-full w-2/5 bg-primary animate-indeterminate-bar motion-reduce:animate-none"></div>
    </div>
  {/if}
  {#if entryLoader?.error}
    <div class="flex items-center justify-center h-full text-muted-foreground gap-2">
      <Icon icon="i-mdi-alert-circle-outline" />
      <p>{$t`Failed to load entries`}</p>
    </div>
  {:else}
    <div class={cn('h-full transition-opacity', dimResults && 'opacity-60')}>
      {#if results?.count === 0}
        <EntriesListEmptyState
          showDiacriticsHint={matchDiacritics && !!shownSearch}
          onIgnoreDiacritics={() => matchDiacritics = false}>
          {#if canCreateFromSearch}
            {@render newEntryFromSearchRow('max-w-md')}
          {/if}
        </EntriesListEmptyState>
      {/if}

      <VList bind:this={vList}
            data={rowIndexes}
            getKey={rowKey}
            class="h-full p-0.5 md:pr-3 after:h-12 after:block"
            bufferSize={BUFFER_PX}>
        {#snippet children(index: number)}
          {@const entry = results?.entries.get(index)}
          {#if entry}
            <EntryMenu {entry} contextMenu>
              <EntryRow {entry}
                        class="mb-2"
                        selected={selectedEntryId === entry.id}
                        onclick={() => onSelectEntry(entry)}
                        sortWs={sort?.writingSystem}
                        {previewDictionary}/>
            </EntryMenu>
          {:else if index === results?.count}
            {@render newEntryFromSearchRow()}
          {:else}
            <EntryRow class="mb-2" skeleton={true} {@attach loadIfRowStays(index)}/>
          {/if}
        {/snippet}
      </VList>
    </div>
  {/if}
</div>
