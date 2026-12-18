<script lang="ts">
  import EntryOrSensePicker, {type EntrySenseSelection} from '../EntryOrSensePicker.svelte';
  import {randomId} from '$lib/utils';
  import EntryOrSenseItemList from '../EntryOrSenseItemList.svelte';
  import type {IEntry, IComplexFormComponent, ISense} from '$lib/dotnet-types';
  import {useWritingSystemService} from '$project/data';
  import {Button} from '$lib/components/ui/button';
  import {t} from 'svelte-i18n-lingui';
  import {pt} from '$lib/views/view-text';
  import {useViewService} from '$lib/views/view-service.svelte';
  import type {ReadonlyDeep} from 'type-fest';
  import {senseDialogDescription, senseInEntry, senseLabel} from '../sense-ref';

  type Props = {
    /** All of the entry's complex forms; only the ones linked to `sense` are shown, or without it, the ones the senses don't show */
    value: IComplexFormComponent[];
    readonly: boolean;
    entry: ReadonlyDeep<IEntry>;
    sense?: ReadonlyDeep<ISense>;
    onchange: (value: IComplexFormComponent[]) => void;
  }

  let {
    value = $bindable(),
    readonly,
    entry,
    sense,
    onchange,
  }: Props = $props();

  let writingSystemService = useWritingSystemService();
  const viewService = useViewService();

  // When the view hides the sense field (as custom views saved before it existed do), sense links stay here, labeled
  const sensesShowTheirs = $derived(viewService.currentView.senseFields.some(f => f.fieldId === 'complexForms' && f.show));

  function isLinkedHere(cf: IComplexFormComponent): boolean {
    return sense ? cf.componentSenseId === sense.id : !cf.componentSenseId;
  }

  function isShownHere(cf: IComplexFormComponent): boolean {
    return isLinkedHere(cf) || (!sense && !sensesShowTheirs);
  }

  const shown = $derived(value.filter(isShownHere));

  function setShown(newShown: IComplexFormComponent[]) {
    value = [...value.filter(cf => !isShownHere(cf)), ...newShown];
  }

  function addComplexForm(selection: EntrySenseSelection) {
    const complexForm: IComplexFormComponent = {
      id: randomId(),
      complexFormEntryId: selection.entry.id,
      complexFormHeadword: writingSystemService.firstHeadword(selection.entry),
      componentEntryId: entry.id,
      componentSenseId: sense?.id,
      componentHeadword: writingSystemService.firstHeadword(entry),
    };
    value = [...value, complexForm];
    onchange?.(value);
  }

  function complexFormLabel(cf: IComplexFormComponent): string | undefined {
    if (sense) return cf.complexFormHeadword;
    const found = senseInEntry(entry, cf.componentSenseId);
    const label = typeof found === 'object' ? senseLabel(writingSystemService, viewService.currentView, found) : undefined;
    // Without a headword, leave the list its own placeholder rather than show only the sense
    return label && cf.complexFormHeadword ? `${cf.complexFormHeadword} (${label})` : cf.complexFormHeadword;
  }

  // The dialog covers the sense, so it says which one the complex form will use
  const pickerDescription = $derived(senseDialogDescription(writingSystemService, viewService.currentView, entry, sense?.id));

  function disableEntry(e: IEntry): false | { reason: string } {
    if (e.id === entry.id) return { reason: pt($t`Current Entry`, $t`Current Word`, viewService.currentView) };
    if (entry.components.some((c) => c.componentEntryId === e.id)) return { reason: pt($t`Component`, $t`Part`, viewService.currentView) };
    // Linking the same complex form to the whole entry and to a sense (or to several senses) is allowed, like for components
    if (value.some((cf) => cf.complexFormEntryId === e.id && isLinkedHere(cf))) return { reason: pt($t`Complex Form`, $t`Part of`, viewService.currentView) };
    return false;
  }
</script>

<EntryOrSenseItemList bind:items={() => shown, setShown} {readonly} onchange={() => onchange?.(value)}
  getEntryId={(e) => e.complexFormEntryId} getHeadword={complexFormLabel}>
  {#snippet actions()}
    <EntryOrSensePicker title={pt($t`Add complex form`, $t`Add part of`, viewService.currentView)} description={pickerDescription}
      mode="only-entries" pick={(e) => addComplexForm(e)} {disableEntry}>
      {#snippet trigger({ props })}
        <Button {...props} icon="i-mdi-plus" size="xs">
          {pt($t`Complex Form`, $t`Part of`, viewService.currentView)}
        </Button>
      {/snippet}
    </EntryOrSensePicker>
  {/snippet}
</EntryOrSenseItemList>
