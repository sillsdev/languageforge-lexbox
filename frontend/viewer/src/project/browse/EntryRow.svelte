<script lang="ts">
  import DictionaryEntry from '$lib/components/dictionary/DictionaryEntry.svelte';
  import HomographNumber from '$lib/components/dictionary/HomographNumber.svelte';
  import ListItem, {type ListItemProps} from '$lib/components/ListItem.svelte';
  import Badge from '$lib/components/ui/badge/badge.svelte';
  import type {IEntry} from '$lib/dotnet-types';
  import {usePartsOfSpeech, useWritingSystemService} from '$project/data';
  import type {WithoutChildrenOrChild} from 'bits-ui';
  import type {Snippet} from 'svelte';
  import {t} from 'svelte-i18n-lingui';
  import {useViewService} from '$lib/views/view-service.svelte';
  import {findEntryMatchLine, type MatchField} from './entry-match-line';
  import {findSearchMatchRanges} from '$lib/utils/search-highlight';
  import type {TextMatchOptions} from '$lib/utils/text-match';
  import type {Attachment} from 'svelte/attachments';

  interface Props extends WithoutChildrenOrChild<ListItemProps> {
    entry?: IEntry;
    badge?: Snippet;
    previewDictionary?: boolean;
    /** Writing system being sorted by; the shown headword prefers it. Undefined = default vernacular. */
    sortWs?: string;
    /**
     * The search that found this entry in a definition or an example. When the row shows no match itself,
     * it adds one line with the text that matched.
     */
    searchMatch?: TextMatchOptions & {query: string};
  };

  let {
    entry,
    ref = $bindable(null),
    badge,
    previewDictionary = false,
    sortWs,
    searchMatch,
    ...rest
  }: Props = $props();

  const writingSystemService = useWritingSystemService();
  const partOfSpeechService = usePartsOfSpeech();
  const viewService = useViewService();
  const sensePreview = $derived(writingSystemService.viewFirstDefOrGlossVal(entry?.senses?.[0], viewService.currentView));
  const partOfSpeech = $derived(entry?.senses?.[0]?.partOfSpeech);

  const matchFieldLabels: Record<MatchField, string> = $derived({
    definition: $t`Definition`,
    example: $t`Example`,
    translation: $t`Translation`,
  });
  // Whether the row shows a match is read off its rendered text, the way the highlighter finds matches.
  // So it holds for both list modes and any view, without repeating what they render. Undefined: not looked yet.
  let showsMatch = $state<boolean>();
  function watchShownMatch(element: Element): ReturnType<Attachment> {
    const query = searchMatch?.query.trim();
    if (!query) return;
    const options = {matchDiacritics: searchMatch?.matchDiacritics};
    function update() {
      showsMatch = findSearchMatchRanges(element, query!, options).length > 0;
    }
    update();
    const observer = new MutationObserver(update);
    observer.observe(element, {childList: true, subtree: true, characterData: true});
    return () => {
      observer.disconnect();
      showsMatch = undefined;
    };
  }
  const matchLine = $derived.by(() => {
    if (!entry || !searchMatch || showsMatch !== false) return undefined;
    const line = findEntryMatchLine(entry, {
      ...searchMatch,
      vernacular: writingSystemService.vernacularNoAudio.map(ws => ws.wsId),
      analysis: writingSystemService.analysisNoAudio.map(ws => ws.wsId),
    });
    if (!line) return undefined;
    const ws = [...writingSystemService.vernacularNoAudio, ...writingSystemService.analysisNoAudio].find(w => w.wsId === line.wsId);
    return {...line, label: matchFieldLabels[line.field], wsLabel: ws?.abbreviation || line.wsId};
  });

  // Generate random widths for skeleton UI elements
  function randomWidth(min: number, max: number): string {
    const percentage = Math.floor(Math.random() * (max - min + 1) + min);
    return `${percentage}%`;
  }

  // Generate random values when component is created
  const headwordWidth = randomWidth(20, 50);
  const definitionWidth = randomWidth(10, 70);

  // Calculate animation delay based on index (staggered effect)
  const animationDelay = `${(Math.random() * 5) * 0.15}s`;

  const defaultWs = $derived(sortWs
    ?? writingSystemService.viewVernacularNoAudio(viewService.currentView)[0]?.wsId
    ?? '');
</script>

<ListItem bind:ref {...rest}>
  {#if rest.skeleton || !entry}
    <div class="h-8 flex items-center">
      <div class="h-5 motion-safe:animate-shimmer rounded" style="width: {headwordWidth}"></div>
    </div>
    <div class="flex justify-between items-end gap-2">
      <div class="h-4 my-0.5 motion-safe:animate-pulse bg-muted-foreground/20 rounded" style="width: {definitionWidth}; animation-delay: {animationDelay}"></div>
      <div class="h-5.5 w-12 shrink-0 motion-safe:animate-pulse bg-muted-foreground/20 rounded-full" style="animation-delay: {animationDelay}"></div>
    </div>
  {:else}
    <!-- display: contents keeps the layout as it was. The match line stays outside, or it would count as shown. -->
    <div class="contents" {@attach watchShownMatch}>
      {#if previewDictionary}
        <DictionaryEntry {entry}/>
      {:else}
        <!-- Show the WS abbreviation if the headword we display does not match what the user is expecting -->
        {@const best = writingSystemService.viewBestHeadwordIn(entry, viewService.currentView, defaultWs)}
        {@const fallbackWs = best && best.ws.wsId !== defaultWs ? best.ws : undefined}
        <h2 class="font-medium text-2xl flex min-w-0 justify-between items-center gap-2">
          <span class="min-w-0 wrap-break-word">
            {#if fallbackWs}
              <span class="-mr-1 relative -bottom-px text-xs font-normal text-foreground/80" data-no-search-highlight title={fallbackWs.name}>{fallbackWs.abbreviation || fallbackWs.wsId}</span>
            {/if}
            {#if best?.value}{best.value}<HomographNumber homographNumber={entry.homographNumber} />{:else}<span data-no-search-highlight>{$t`Untitled`}</span>{/if}
          </span>
          {@render badge?.()}
        </h2>
        {#if entry.senses.length}
          <div class="flex justify-between items-end">
            <div class="text-sm text-muted-foreground">
              {sensePreview}
            </div>
            {#if partOfSpeech}
              <Badge data-no-search-highlight>
                {partOfSpeechService.getLabel(partOfSpeech)}
              </Badge>
            {/if}
          </div>
        {/if}
      {/if}
    </div>
    {#if matchLine}
      <!-- The label is inline and the text flows on from it, so the text wraps to the full width of the row. -->
      <div class="mt-1 text-sm line-clamp-2 wrap-break-word" data-testid="match-line">
        <span class="me-1 text-xs text-muted-foreground" data-no-search-highlight>{matchLine.label} · {matchLine.wsLabel}</span>
        {matchLine.text}
      </div>
    {/if}
  {/if}
</ListItem>
