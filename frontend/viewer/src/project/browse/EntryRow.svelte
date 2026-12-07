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
  import {findEntryMatchLine, type EntryMatchOptions, type MatchField} from './entry-match-line';
  import {findSearchMatchRanges} from '$lib/utils/search-highlight';
  import type {Attachment} from 'svelte/attachments';

  interface Props extends WithoutChildrenOrChild<ListItemProps> {
    entry?: IEntry;
    badge?: Snippet;
    previewDictionary?: boolean;
    /** Writing system being sorted by; the shown headword prefers it. Undefined = default vernacular. */
    sortWs?: string;
    /** PROTOTYPE: the search this row is a result of; the row adds one line with the matching field when it shows no match itself */
    searchMatch?: Omit<EntryMatchOptions, 'visible' | 'vernacular' | 'analysis'>;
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

  // PROTOTYPE: in the real change these come from the field labels the entry editor uses
  const matchFieldLabels: Record<MatchField, string> = $derived({
    lexemeForm: $t`Lexeme form`, citationForm: $t`Citation form`, gloss: $t`Gloss`,
    definition: $t`Definition`, example: $t`Example`, translation: $t`Translation`,
  });
  // PROTOTYPE: whether what the row renders contains a match is read off the rendered text, with the function the
  // highlighter uses. So it holds for both row modes, for writing systems the view hides and for custom views,
  // without repeating any rendering rule. undefined = not looked yet.
  let showsMatch = $state<boolean>();
  const watchShownMatch: Attachment = (element) => {
    if (!searchMatch) return;
    const {query, lexemeQuery, matchDiacritics} = searchMatch;
    const update = () => showsMatch = findSearchMatchRanges(element, [query, lexemeQuery].filter(q => !!q.trim()), {matchDiacritics}).length > 0;
    update();
    const observer = new MutationObserver(update);
    observer.observe(element, {childList: true, subtree: true, characterData: true});
    return () => {
      observer.disconnect();
      showsMatch = undefined;
    };
  };
  const matchLine = $derived.by(() => {
    if (!entry || !searchMatch || showsMatch !== false) return undefined;
    const line = findEntryMatchLine(entry, {
      ...searchMatch,
      vernacular: writingSystemService.vernacularNoAudio.map(ws => ws.wsId),
      analysis: writingSystemService.analysisNoAudio.map(ws => ws.wsId),
      visible: [],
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
  <!-- display: contents, so the layout is unchanged; the match line stays outside, or it would count as shown -->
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
        {#if best?.value}{best.value}<HomographNumber homographNumber={entry.homographNumber} />{:else}{$t`Untitled`}{/if}
      </span>
      {@render badge?.()}
    </h2>
    {#if entry.senses.length}
      <div class="flex justify-between items-end">
        <div class="text-sm text-muted-foreground">
          {sensePreview}
        </div>
        {#if partOfSpeech}
          <Badge>
            {partOfSpeechService.getLabel(partOfSpeech)}
          </Badge>
        {/if}
      </div>
    {/if}
  {/if}
  </div>
    {#if matchLine}
      <!-- the label is inline and the text flows on from it, so the text wraps to the full width of the row -->
      <div class="mt-1 text-sm line-clamp-2 wrap-break-word">
        <span class="mr-1 text-xs text-muted-foreground" data-no-search-highlight>{matchLine.label} · {matchLine.wsLabel}</span>
        {matchLine.text}
      </div>
    {/if}
  {/if}
</ListItem>
