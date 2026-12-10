<script lang="ts">
  import {initViewService, useViewService} from '$lib/views/view-service.svelte';
  import type {TypedViewField, Overrides, ShownFields} from './view-data';
  import type {Snippet} from 'svelte';
  import type {FieldId} from './entity-config';

  interface Props {
    shownFields?: ShownFields;
    respectOrder?: boolean;
    overrides?: Overrides
    children?: Snippet;
  }

  let {
    shownFields = {},
    respectOrder = false,
    children,
    overrides = {}
  }: Props = $props();

  const viewService = useViewService();
  const overrideService = initViewService({persist: false});

  $effect.pre(() => {
    const rootView = viewService.rootView;
    const currentView = viewService.currentView;
    overrideService.overrideView({
      ...currentView, // use current view's WS's by default
      entryFields: overrideEntityFields(rootView.entryFields, shownFields.entry ?? [], respectOrder),
      senseFields: overrideEntityFields(rootView.senseFields, shownFields.sense ?? [], respectOrder),
      exampleFields: overrideEntityFields(rootView.exampleFields, shownFields.example ?? [], respectOrder),
      ...overrides,
    });
  });

  function overrideEntityFields<T extends FieldId>(entityFields: TypedViewField<T>[], shownFields: T[], respectOrder: boolean): TypedViewField<T>[] {
    const filteredFields = entityFields.filter(f => shownFields.includes(f.fieldId)).map(f => ({...f, show: true}));
    if (respectOrder) {
      filteredFields.sort((a, b) => shownFields.indexOf(a.fieldId) - shownFields.indexOf(b.fieldId));
    }
    return filteredFields;
  }
</script>

{@render children?.()}
