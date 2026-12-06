<script lang="ts">
  import EntryOrSensePicker, {type EntrySenseSelection} from '../EntryOrSensePicker.svelte';
  import {randomId} from '$lib/utils';
  import EntryOrSenseItemList from '../EntryOrSenseItemList.svelte';
  import type {IEntry, IComplexFormComponent} from '$lib/dotnet-types';
  import {useWritingSystemService} from '$project/data';
  import {Button} from '$lib/components/ui/button';
  import {t} from 'svelte-i18n-lingui';
  import {pt} from '$lib/views/view-text';
  import {useViewService} from '$lib/views/view-service.svelte';
  import type {ReadonlyDeep} from 'type-fest';
  import {senseInEntry, senseLabel} from '../sense-ref';
  import {useLinkedEntries} from '../linked-entries.svelte';

  type Props = {
    value: IComplexFormComponent[];
    readonly: boolean;
    entry: ReadonlyDeep<IEntry>;
    onchange: (value: IComplexFormComponent[]) => void;
  }

  let {
    value = $bindable(),
    readonly,
    entry,
    onchange,
  }: Props = $props();

  let writingSystemService = useWritingSystemService();
  const viewService = useViewService();
  const linkedEntries = useLinkedEntries(() => value.map(cf => cf.complexFormEntryId));

  function addComplexForm(selection: EntrySenseSelection) {
    const complexForm: IComplexFormComponent = {
      id: randomId(),
      complexFormEntryId: selection.entry.id,
      complexFormHeadword: writingSystemService.firstHeadword(selection.entry),
      componentEntryId: entry.id,
      componentHeadword: writingSystemService.firstHeadword(entry),
    };
    value = [...value, complexForm];
    onchange?.(value);
  }

  function complexFormLabel(cf: IComplexFormComponent): string | undefined {
    const found = senseInEntry(entry, cf.componentSenseId);
    const sense = typeof found === 'object' ? senseLabel(writingSystemService, viewService.currentView, found) : undefined;
    const complexForm = linkedEntries.get(cf.complexFormEntryId);
    const headword = complexForm
      ? writingSystemService.viewBestHeadwordWithHomograph(complexForm, viewService.currentView)
      : cf.complexFormHeadword;
    // Without a headword, leave the list its own placeholder rather than show only the sense
    return sense && headword ? `${headword} (${sense})` : headword;
  }

  function disableEntry(e: IEntry): false | { reason: string } {
    if (e.id === entry.id) return { reason: pt($t`Current Entry`, $t`Current Word`, viewService.currentView) };
    if (entry.components.some((c) => c.componentEntryId === e.id)) return { reason: pt($t`Component`, $t`Part`, viewService.currentView) };
    if (entry.complexForms.some((cf) => cf.complexFormEntryId === e.id)) return { reason: pt($t`Complex Form`, $t`Part of`, viewService.currentView) };
    return false;
  }
</script>

<EntryOrSenseItemList bind:items={value} {readonly} {onchange} getEntryId={(e) => e.complexFormEntryId} getHeadword={complexFormLabel}>
  {#snippet actions()}
    <EntryOrSensePicker title={pt($t`Add complex form`, $t`Add part of`, viewService.currentView)} mode="only-entries" pick={(e) => addComplexForm(e)}
      {disableEntry}>
      {#snippet trigger({ props })}
        <Button {...props} icon="i-mdi-plus" size="xs">
          {pt($t`Complex Form`, $t`Part of`, viewService.currentView)}
        </Button>
      {/snippet}
    </EntryOrSensePicker>
  {/snippet}
</EntryOrSenseItemList>
