<script lang="ts">
  import * as Editor from '$lib/components/editor';
  import type {IPartOfSpeech, ISense} from '$lib/dotnet-types';
  import {objectTemplateAreas, useViewService} from '$lib/views/view-service.svelte';
  import {fieldRecord} from '$lib/views/view-data';
  import {entityConfig} from '$lib/views/entity-config';
  import {tvt} from '$lib/views/view-text';
  import {cn} from '$lib/utils';
  import {usePartsOfSpeech, useWritingSystemService} from '$project/data';
  import DiffMultiString from './DiffMultiString.svelte';
  import DiffRichText from './DiffRichText.svelte';
  import DiffSelect from './DiffSelect.svelte';
  import DiffMultiSelect from './DiffMultiSelect.svelte';
  import DiffPictures from './DiffPictures.svelte';
  import DiffAnchorRow from './DiffAnchorRow.svelte';
  import DiffNoVisibleChanges from './DiffNoVisibleChanges.svelte';
  import {senseAnchor} from './anchor-text';
  import DiffCollapsed from './DiffCollapsed.svelte';
  import {provideDiffFocus} from './diff-focus.svelte';
  import {changedFieldIds, changesOnly, showChangedFields, type DiffMode} from './changed-fields';
  import {senseCompareAs} from './compare-as';

  // `anchor: false` when the caller names the entity itself, e.g. the activity preview's change header.
  // `noVisibleChangesNote: false` when the caller already says what changed, e.g. that the entity moved.
  let {before, after, mode = 'full', anchor = true, noVisibleChangesNote = true}: {
    before?: ISense; after?: ISense; mode?: DiffMode; anchor?: boolean; noVisibleChangesNote?: boolean;
  } = $props();

  const writingSystemService = useWritingSystemService();
  const partsOfSpeech = usePartsOfSpeech();
  const viewService = useViewService();

  // Complex form links aren't diffed here (each is its own change), and an empty grid row would still take a gap
  const diffedFields = $derived(viewService.currentView.senseFields.filter(f => f.fieldId !== 'complexForms'));
  const viewFields = $derived(showChangedFields(diffedFields, before, after, senseCompareAs));
  const changed = $derived(changedFieldIds(viewFields, before, after, senseCompareAs));

  // Without a visible change there's nothing to focus on, so the whole sense shows.
  const diffFocus = provideDiffFocus(() => mode === 'changes' && changed.size > 0);
  const focus = $derived(changesOnly(viewFields, changed, after, senseCompareAs));
  const senseFields = $derived(diffFocus.collapsed ? focus.fields : viewFields);
  const fields = $derived(fieldRecord(senseFields));

  // The id is the source of truth: a legacy snapshot can carry an id without the object.
  function partOfSpeech(sense: ISense | undefined): IPartOfSpeech | undefined {
    const id = sense?.partOfSpeechId;
    if (!id) return undefined;
    if (sense.partOfSpeech?.id === id) return sense.partOfSpeech;
    return partsOfSpeech.current.find((pos) => pos.id === id) ?? {id, name: {}, predefined: false};
  }
</script>

{#if anchor}
  <DiffAnchorRow {...senseAnchor(writingSystemService, viewService.currentView, before, after)} />
{/if}
{#if noVisibleChangesNote && mode === 'changes' && before && after && !changed.size}
  <DiffNoVisibleChanges />
{/if}

<!-- Hidden when empty, or its grid gap shows -->
<Editor.SubGrid class={cn('gap-2', senseFields.some((field) => field.show) || 'hidden')} style="grid-template-areas: {objectTemplateAreas(senseFields)}">
  <Editor.Field.Root fieldId="gloss" class={cn(fields.gloss?.show || 'hidden')}>
    <Editor.Field.Title name={$tvt(entityConfig.sense.gloss.label)} helpId={entityConfig.sense.gloss.helpId} />
    <Editor.Field.Body subGrid>
      <DiffMultiString before={before?.gloss} after={after?.gloss}
                       writingSystems={writingSystemService.viewAnalysis(viewService.currentView)} />
    </Editor.Field.Body>
  </Editor.Field.Root>

  <Editor.Field.Root fieldId="definition" class={cn(fields.definition?.show || 'hidden')}>
    <Editor.Field.Title name={$tvt(entityConfig.sense.definition.label)} helpId={entityConfig.sense.definition.helpId} />
    <Editor.Field.Body subGrid>
      <DiffRichText before={before?.definition} after={after?.definition}
                    writingSystems={writingSystemService.viewAnalysis(viewService.currentView)} />
    </Editor.Field.Body>
  </Editor.Field.Root>

  <Editor.Field.Root fieldId="partOfSpeechId" class={cn(fields.partOfSpeechId?.show || 'hidden')}>
    <Editor.Field.Title name={$tvt(entityConfig.sense.partOfSpeechId.label)} helpId={entityConfig.sense.partOfSpeechId.helpId} />
    <Editor.Field.Body>
      <DiffSelect before={partOfSpeech(before)} after={partOfSpeech(after)}
                  idSelector={(pos) => pos.id}
                  labelSelector={(pos) => partsOfSpeech.getLabel(pos)} />
    </Editor.Field.Body>
  </Editor.Field.Root>

  <Editor.Field.Root fieldId="semanticDomains" class={cn(fields.semanticDomains?.show || 'hidden')}>
    <Editor.Field.Title name={$tvt(entityConfig.sense.semanticDomains.label)} helpId={entityConfig.sense.semanticDomains.helpId} />
    <Editor.Field.Body>
      <DiffMultiSelect before={before?.semanticDomains} after={after?.semanticDomains}
                       idSelector={(sd) => sd.id}
                       labelSelector={(sd) => `${sd.code} ${writingSystemService.pickBestAlternative(sd.name, 'analysis')}`} />
    </Editor.Field.Body>
  </Editor.Field.Root>

  <Editor.Field.Root fieldId="pictures" class={cn(fields.pictures?.show || 'hidden')}>
    <Editor.Field.Title name={$tvt(entityConfig.sense.pictures.label)} helpId={entityConfig.sense.pictures.helpId} />
    <Editor.Field.Body>
      <DiffPictures before={before?.pictures} after={after?.pictures} />
    </Editor.Field.Body>
  </Editor.Field.Root>
</Editor.SubGrid>
<DiffCollapsed focus={diffFocus} unchanged={focus.unchanged} />
