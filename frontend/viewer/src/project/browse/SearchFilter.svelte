<script lang="ts" module>
  /**
   * Whether a search also looks in definitions, example sentences and translations.
   * 'auto': turned on from the list's "more results" button, for the current search only.
   * 'on': the user's own choice, for every search.
   */
  export type SearchMoreFieldsMode = 'off' | 'auto' | 'on';
</script>

<script lang="ts">
  import * as Sidebar from '$lib/components/ui/sidebar';
  import {ComposableInput} from '$lib/components/ui/input';
  import {t} from 'svelte-i18n-lingui';
  import {useProjectStats, useWritingSystemService} from '$project/data';
  import {pt} from '$lib/views/view-text';
  import {ViewBase} from '$lib/dotnet-types';
  import {useViewService} from '$lib/views/view-service.svelte';
  import {formatNumber} from '$lib/components/ui/format';
  import ViewT from '$lib/views/ViewT.svelte';
  import {Input} from '$lib/components/ui/input';
  import OpFilter, {type Op} from './filter/OpFilter.svelte';
  import WsSelect from './filter/WsSelect.svelte';
  import FieldSelect, {type SelectedField} from './filter/FieldSelect.svelte';
  import MissingSelect, {type MissingOption} from './filter/MissingSelect.svelte';
  import SemanticDomainSelect from './filter/SemanticDomainSelect.svelte';
  import PartOfSpeechSelect from './filter/PartOfSpeechSelect.svelte';
  import PublicationSelect from './filter/PublicationSelect.svelte';
  import MorphTypeSelect from './filter/MorphTypeSelect.svelte';
  import CommentSelect, {type CommentFilter} from './filter/CommentSelect.svelte';
  import {sameFilter, toGridify, viewDefaultMorphTypeFilter, type MorphTypeFilter} from './filter/morph-type-filter';
  import {watch} from 'runed';
  import {Icon} from '$lib/components/ui/icon';
  import Label from '$lib/components/ui/label/label.svelte';
  import type {ISemanticDomain, IPartOfSpeech, IPublication} from '$lib/dotnet-types';
  import {Switch} from '$lib/components/ui/switch';
  import {CheckboxItem} from '$lib/components/ui/checkbox';
  import ResponsivePopup from '$lib/components/responsive-popup/responsive-popup.svelte';
  import {IsMobile} from '$lib/hooks/is-mobile.svelte';
  import {Button, XButton} from '$lib/components/ui/button';
  import Hotkey from '$lib/components/hotkey/hotkey.svelte';
  import {useFeatures} from '$lib/services/feature-service';

  const uid = $props.id();
  const features = useFeatures();
  const stats = useProjectStats();
  const viewService = useViewService();
  const wsService = useWritingSystemService();

  let {
    search = $bindable(),
    matchDiacritics = $bindable(false),
    moreFieldsMode = $bindable('off'),
    gridifyFilter = $bindable(undefined),
    semanticDomain = $bindable(),
    partOfSpeech = $bindable(),
    publication = $bindable(),
    unreadComments = $bindable(false),
    filtersActive = $bindable(false),
  }: {
    search: string;
    matchDiacritics?: boolean;
    moreFieldsMode?: SearchMoreFieldsMode;
    gridifyFilter?: string;
    semanticDomain?: ISemanticDomain;
    partOfSpeech?: IPartOfSpeech;
    publication?: IPublication;
    unreadComments?: boolean;
    /** true when the user narrowed the list; a view's own default (its morph type preset) does not count */
    filtersActive?: boolean;
  } = $props();

  let inputRef = $state<HTMLInputElement | null>(null);
  let morphTypeTrigger = $state<HTMLElement | null>(null);
  let missingField = $state<MissingOption | null>(null);
  let selectedField = $state<SelectedField | null>(null);
  let selectedWs = $state<string[]>(wsService.vernacularNoAudio.map(ws => ws.wsId));
  let fieldFilterValue = $state('');
  let filterOp = $state<Op>('contains')
  let includeSubDomains = $state(false);
  let userFilterActive = $state(false);
  // unreadComments is shared with the toolbar's unread badge, so it holds the 'unread' choice
  let otherCommentFilter = $state<Exclude<CommentFilter, 'unread'> | null>(null);
  const commentFilter = $derived<CommentFilter | null>(unreadComments ? 'unread' : otherCommentFilter);
  function setCommentFilter(value: CommentFilter | null) {
    unreadComments = value === 'unread';
    otherCommentFilter = value === 'unread' ? null : value;
  }
  watch(() => unreadComments, (unread) => {
    if (unread) otherCommentFilter = null;
  });

  function focusSearch() {
    inputRef?.focus();
    inputRef?.select();
  }

  function viewDefaultMorphTypes(): MorphTypeFilter {
    return viewDefaultMorphTypeFilter(viewService.currentView.base);
  }

  // Views act as presets: switching view base replaces the morph type filter, even one the user cleared
  let morphTypes = $state<MorphTypeFilter>(viewDefaultMorphTypes());
  watch(() => viewService.currentView.base, () => {
    morphTypes = viewDefaultMorphTypes();
  }, {lazy: true});

  const morphTypesAtDefault = $derived(sameFilter(morphTypes, viewDefaultMorphTypes()));
  const showLiteMorphHint = $derived(morphTypesAtDefault && viewService.currentView.base === ViewBase.FwLite);

  $effect(() => {
    let newFilter: string[] = [];
    switch (missingField?.id) {
      case 'examples': newFilter.push('Senses.ExampleSentences=null'); break;
      case 'translations': newFilter.push('Senses.ExampleSentences.Translations=null'); break;
      case 'senses': newFilter.push('Senses=null'); break;
      case 'partOfSpeech': newFilter.push('Senses.PartOfSpeechId='); break;
      case 'semanticDomains': newFilter.push('Senses.SemanticDomains=null'); break;
      case 'publication': newFilter.push('PublishIn=null'); break;
    }

    if (selectedField && fieldFilterValue && selectedWs?.length > 0) {
      let op: string;
      switch (filterOp) {
        case 'starts-with': op = '^'; break;
        case 'contains': op = '=*'; break;
        case 'ends-with': op = '$'; break;
        case 'equals': op = '='; break;
        case 'not-equals': op = '!='; break;
      }
      let fieldFilter = [];
      let escapedValue = escapeGridifyValue(fieldFilterValue);
      for (let ws of selectedWs) {
        fieldFilter.push(`${selectedField.id}[${ws}]${op}${escapedValue}`);
      }
      //construct a filter like LexemeForm[en]=value|LexemeForm[fr]=value
      newFilter.push('(' + fieldFilter.join('|') + ')')
    }

    if (semanticDomain) {
      newFilter.push(`Senses.SemanticDomains.Code${includeSubDomains ? '^' : '='}${semanticDomain.code}`);
    }

    if (partOfSpeech) {
      newFilter.push(`Senses.PartOfSpeechId=${partOfSpeech.id}`);
    }

    if (publication) {
      newFilter.push(`PublishIn.Id=${publication.id}`);
    }

    switch (commentFilter) {
      case 'any': newFilter.push('CommentThreads!=null'); break;
      case 'unread': newFilter.push('UnreadComments!=null'); break;
      case 'unresolved': newFilter.push('OpenCommentThreads!=null'); break;
    }

    // all user selected filters should be before this line!
    userFilterActive = newFilter.length > 0;

    const morphTypeFilter = toGridify(morphTypes);
    if (morphTypeFilter) newFilter.push(morphTypeFilter);

    gridifyFilter = newFilter.join(', ');
  });


  function escapeGridifyValue(v: string) {
    //from https://alirezanet.github.io/Gridify/guide/filtering#escaping
    return v.replace(/([(),|\\]|\/i)/g, '\\$1');
  }

  $effect(() => {
    filtersActive = userFilterActive || !morphTypesAtDefault;
  });

  const canReset = $derived(userFilterActive || !!search || fieldFilterValue !== '' || !morphTypesAtDefault);

  function resetFilters() {
    search = '';
    clearFilters();
  }

  /** Back to the view's defaults, keeping the search text. */
  export function clearFilters() {
    missingField = null;
    // null tells FieldSelect to fall back to its default field; WsSelect then reacts to the
    // wsType change and repopulates selectedWs with the full writing-system set.
    selectedField = null;
    selectedWs = wsService.vernacularNoAudio.map(ws => ws.wsId);
    fieldFilterValue = '';
    filterOp = 'contains';
    includeSubDomains = false;
    semanticDomain = undefined;
    partOfSpeech = undefined;
    publication = undefined;
    setCommentFilter(null);
    morphTypes = viewDefaultMorphTypes();
  }

  let filtersExpanded = $state(false);
