<script lang="ts">
  import EntryOrSensePicker, { type EntrySenseSelection } from '../EntryOrSensePicker.svelte';
  import { randomId } from '$lib/utils';
  import EntryOrSenseItemList from '../EntryOrSenseItemList.svelte';
  import {Button} from '$lib/components/ui/button';
  import type { IEntry, ISense, IComplexFormComponent } from '$lib/dotnet-types';
  import {useWritingSystemService} from '$project/data';
  import {t} from 'svelte-i18n-lingui';
  import {pt} from '$lib/views/view-text';
  import {useViewService} from '$lib/views/view-service.svelte';
  import type {ReadonlyDeep} from 'type-fest';
  import {useLinkedEntries} from '../linked-entries.svelte';
  import {senseInEntry, senseLabel} from '../sense-ref';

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

  const writingSystemService = useWritingSystemService();
  const viewService = useViewService();
  const linkedEntries = useLinkedEntries(() => value.map(c => c.componentEntryId));

  function componentLabel(component: IComplexFormComponent): string | undefined {
    const componentEntry = linkedEntries.get(component.componentEntryId);
    if (!componentEntry) return component.componentHeadword;
    const headword = writingSystemService.viewBestHeadwordWithHomograph(componentEntry, viewService.currentView);
    const found = senseInEntry(componentEntry, component.componentSenseId);
    const sense = typeof found === 'object' ? senseLabel(writingSystemService, viewService.currentView, found) : undefined;
    return sense && headword ? `${headword} (${sense})` : headword;
  }

  function addComponent(selection: EntrySenseSelection) {
    const component: IComplexFormComponent = {
      id: randomId(),
      complexFormEntryId: entry.id,
      complexFormHeadword: writingSystemService.firstHeadword(entry),
      componentEntryId: selection.entry.id,
      componentSenseId: selection.sense?.id,
      componentHeadword: writingSystemService.firstHeadword(selection.entry),
    };
    value = [...value, component];
    onchange?.(value);
  }

  function disableEntry(e: IEntry): false | { disableSenses?: true, reason: string } {
    if (e.id === entry.id) return { reason: pt($t`Current Entry`, $t`Current Word`, viewService.currentView), disableSenses: true };
    if (entry.components.some((c) => c.componentEntryId === e.id && !c.componentSenseId)) return { reason: pt($t`Component`, $t`Part`, viewService.currentView) };
    if (entry.complexForms.some((cf) => cf.complexFormEntryId === e.id)) return { reason: pt($t`Complex Form`, $t`Part of`, viewService.currentView), disableSenses: true };
    return false;
  }

  function disableSense(s: ISense, e: IEntry): false | string {
    if (entry.components.some((c) => c.componentEntryId === e.id && c.componentSenseId === s.id)) return pt($t`Component`, $t`Part of`, viewService.currentView);
    return false;
  }
</script>

<EntryOrSenseItemList bind:items={value} {readonly} orderable {onchange} getEntryId={(e) => e.componentEntryId} getHeadword={componentLabel}>
  {#snippet actions()}
    <EntryOrSensePicker title={$t`Add component`} pick={(e) => addComponent(e)}
      {disableEntry} {disableSense}>
      {#snippet trigger({ props })}
        <Button {...props} icon="i-mdi-plus" size="xs">
          {$t`Component`}
        </Button>
      {/snippet}
    </EntryOrSensePicker>
  {/snippet}
</EntryOrSenseItemList>
