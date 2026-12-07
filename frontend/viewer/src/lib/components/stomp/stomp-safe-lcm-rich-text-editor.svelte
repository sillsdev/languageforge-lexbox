<script lang="ts">
  import {onDestroy, onMount, untrack, type ComponentProps} from 'svelte';
  import {StompGuard} from './stomp-guard.svelte';
  import {mergeProps} from 'bits-ui';
  import LcmRichTextEditor from '../lcm-rich-text-editor/lcm-rich-text-editor.svelte';
  import {useIdleService} from '$lib/services/idle-service';
  import {useRootLocation} from '$lib/services/root-location-service';

  type Props = ComponentProps<typeof LcmRichTextEditor> & {onchange: () => void};

  let {value = $bindable(), onchange, ...rest}: Props = $props();

  const locationService = useRootLocation();

  const guard = new StompGuard(
    () => value,
    (newValue) => (value = newValue),
  );

  function commitAnyChanges() {
    if (guard.isDirty) {
      guard.commitAndUnlock();
      onchange();
    }
  }

  let idleService = useIdleService();
  $effect(() => {
    if (idleService.isIdle) untrack(commitAnyChanges);
  });
  // The contenteditable blur event comes too late when navigation removes the editor,
  // so commit when the location changes, while the editor is still mounted.
  // onMount, not $effect: commitAnyChanges reads state, which would re-subscribe on every keystroke.
  // onMount runs the returned unsubscribe on destroy; onDestroy ignores a return value.
  onMount(() => locationService.subscribe(() => commitAnyChanges()));
  onDestroy(() => {
    commitAnyChanges();
  });
</script>

<LcmRichTextEditor
  bind:value={guard.value}
  {...mergeProps(
    {
      onchange: () => {
        commitAnyChanges();
      },
    },
    rest,
  )}
/>