</script>

<Hotkey key="f" onHotkey={focusSearch} />

{#snippet placeholder()}
  {#if stats.current?.totalEntryCount !== undefined}
    <ViewT view={viewService.currentView} classic={$t`Filter # entries`} lite={$t`Filter # words`}>
      <span class="font-bold">
        {formatNumber(stats.current.totalEntryCount)}
      </span>
    </ViewT>
  {:else}
    {pt($t`Filter entries`, $t`Filter words`, viewService.currentView)}
  {/if}
{/snippet}

<div class="flex items-center gap-0.5">
  <Sidebar.Trigger icon="i-mdi-menu" class="aspect-square p-0" />
  <ComposableInput bind:value={search} bind:inputRef inputProps={{ 'aria-label': $t`Filter` }} {placeholder} autofocus class="px-1 items-center overflow-x-hidden h-12 md:h-10">
    {#snippet after()}
      {#if search}
        <XButton onclick={() => search = ''} class="bg-transparent"/>
      {/if}
      <ResponsivePopup
        bind:open={filtersExpanded}
        title={$t`Filters`}
        contentProps={{
          side: 'right', align: 'start', sideOffset: 10, alignOffset: -4,
          class: 'md:w-96'
        }}
      >
        {#snippet titleActions()}
          <Button variant="ghost" size="sm" icon="i-mdi-filter-remove-outline" onclick={resetFilters} disabled={!canReset} title={$t`Reset to view defaults`}>
            {$t`Reset`}
          </Button>
        {/snippet}
        {#snippet trigger({ props })}
          <Button {...props} variant="ghost"
            size={IsMobile.value ? 'icon-sm' : 'icon-xs'}
            icon={filtersActive ? 'i-mdi-filter' : 'i-mdi-filter-outline'}
            aria-label={$t`Toggle filters`} />
        {/snippet}
        <div class="space-y-4">
          <div class="flex flex-col gap-1 pt-1">
            <Switch bind:checked={matchDiacritics} label={$t`Match diacritics exactly`} aria-describedby="{uid}-diacritics-hint" />
            <!-- ps-12 lines the hint up with the switch's label text -->
            <p id="{uid}-diacritics-hint" class="ps-12 max-md:-mt-2 text-xs text-muted-foreground">{$t`When off, a, á, à and ã count as the same letter.`}</p>
          </div>
          <div class="flex flex-col gap-1">
            <!-- Three states: off, on for this search (set from the list, shown as a dash), and always on.
                 Pressing the dash keeps it on, as a partly checked box does everywhere. -->
            <CheckboxItem
              class="mx-2 md:mx-3 data-[state=indeterminate]:border-primary data-[state=indeterminate]:text-primary"
              bind:checked={() => moreFieldsMode === 'on', (checked) => moreFieldsMode = checked ? 'on' : 'off'}
              bind:indeterminate={() => moreFieldsMode === 'auto', () => {}}
              label={$t`Also search definitions and examples`}
              aria-describedby="{uid}-more-fields-hint" />
            <!-- a visible line, not a tooltip: it has to be readable on a phone. The box's margins and ps-12 line both up with the switch above -->
            <p id="{uid}-more-fields-hint" class="ps-12 max-md:-mt-2 text-xs text-muted-foreground">
              {#if moreFieldsMode === 'auto'}
                {$t`On for this search, from "more results". Turns off when you clear the search.`}
              {:else}
                {$t`Results from definitions, example sentences and translations are listed after the words. Needs 3 letters or more.`}
              {/if}
            </p>
          </div>
          <div class="flex flex-col">
            <Label id="{uid}-morph-type-label" class="p-2">{$t`Morph type`}</Label>
            <MorphTypeSelect bind:value={morphTypes} bind:triggerRef={morphTypeTrigger} labelledBy="{uid}-morph-type-label"
              describedBy={showLiteMorphHint ? `${uid}-lite-morph-hint` : undefined} />
            {#if showLiteMorphHint}
              <p id="{uid}-lite-morph-hint" class="flex gap-1 text-xs text-muted-foreground mt-1 px-1">
                <Icon icon="i-mdi-information-outline" class="size-3.5 shrink-0 mt-px" />
                <span>
                  {$t`This view shows only whole words and phrases.`}
                  <button type="button" class="underline hover:text-foreground" onclick={() => { morphTypes = 'all'; morphTypeTrigger?.focus(); }}>{$t`Show all`}</button>
                </span>
              </p>
            {/if}
          </div>
          <div class="flex flex-col">
            <Label class="p-2">{$t`Semantic domain`}</Label>
            <SemanticDomainSelect bind:value={semanticDomain} />
            <Switch
              class="mt-1.5"
              disabled={!semanticDomain}
              bind:checked={includeSubDomains}
              label={$t`Include subdomains`}
            />
          </div>
          <div class="flex flex-col">
            <Label class="p-2">{pt($t`Grammatical info.`, $t`Part of speech`, viewService.currentView)}</Label>
            <PartOfSpeechSelect bind:value={partOfSpeech} />
          </div>
          <div class="flex flex-col">
            <Label class="p-2">{$t`Publication`}</Label>
            <PublicationSelect bind:value={publication} />
          </div>
          <div class="flex flex-col">
            <Label class="p-2">{$t`Incomplete entries`}</Label>
            <MissingSelect bind:value={missingField} />
          </div>
          {#if features.comments}
            <div class="flex flex-col">
              <Label id="{uid}-comments-label" class="p-2">{$t`Comments`}</Label>
              <CommentSelect bind:value={() => commentFilter, setCommentFilter} labelledBy="{uid}-comments-label" />
            </div>
          {/if}
          <div class="flex flex-col">
            <Label class="p-2">{$t`Specific field`}</Label>
            <div class="flex flex-col gap-2 items-stretch">
              <div class="flex flex-row gap-2 flex-1">
                <!-- Field Picker -->
                <FieldSelect bind:value={selectedField} />
                <!-- Writing System Picker -->
                <WsSelect bind:value={selectedWs} wsType={selectedField?.ws} />
              </div>
              <div class="flex flex-row gap-2 flex-1">
                <OpFilter bind:value={filterOp} />
                <Input
                  bind:value={fieldFilterValue}
                  placeholder={$t`Filter for...`}
                  class="flex-1"
                />
              </div>
            </div>
          </div>
        </div>
      </ResponsivePopup>
    {/snippet}
  </ComposableInput>
</div>
